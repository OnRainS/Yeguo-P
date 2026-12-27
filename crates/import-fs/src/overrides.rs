use crate::{
    core::{self, Registration, RegistryRecord},
    paths::{ResourcePaths, copy_tree},
};
use chrono::Local;
use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_storage_fs::{self as storage, paths as safe};
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
pub const INDEX: &str = "h5_costume_index.json";
pub const NAMES: &str = "costume_names.json";
pub(crate) fn read_json(path: &Path) -> io::Result<Value> {
    serde_json::from_slice(&fs::read(path)?).map_err(io::Error::other)
}
pub(crate) fn read_index(paths: &ResourcePaths) -> io::Result<Value> {
    let v = read_json(&paths.data_file(Path::new(INDEX))?)?;
    if !v.is_object() {
        return Err(invalid("Invalid index object"));
    }
    Ok(v)
}
pub(crate) fn int(v: &Value, key: &str) -> Option<i32> {
    let n = v.get(key)?;
    n.as_i64()
        .and_then(|n| i32::try_from(n).ok())
        .or_else(|| n.as_str()?.parse().ok())
}
pub(crate) fn string<'a>(v: &'a Value, key: &str) -> Option<&'a str> {
    v.get(key)?.as_str()
}
pub(crate) fn records(index: &Value) -> Vec<RegistryRecord> {
    index["items"]
        .as_array()
        .into_iter()
        .flatten()
        .filter(|v| v.is_object())
        .map(|v| RegistryRecord {
            id: int(v, "type").unwrap_or(0),
            part: string(v, "part").unwrap_or("").into(),
            sex: int(v, "sex").unwrap_or(0),
            serial: int(v, "serial").unwrap_or(0),
            logical: string(v, "logical").unwrap_or("").into(),
        })
        .collect()
}
pub fn validate_registration(
    paths: &ResourcePaths,
    code: &str,
    part: &str,
    r: Registration,
) -> io::Result<()> {
    // Code and part validation does not require the index for unregistered imports.
    let items = if r.id.is_some() && r.sex.is_some() && r.serial.is_some() {
        records(&read_index(paths)?)
    } else {
        vec![]
    };
    core::validate(code, part, r, &items).map_err(|e| invalid(&format!("{e:?}")))
}
fn pretty(v: &Value) -> io::Result<String> {
    serde_json::to_string_pretty(v).map_err(io::Error::other)
}
fn load_names(path: &Path) -> io::Result<BTreeMap<String, String>> {
    let v: Option<BTreeMap<String, String>> =
        serde_json::from_slice(&fs::read(path)?).map_err(io::Error::other)?;
    Ok(v.unwrap_or_default())
}
fn local_snapshot(path: &Path) -> io::Result<Option<String>> {
    match fs::read_to_string(path) {
        Ok(v) => Ok(Some(v)),
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(None),
        Err(e) => Err(e),
    }
}
fn restore_snapshot(path: &Path, old: Option<&str>) -> io::Result<()> {
    if let Some(v) = old {
        storage::atomic::write(path, v, false)
    } else {
        match fs::remove_file(path) {
            Ok(()) => Ok(()),
            Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(()),
            Err(e) => Err(e),
        }
    }
}
/// Commit both local JSON files, or restore prior local contents on error.
fn commit_registry(
    paths: &ResourcePaths,
    index: Option<&Value>,
    names: Option<&BTreeMap<String, String>>,
) -> io::Result<()> {
    paths.ensure()?;
    let index_path = paths.data().join(INDEX);
    let names_path = paths.data().join(NAMES);
    safe::reject_link_ancestors(&index_path)?;
    safe::reject_link_ancestors(&names_path)?;
    let old_i = if index.is_some() {
        Some(local_snapshot(&index_path)?)
    } else {
        None
    };
    let old_n = if names.is_some() {
        Some(local_snapshot(&names_path)?)
    } else {
        None
    };
    let result = (|| {
        if let Some(v) = index {
            storage::atomic::write(&index_path, &pretty(v)?, false)?;
        }
        if let Some(v) = names {
            storage::atomic::write(
                &names_path,
                &serde_json::to_string_pretty(v).map_err(io::Error::other)?,
                false,
            )?;
        }
        Ok::<_, io::Error>(())
    })();
    if let Err(e) = result {
        if let Some(old) = old_i {
            restore_snapshot(&index_path, old.as_deref())?;
        }
        if let Some(old) = old_n {
            restore_snapshot(&names_path, old.as_deref())?;
        }
        return Err(e);
    }
    Ok(())
}
pub fn register(
    paths: &ResourcePaths,
    code: &str,
    part: &str,
    r: Registration,
    name: Option<&str>,
) -> io::Result<bool> {
    let (Some(id), Some(sex), Some(serial)) = (r.id, r.sex, r.serial) else {
        return Ok(false);
    };
    let mut index = read_index(paths)?;
    let mut items = index["items"].as_array().cloned().unwrap_or_default();
    let added = !items.iter().any(|x| int(x, "type") == Some(id));
    if added {
        items.push(json!({"type":id,"part":part,"sex":sex,"serial":serial,"logical":format!("player:{code}"),"url":""}));
        index["count"] = json!(items.len());
        index["items"] = json!(items);
    }
    let mut names = None;
    if let Some(name) = name.map(str::trim).filter(|s| !s.is_empty()) {
        let mut v = load_names(&paths.data_file(Path::new(NAMES))?).unwrap_or_default();
        v.insert(id.to_string(), name.into());
        names = Some(v)
    }
    commit_registry(paths, added.then_some(&index), names.as_ref())?;
    Ok(added)
}
fn undo_registry(paths: &ResourcePaths, code: &str) -> io::Result<()> {
    let mut index = read_index(paths)?;
    let items = index["items"].as_array().cloned().unwrap_or_default();
    let mut removed = vec![];
    let mut remaining = vec![];
    let logical = format!("player:{code}");
    for item in items {
        if string(&item, "logical") == Some(&logical) {
            removed.push(int(&item, "type").unwrap_or(0));
        } else {
            remaining.push(item);
        }
    }
    index["count"] = json!(remaining.len());
    index["items"] = json!(remaining);
    let names_file = paths.data_file(Path::new(NAMES))?;
    if !names_file.is_file() {
        return commit_registry(paths, Some(&index), None);
    }
    let mut names = load_names(&names_file)?;
    let bundled_file = paths.app.join("data").join(NAMES);
    let bundled = if bundled_file.is_file() {
        load_names(&bundled_file)?
    } else {
        BTreeMap::new()
    };
    for r in records(&index) {
        if r.code().eq_ignore_ascii_case(code) {
            removed.push(r.id)
        }
    }
    for id in removed {
        let id = id.to_string();
        if let Some(v) = bundled.get(&id) {
            names.insert(id, v.clone());
        } else {
            names.remove(&id);
        }
    }
    commit_registry(paths, Some(&index), Some(&names))
}
pub trait PackPort {
    fn await_migration(&mut self) -> io::Result<()>;
    fn packed(&self, code: &str) -> bool;
    fn materialized_directory(&mut self, code: &str) -> io::Result<PathBuf>;
    fn contains(&self, code: &str, file: &str) -> bool;
}
pub fn prepare(paths: &ResourcePaths, pack: &mut impl PackPort, code: &str) -> io::Result<()> {
    pack.await_migration()?;
    if !core::valid_code(code) {
        return Err(invalid("Invalid code"));
    }
    let target = paths.costume_cache().join(code);
    let backup = paths.root.join("official_backups").join(code);
    safe::reject_link_ancestors(&target)?;
    safe::reject_link_ancestors(&backup)?;
    if backup.is_dir() {
        return Ok(());
    }
    let source = if !target.is_dir() && pack.packed(code) {
        Some(pack.materialized_directory(code)?)
    } else if target.is_dir() && !target.join("player_override.flag").is_file() {
        Some(target)
    } else {
        None
    };
    if let Some(source) = source {
        let stage =
            storage::atomic::suffixed(&backup, &format!(".backup-{}", Uuid::new_v4().simple()));
        let result = (|| {
            copy_tree(&source, &stage, true, false)?;
            if !backup.is_dir() {
                fs::rename(&stage, &backup)?;
            }
            Ok::<_, io::Error>(())
        })();
        if stage.exists() {
            let _ = storage::managed::delete_tree(&stage);
        }
        result?;
    }
    Ok(())
}
pub fn list(paths: &ResourcePaths) -> io::Result<Vec<String>> {
    paths.ensure()?;
    let mut codes = vec![];
    for e in fs::read_dir(paths.costume_cache())? {
        let e = e?;
        let p = e.path();
        if p.is_dir()
            && safe::reject_link_ancestors(&p).is_ok()
            && p.join("player_override.flag").is_file()
        {
            let code = e.file_name().to_string_lossy().into_owned();
            if core::valid_code(&code) {
                codes.push(code)
            }
        }
    }
    codes.sort_by_key(|s| s.to_ascii_lowercase());
    Ok(codes)
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum RestoreOutcome {
    OfficialBackup,
    RemovedOverride,
}
pub fn restore(paths: &ResourcePaths, code: &str) -> io::Result<RestoreOutcome> {
    if !core::valid_code(code) {
        return Err(invalid("Invalid code"));
    }
    let target = paths.costume_cache().join(code);
    let backup = paths.root.join("official_backups").join(code);
    let archive_root = paths.root.join("removed_overrides");
    for p in [&target, &backup, &archive_root] {
        safe::reject_link_ancestors(p)?;
    }
    if !target.join("player_override.flag").is_file() {
        return Err(invalid("Not a player override"));
    }
    fs::create_dir_all(&archive_root)?;
    let removed = archive_root.join(format!(
        "{code}_{}_{}",
        Local::now().format("%Y%m%d_%H%M%S%3f"),
        Uuid::new_v4().simple()
    ));
    fs::rename(&target, &removed)?;
    let result = (|| {
        if backup.is_dir() {
            copy_tree(&backup, &target, true, false)?;
        }
        undo_registry(paths, code)?;
        // A failed cleanup must preserve the verified backup, not roll back the
        // registry after a successful restoration.
        if backup.is_dir() {
            let _ = storage::managed::delete_tree(&backup);
        }
        Ok::<_, io::Error>(())
    })();
    if let Err(e) = result {
        if target.exists() && !storage::managed::delete_tree(&target)? {
            return Err(invalid("Restore failed; linked target retained"));
        }
        fs::rename(&removed, &target)?;
        return Err(e);
    }
    Ok(if target.is_dir() {
        RestoreOutcome::OfficialBackup
    } else {
        RestoreOutcome::RemovedOverride
    })
}
