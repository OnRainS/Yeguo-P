use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_storage_fs::{self as storage, core as storage_core, paths as safe};
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidInput, s)
}
fn safe_relative(path: &Path) -> bool {
    !path.as_os_str().is_empty()
        && path.components().all(|c| {
            matches!(
                c,
                std::path::Component::Normal(_) | std::path::Component::CurDir
            )
        })
}
#[derive(Clone, Debug)]
pub struct ResourcePaths {
    pub root: PathBuf,
    pub runtime: PathBuf,
    pub source: PathBuf,
    pub app: PathBuf,
}
impl ResourcePaths {
    pub fn new(root: PathBuf, runtime: PathBuf, source: PathBuf, app: PathBuf) -> Self {
        Self {
            root,
            runtime,
            source,
            app,
        }
    }
    pub fn costume_cache(&self) -> PathBuf {
        self.root.join("h5_costumes")
    }
    pub fn imported(&self) -> PathBuf {
        self.root.join("imports")
    }
    pub fn data(&self) -> PathBuf {
        self.root.join("data")
    }
    pub fn logs(&self) -> PathBuf {
        self.runtime.join("Logs")
    }
    pub fn temp(&self) -> PathBuf {
        self.runtime.join("Cache/Temporary")
    }
    pub fn editor(&self) -> PathBuf {
        self.runtime.join("Recovery")
    }
    pub fn sessions(&self) -> PathBuf {
        self.editor().join("Sessions")
    }
    pub fn state_file(&self) -> PathBuf {
        self.root.join("resource_state.json")
    }
    pub fn snapshot_file(&self) -> PathBuf {
        self.root.join("official_resource_snapshot.json")
    }
    pub fn settings_file(&self) -> PathBuf {
        self.root.join("resource_settings.json")
    }
    pub fn last_error_file(&self) -> PathBuf {
        self.root.join("last_resource_error.txt")
    }
    pub fn ensure(&self) -> io::Result<()> {
        for p in [
            self.root.clone(),
            self.costume_cache(),
            self.imported(),
            self.data(),
            self.sessions(),
        ] {
            safe::reject_link_ancestors(&p)?;
            fs::create_dir_all(p)?;
        }
        Ok(())
    }
    pub fn data_file(&self, name: &Path) -> io::Result<PathBuf> {
        if !safe_relative(name) {
            return Err(invalid("Unsafe data path"));
        }
        self.ensure()?;
        let local = self.data().join(name);
        if local.is_file() {
            return Ok(local);
        }
        let original = self.source.join("data").join(name);
        if original.is_file() {
            return Ok(original);
        }
        Ok(self.app.join("data").join(name))
    }
    pub fn asset_path(&self, relative: &Path) -> io::Result<PathBuf> {
        if !safe_relative(relative) {
            return Err(invalid("Unsafe asset path"));
        }
        let local = self.root.join("Assets").join(relative);
        if local.exists() {
            return Ok(local);
        }
        let packaged = self.source.join("Assets").join(relative);
        if packaged.exists() {
            return Ok(packaged);
        }
        Ok(local)
    }
}
pub fn resolve_source_root(app: &Path, override_root: Option<&Path>) -> io::Result<PathBuf> {
    if let Some(p) = override_root.filter(|p| {
        p.join("Assets/ActorBase").is_dir() && p.join("data/h5_costume_index.json").is_file()
    }) {
        return safe::absolute(p);
    }
    safe::absolute(app)
}
pub(crate) fn copy_tree(
    source: &Path,
    dest: &Path,
    skip_materialized: bool,
    skip_links: bool,
) -> io::Result<()> {
    safe::reject_link_ancestors(source)?;
    safe::reject_link_ancestors(dest)?;
    fs::create_dir_all(dest)?;
    for e in fs::read_dir(source)? {
        let e = e?;
        let m = fs::symlink_metadata(e.path())?;
        if safe::is_link(&m) {
            if skip_links {
                continue;
            }
            return Err(invalid("Linked resource entry"));
        }
        let target = dest.join(e.file_name());
        if m.is_dir() {
            copy_tree(&e.path(), &target, skip_materialized, skip_links)?
        } else if m.is_file() {
            if skip_materialized && e.file_name().eq_ignore_ascii_case(".pack-materialized") {
                continue;
            }
            if fs::symlink_metadata(&target).is_ok_and(|m| safe::is_link(&m)) {
                return Err(invalid("Linked destination entry"));
            }
            fs::copy(e.path(), &target)?;
            if let Ok(t) = m.modified() {
                fs::OpenOptions::new()
                    .write(true)
                    .open(target)?
                    .set_times(fs::FileTimes::new().set_modified(t))?;
            }
        }
    }
    Ok(())
}
pub fn seed_portable(root: &Path, legacy: &Path) -> io::Result<()> {
    safe::reject_link_ancestors(root)?;
    if root.is_dir() {
        return Ok(());
    }
    if legacy.is_dir() {
        if storage_core::overlaps(&safe::absolute(root)?, &safe::absolute(legacy)?) {
            return Err(invalid("Seed roots overlap"));
        }
        let stage =
            storage::atomic::suffixed(root, &format!(".migrating-{}", Uuid::new_v4().simple()));
        let result = (|| {
            copy_tree(legacy, &stage, false, true)?;
            if !root.is_dir() {
                fs::rename(&stage, root)?;
            }
            Ok::<_, io::Error>(())
        })();
        if stage.exists() {
            let _ = storage::managed::delete_tree(&stage);
        }
        result?;
    }
    fs::create_dir_all(root)
}
pub fn try_restore_costume(old_cache: &Path, new_cache: &Path, code: &str) -> bool {
    let p = Path::new(code);
    if p.components().count() != 1
        || !matches!(p.components().next(), Some(std::path::Component::Normal(_)))
    {
        return false;
    }
    let source = old_cache.join(code);
    let target = new_cache.join(code);
    let catalog = target.join("catalog.png");
    if safe::absolute(&target).is_err()
        || safe::reject_link_ancestors(&source).is_err()
        || safe::reject_link_ancestors(&target).is_err()
    {
        return false;
    }
    if fs::metadata(&catalog).is_ok_and(|m| m.is_file() && m.len() > 0) {
        return true;
    }
    if target.exists()
        || !fs::metadata(source.join("catalog.png")).is_ok_and(|m| m.is_file() && m.len() > 0)
    {
        return false;
    }
    let stage =
        storage::atomic::suffixed(&target, &format!(".restoring-{}", Uuid::new_v4().simple()));
    let result = copy_tree(&source, &stage, false, true).and_then(|_| fs::rename(&stage, &target));
    let _ = storage::managed::delete_tree(&stage);
    result.is_ok() && catalog.is_file()
}
fn bridge_session(directory: &Path, root: &Path) -> bool {
    let (Ok(full), Ok(root)) = (safe::absolute(directory), safe::absolute(root)) else {
        return false;
    };
    full.parent().is_some_and(|p| storage_core::same(p, &root))
        && full
            .file_name()
            .and_then(|n| n.to_str())
            .is_some_and(crate::core::bridge_name)
        && full.is_dir()
        && safe::reject_link_ancestors(&full).is_ok()
        && fs::symlink_metadata(full.join("layers.txt"))
            .is_ok_and(|m| m.is_file() && !safe::is_link(&m))
}
pub fn write_session_process(
    directory: &Path,
    root: &Path,
    marker: &str,
    pid: i32,
) -> io::Result<bool> {
    if !matches!(marker, "owner.pid" | "editor.pid") || pid <= 0 || !bridge_session(directory, root)
    {
        return Ok(false);
    }
    let p = directory.join(marker);
    if fs::symlink_metadata(&p).is_ok_and(|m| safe::is_link(&m)) {
        return Ok(false);
    }
    storage::atomic::write(&p, &pid.to_string(), false)?;
    Ok(true)
}
pub fn delete_session(directory: &Path, root: &Path) -> bool {
    bridge_session(directory, root)
        && (directory.join("owner.pid").is_file() || directory.join("editor.pid").is_file())
        && matches!(storage::managed::delete_tree(directory), Ok(true))
}
pub fn cleanup_sessions(root: &Path, alive: impl Fn(i32) -> bool) -> usize {
    if !root.is_dir() || safe::reject_link_ancestors(root).is_err() {
        return 0;
    }
    let Ok(entries) = fs::read_dir(root) else {
        return 0;
    };
    entries
        .filter_map(Result::ok)
        .filter(|e| {
            let p = e.path();
            if !bridge_session(&p, root) {
                return false;
            }
            let mut valid = false;
            for name in ["owner.pid", "editor.pid"] {
                let marker = p.join(name);
                match fs::symlink_metadata(&marker) {
                    Ok(m) if m.is_file() && !safe::is_link(&m) => {
                        let Ok(v) = fs::read_to_string(marker) else {
                            return false;
                        };
                        let Some(pid) = crate::core::marker_pid(v.trim_start_matches('\u{feff}'))
                        else {
                            return false;
                        };
                        valid = true;
                        if alive(pid) {
                            return false;
                        }
                    }
                    Ok(_) => return false,
                    Err(err) if err.kind() == io::ErrorKind::NotFound => {}
                    Err(_) => return false,
                }
            }
            valid && delete_session(&p, root)
        })
        .count()
}
pub trait StartupHooks {
    /// Return true only after a verified snapshot is used and cleanup completed.
    fn clean_official_archives(&mut self, paths: &ResourcePaths) -> io::Result<bool>;
    fn start_background_pack_migration(&mut self, paths: &ResourcePaths);
}
pub fn initialize_portable(
    paths: &ResourcePaths,
    layout: &storage_core::Layout,
    installation: &Path,
    prefs: &storage_core::Preferences,
    single_process: bool,
    hooks: &mut impl StartupHooks,
) -> io::Result<PathBuf> {
    let first = !layout.migration_marker().is_file();
    if let Some(source) = prefs.resource_source.as_deref() {
        let source = storage_core::resolve_pref(Some(source), &paths.root, installation);
        if !paths.root.is_dir() && !source.is_dir() {
            return Err(io::Error::new(
                io::ErrorKind::NotFound,
                "Resource source unavailable",
            ));
        }
        seed_portable(&paths.root, &source)?;
    } else {
        fs::create_dir_all(&paths.root)?;
    }
    if let Some(source) = prefs.session_source.as_deref() {
        seed_portable(
            &paths.sessions(),
            &storage_core::resolve_pref(Some(source), &paths.sessions(), installation),
        )?;
    } else {
        fs::create_dir_all(paths.sessions())?;
    }
    safe::initialize_dirs(layout)?;
    let native = storage::migration::seed_native_editor(layout, &paths.sessions())?;
    let mut settled = prefs.clone();
    settled.resource_source = None;
    settled.session_source = None;
    if first || prefs.resource_source.is_some() || prefs.session_source.is_some() {
        safe::save_preferences(layout, installation, &settled).map_err(io::Error::other)?;
    }
    if first {
        storage::atomic::write(&layout.migration_marker(), "1", false)?;
    }
    if prefs.clear_official_archives && single_process && hooks.clean_official_archives(paths)? {
        match fs::remove_file(paths.state_file()) {
            Ok(()) => {}
            Err(e) if e.kind() == io::ErrorKind::NotFound => {}
            Err(e) => return Err(e),
        }
        settled.clear_official_archives = false;
        safe::save_preferences(layout, installation, &settled).map_err(io::Error::other)?;
    }
    paths.ensure()?;
    hooks.start_background_pack_migration(paths);
    // Host schedules cleanup_sessions + clear_temporary off UI thread once, sets native env.
    Ok(native)
}
