//! Verified file-tree migration adapter; receives explicit installation and liveness.
use crate::{
    atomic::{self, Config, ConfigError},
    core::{self, Location, Preferences},
    managed, paths,
};
use sha2::{Digest, Sha256};
use std::{
    collections::BTreeMap,
    fs::{self, File, FileTimes},
    io::{self, Read},
    path::{Path, PathBuf},
};
use uuid::Uuid;

fn invalid(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidInput, message)
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum EntryProof {
    Directory,
    File(String),
}
pub type Proof = BTreeMap<PathBuf, EntryProof>;
fn hash_file(path: &Path) -> io::Result<String> {
    let mut file = File::open(path)?;
    let mut hash = Sha256::new();
    let mut buf = [0u8; 65536];
    loop {
        let n = file.read(&mut buf)?;
        if n == 0 {
            break;
        }
        hash.update(&buf[..n]);
    }
    Ok(format!("{:X}", hash.finalize()))
}
fn enumerate(root: &Path) -> io::Result<Vec<(PathBuf, bool)>> {
    paths::reject_link_ancestors(root)?;
    let mut stack = vec![root.to_owned()];
    let mut list = vec![];
    while let Some(dir) = stack.pop() {
        for e in fs::read_dir(dir)? {
            let p = e?.path();
            let m = fs::symlink_metadata(&p)?;
            if paths::is_link(&m) {
                return Err(invalid("Migration tree includes link or junction"));
            }
            if !m.is_dir() && !m.is_file() {
                return Err(invalid("Unsupported filesystem entry"));
            }
            if m.is_dir() {
                stack.push(p.clone())
            }
            list.push((
                p.strip_prefix(root).map_err(io::Error::other)?.to_owned(),
                m.is_dir(),
            ));
        }
    }
    list.sort();
    Ok(list)
}
pub fn matches_proof(root: &Path, proof: &Proof) -> io::Result<bool> {
    let entries = enumerate(root)?;
    if entries.len() != proof.len() {
        return Ok(false);
    }
    for (relative, is_dir) in entries {
        let actual = if is_dir {
            EntryProof::Directory
        } else {
            EntryProof::File(hash_file(&root.join(&relative))?)
        };
        if proof.get(&relative) != Some(&actual) {
            return Ok(false);
        }
    }
    Ok(true)
}
pub fn copy_verified(
    source: &Path,
    target: &Path,
    mut progress: impl FnMut(usize, usize),
) -> io::Result<Proof> {
    let source = paths::absolute(source)?;
    let target = paths::absolute(target)?;
    if core::overlaps(&source, &target) {
        return Err(invalid("Copy roots overlap"));
    }
    paths::reject_link_ancestors(&target)?;
    let entries = enumerate(&source)?;
    fs::create_dir_all(&target)?;
    let mut proof = Proof::new();
    progress(0, entries.len());
    for (index, (relative, is_dir)) in entries.iter().enumerate() {
        let src = source.join(relative);
        let dest = target.join(relative);
        let item = if *is_dir {
            fs::create_dir_all(&dest)?;
            EntryProof::Directory
        } else {
            if let Some(parent) = dest.parent() {
                fs::create_dir_all(parent)?;
            }
            if fs::symlink_metadata(&dest).is_ok() {
                return Err(invalid("Copy destination already exists"));
            }
            // Create new target; never overwrite existing file.
            let mut input = File::open(&src)?;
            let mut output = fs::OpenOptions::new()
                .create_new(true)
                .write(true)
                .open(&dest)?;
            io::copy(&mut input, &mut output)?;
            output.sync_all()?;
            if let Ok(modified) = fs::metadata(&src)?.modified() {
                output.set_times(FileTimes::new().set_modified(modified))?;
            }
            drop(output);
            let digest = hash_file(&src)?;
            if digest != hash_file(&dest)? {
                return Err(invalid("Migration verification failed"));
            }
            EntryProof::File(digest)
        };
        proof.insert(relative.clone(), item);
        if (index + 1) % 64 == 0 || index + 1 == entries.len() {
            progress(index + 1, entries.len())
        }
    }
    // Strengthen original: validate source hashes as well as inventory before commit.
    if !matches_proof(&source, &proof)? {
        return Err(invalid("Source changed while copying"));
    }
    Ok(proof)
}
pub fn seed_native_editor(layout: &core::Layout, bridge_sessions: &Path) -> io::Result<PathBuf> {
    let editor = layout.editor();
    fs::create_dir_all(&editor)?;
    let marker = editor.join("portable-editor-v1.ok");
    if !marker.is_file() {
        if bridge_sessions.is_dir() {
            for e in fs::read_dir(bridge_sessions)? {
                let path = e?.path();
                let m = fs::symlink_metadata(&path)?;
                if m.is_dir()
                    && !paths::is_link(&m)
                    && path
                        .file_name()
                        .and_then(|n| n.to_str())
                        .is_some_and(core::native_session_name)
                    && path.join("pid").is_file()
                {
                    let target = editor.join("sessions").join(path.file_name().unwrap());
                    if !target.exists() {
                        let stage = atomic::suffixed(
                            &target,
                            &format!(".migrating-{}", Uuid::new_v4().simple()),
                        );
                        let result = (|| {
                            copy_verified(&path, &stage, |_, _| {})?;
                            if !target.exists() {
                                fs::rename(&stage, &target)?;
                            }
                            Ok::<_, io::Error>(())
                        })();
                        if stage.exists() {
                            let _ = managed::delete_tree(&stage);
                        }
                        result?;
                    }
                }
            }
        }
        fs::write(marker, "1")?;
    }
    // Caller sets process-local YEGUO_NATIVE_USER_DIR before starting native editor.
    Ok(editor)
}
#[derive(Debug, PartialEq, Eq)]
pub enum Outcome {
    NoPending,
    Deferred,
    Moved { retained: Vec<PathBuf> },
    Failed(String),
}
fn read_old_preferences(source: &Path) -> Result<Preferences, ConfigError> {
    atomic::read_legacy_preferences(&source.join("Settings/storage.json"))
}
fn config_to_io(error: ConfigError) -> io::Error {
    io::Error::other(error)
}
pub fn initialize(
    installation: &Path,
    other_instances_running: bool,
    mut progress: impl FnMut(usize, usize),
) -> io::Result<Outcome> {
    let previous = paths::read_pointer(installation).map_err(config_to_io)?;
    let source = core::normalize(&paths::active_root(installation, &previous))
        .ok_or_else(|| invalid("Configured source is not a safe absolute path"))?;
    if previous.active_root.is_some() && !source.is_dir() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "Configured data root unavailable",
        ));
    }
    let Some(pending) = &previous.pending_root else {
        return Ok(Outcome::NoPending);
    };
    if other_instances_running {
        let mut current = previous;
        current.message = Some("仍有其他软件实例，暂缓迁移。".into());
        paths::write_pointer(installation, &current).map_err(config_to_io)?;
        return Ok(Outcome::Deferred);
    }
    let mut stage: Option<PathBuf> = None;
    let mut committed = false;
    let result = (|| -> io::Result<Outcome> {
        let target = paths::validate_destination(Path::new(pending), &source, installation)?;
        if !source.is_dir() || !source.join("Settings/portable-v1.ok").is_file() {
            return Err(invalid("Unmarked or absent source"));
        }
        if !core::same(&source, &installation.join("UserData"))
            && core::overlaps(&source, installation)
        {
            return Err(invalid("Source overlaps installation"));
        }
        let prefs = read_old_preferences(&source).map_err(config_to_io)?;
        if prefs.resource_source.is_some() || prefs.session_source.is_some() {
            return Err(invalid("Previous legacy migration is unfinished"));
        }
        let old_resources = core::resolve_pref(
            prefs.resource_root.as_deref(),
            &source.join("Resources"),
            installation,
        );
        let old_runtime = core::resolve_pref(prefs.runtime_root.as_deref(), &source, installation);
        let mut tree = vec![(source.clone(), PathBuf::new())];
        if !core::same(&old_resources, &source.join("Resources")) {
            if core::overlaps(&old_resources, &source) || core::overlaps(&old_resources, &target) {
                return Err(invalid("Resource root overlaps data root"));
            }
            tree.push((old_resources.clone(), PathBuf::from("Resources")));
        }
        if !core::same(&old_runtime, &source) {
            if core::overlaps(&old_runtime, &source)
                || core::overlaps(&old_runtime, &target)
                || core::overlaps(&old_runtime, &old_resources)
            {
                return Err(invalid("Runtime root overlaps data/resource root"));
            }
            for name in ["Logs", "Cache", "Recovery"] {
                let p = old_runtime.join(name);
                if p.is_dir() {
                    tree.push((p, PathBuf::from(name)));
                }
            }
        }
        let staging = atomic::suffixed(&target, &format!(".migrating-{}", Uuid::new_v4().simple()));
        fs::create_dir(&staging)?;
        stage = Some(staging.clone());
        let mut proofs = vec![copy_verified(&source, &staging, &mut progress)?];
        for (old, relative) in tree.iter().skip(1) {
            let dest = staging.join(relative);
            if dest.is_dir() {
                let archive = staging
                    .join("LegacyData")
                    .join(format!("BeforeLocationMove-{}", Uuid::new_v4().simple()))
                    .join(relative);
                fs::create_dir_all(archive.parent().ok_or_else(|| invalid("Invalid archive"))?)?;
                fs::rename(&dest, &archive)?;
            }
            proofs.push(copy_verified(old, &dest, &mut progress)?);
        }
        // Do not delete old data until every source still matches its proof.
        for ((old, _), proof) in tree.iter().zip(&proofs) {
            if !matches_proof(old, proof)? {
                return Err(invalid("Source changed before commit"));
            }
        }
        let mut prefs = prefs;
        prefs.resource_root = None;
        prefs.resource_source = None;
        prefs.runtime_root = None;
        prefs.session_source = None;
        fs::create_dir_all(staging.join("Settings"))?;
        atomic::write(
            &staging.join("Settings/storage.json"),
            &prefs.encode().to_string(),
            false,
        )?;
        if target.is_dir() {
            fs::remove_dir(&target)?;
        }
        fs::rename(&staging, &target)?;
        stage = None;
        let mut next = Location {
            active_root: (!core::same(&target, &installation.join("UserData")))
                .then(|| target.to_string_lossy().into()),
            pending_root: None,
            message: Some("用户数据迁移完成。".into()),
        };
        paths::write_pointer(installation, &next).map_err(config_to_io)?;
        committed = true;
        let mut retained = vec![];
        for ((old, relative), proof) in tree.iter().zip(&proofs).rev() {
            let is_external_resource = relative == Path::new("Resources");
            let is_external_runtime = !relative.as_os_str().is_empty() && !is_external_resource;
            let named =
                |path: &Path, n: &str| path.file_name().is_some_and(|v| v.eq_ignore_ascii_case(n));
            if (is_external_resource && !named(old, "YeGuo P Resources"))
                || (is_external_runtime && !named(&old_runtime, "YeGuo P Cache"))
            {
                retained.push(old.clone());
                continue;
            }
            if !matches!(matches_proof(old, proof), Ok(true))
                || !matches!(managed::delete_tree(old), Ok(true))
            {
                retained.push(old.clone());
            }
        }
        if !core::same(&old_runtime, &source)
            && old_runtime.is_dir()
            && old_runtime
                .file_name()
                .is_some_and(|n| n.eq_ignore_ascii_case("YeGuo P Cache"))
            && fs::remove_dir(&old_runtime).is_err()
        {
            retained.push(old_runtime);
        }
        if !retained.is_empty() {
            next.message = Some(
                "新目录已启用；以下旧目录未能安全清理：".to_owned()
                    + &retained
                        .iter()
                        .map(|p| p.to_string_lossy().into_owned())
                        .collect::<Vec<_>>()
                        .join("；"),
            );
            paths::write_pointer(installation, &next).map_err(config_to_io)?;
        }
        Ok(Outcome::Moved { retained })
    })();
    if let Some(staging) = stage {
        let _ = managed::delete_tree(&staging);
    }
    match result {
        Ok(out) => Ok(out),
        Err(e) if !committed => {
            let mut previous = previous;
            previous.pending_root = None;
            previous.message = Some(format!("迁移未完成，仍使用原目录：{e}"));
            paths::write_pointer(installation, &previous).map_err(config_to_io)?;
            Ok(Outcome::Failed(e.to_string()))
        }
        Err(e) => Err(e),
    }
}
