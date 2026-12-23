use crate::{
    atomic,
    core::{self, Layout, Location, Preferences},
};
use std::fs::OpenOptions;
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;

fn invalid(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidInput, message)
}
pub fn absolute(path: &Path) -> io::Result<PathBuf> {
    core::full(path, &std::env::current_dir()?)
        .ok_or_else(|| invalid("Ambiguous or unqualified path"))
}
pub fn is_link(metadata: &fs::Metadata) -> bool {
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        metadata.file_attributes() & 0x400 != 0
    }
    #[cfg(not(windows))]
    {
        metadata.file_type().is_symlink()
    }
}
pub fn reject_link_ancestors(path: &Path) -> io::Result<()> {
    for p in path.ancestors() {
        match fs::symlink_metadata(p) {
            Ok(m) if is_link(&m) => return Err(invalid("Linked directory rejected")),
            Ok(_) => {}
            Err(e) if e.kind() == io::ErrorKind::NotFound => {}
            Err(e) => return Err(e),
        }
    }
    Ok(())
}
pub fn resolve_installation_root(content: &Path) -> io::Result<PathBuf> {
    let content = absolute(content)?;
    if content
        .file_name()
        .is_some_and(|n| n.eq_ignore_ascii_case("current"))
        && let Some(parent) = content.parent()
        && parent.join("Update.exe").is_file()
        && content.join("sq.version").is_file()
    {
        if parent
            .file_name()
            .is_some_and(|n| n.eq_ignore_ascii_case("App"))
            && let Some(home) = parent.parent()
            && home.join(".yeguo-install").is_file()
        {
            return Ok(home.to_owned());
        }
        return Ok(parent.to_owned());
    }
    Ok(content)
}
pub fn initialize_dirs(layout: &Layout) -> io::Result<()> {
    for p in layout.directories() {
        fs::create_dir_all(p)?;
    }
    Ok(())
}
pub fn active_root(installation: &Path, location: &Location) -> PathBuf {
    location
        .active_root
        .as_ref()
        .map(PathBuf::from)
        .unwrap_or_else(|| installation.join("UserData"))
}
pub fn read_pointer(installation: &Path) -> Result<Location, atomic::ConfigError> {
    atomic::read_location(&installation.join("UserData.location.json"))
}
pub fn write_pointer(installation: &Path, value: &Location) -> Result<(), atomic::ConfigError> {
    atomic::write_location(&installation.join("UserData.location.json"), value)
}
pub fn load_preferences(layout: &Layout) -> Result<Preferences, atomic::ConfigError> {
    let mut p: Preferences = atomic::load(&layout.settings().join("storage.json"), false)?;
    p.auto_clean = true;
    Ok(p)
}
pub fn save_preferences(
    layout: &Layout,
    installation: &Path,
    value: &Preferences,
) -> Result<(), atomic::ConfigError> {
    fs::create_dir_all(layout.settings())?;
    let mut p = value.clone();
    p.resource_root = core::store_pref(p.resource_root.as_deref(), installation);
    p.resource_source = core::store_pref(p.resource_source.as_deref(), installation);
    p.runtime_root = core::store_pref(p.runtime_root.as_deref(), installation);
    p.session_source = core::store_pref(p.session_source.as_deref(), installation);
    atomic::save(&layout.settings().join("storage.json"), &p)
}
fn probe(parent: &Path) -> io::Result<()> {
    let p = parent.join(format!(".yeguo-write-{}", Uuid::new_v4().simple()));
    let f = OpenOptions::new().write(true).create_new(true).open(&p)?;
    drop(f);
    fs::remove_file(p)
}
pub fn new_destination(parent: &Path, name: &Path, protected: &[PathBuf]) -> io::Result<PathBuf> {
    let parent = absolute(parent)?;
    let target = core::full(name, &parent).ok_or_else(|| invalid("Invalid path"))?;
    let protected: Vec<_> = protected
        .iter()
        .map(|p| absolute(p))
        .collect::<io::Result<_>>()?;
    core::validate_new_policy(&target, &protected)
        .map_err(|_| invalid("Destination overlaps protected root"))?;
    if fs::symlink_metadata(&target).is_ok() {
        return Err(invalid("Destination exists"));
    }
    // Stronger than historical NewDestination: reject junction/links at parent.
    reject_link_ancestors(&parent)?;
    probe(&parent)?;
    Ok(target)
}
pub fn validate_destination(
    target: &Path,
    source: &Path,
    installation: &Path,
) -> io::Result<PathBuf> {
    let (target, source, installation) = (
        absolute(target)?,
        absolute(source)?,
        absolute(installation)?,
    );
    core::validate_location_policy(&target, &source, &installation)
        .map_err(|_| invalid("Destination overlaps source or installation, or disk root"))?;
    let parent = target
        .parent()
        .ok_or_else(|| invalid("Target has no parent"))?;
    if !parent.is_dir() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "Destination parent not found",
        ));
    }
    reject_link_ancestors(parent)?;
    match fs::symlink_metadata(&target) {
        Ok(m) => {
            if is_link(&m) || !m.is_dir() || fs::read_dir(&target)?.next().is_some() {
                return Err(invalid("Destination must be empty and not linked"));
            }
        }
        Err(e) if e.kind() == io::ErrorKind::NotFound => {}
        Err(e) => return Err(e),
    }
    probe(parent)?;
    Ok(target)
}
pub fn queue(installation: &Path, target: &Path) -> Result<(), atomic::ConfigError> {
    let mut old = read_pointer(installation)?;
    let target = validate_destination(target, &active_root(installation, &old), installation)?;
    old.pending_root = Some(target.to_string_lossy().into_owned());
    old.message = None;
    write_pointer(installation, &old)
}
pub fn cancel(installation: &Path) -> Result<(), atomic::ConfigError> {
    let mut old = read_pointer(installation)?;
    old.pending_root = None;
    old.message = None;
    write_pointer(installation, &old)
}
