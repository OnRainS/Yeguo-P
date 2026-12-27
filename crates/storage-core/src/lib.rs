//! Storage policy, no filesystem or platform calls.
use std::path::{Component, Path, PathBuf};
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Preferences {
    pub resource_root: Option<String>,
    pub resource_source: Option<String>,
    pub runtime_root: Option<String>,
    pub session_source: Option<String>,
    pub clear_official_archives: bool,
    pub auto_clean: bool,
}
impl Default for Preferences {
    fn default() -> Self {
        Self {
            resource_root: None,
            resource_source: None,
            runtime_root: None,
            session_source: None,
            clear_official_archives: false,
            auto_clean: true,
        }
    }
}
#[derive(Clone, Debug, PartialEq, Eq, Default)]
pub struct Location {
    pub active_root: Option<String>,
    pub pending_root: Option<String>,
    pub message: Option<String>,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Layout {
    pub root: PathBuf,
}
impl Layout {
    pub fn new(root: PathBuf) -> Self {
        Self { root }
    }
    pub fn settings(&self) -> PathBuf {
        self.root.join("Settings")
    }
    pub fn editor(&self) -> PathBuf {
        self.settings().join("LibreSprite")
    }
    pub fn projects(&self) -> PathBuf {
        self.root.join("Projects")
    }
    pub fn templates(&self) -> PathBuf {
        self.root.join("Templates")
    }
    pub fn wardrobe(&self) -> PathBuf {
        self.root.join("Wardrobe")
    }
    pub fn drafts(&self) -> PathBuf {
        self.projects().join("Drafts")
    }
    pub fn favorites(&self) -> PathBuf {
        self.settings().join("favorites.json")
    }
    pub fn migration_marker(&self) -> PathBuf {
        self.settings().join("portable-v1.ok")
    }
    pub fn resources(&self) -> PathBuf {
        self.root.join("Resources")
    }
    pub fn directories(&self) -> [PathBuf; 5] {
        [
            self.settings(),
            self.projects(),
            self.templates(),
            self.wardrobe(),
            self.drafts(),
        ]
    }
}
pub fn normalize(path: &Path) -> Option<PathBuf> {
    if !path.is_absolute() {
        return None;
    }
    let mut result = PathBuf::new();
    for part in path.components() {
        match part {
            Component::Prefix(prefix) => {
                // Reject device/verbatim namespaces which alias ordinary drive paths.
                if !matches!(
                    prefix.kind(),
                    std::path::Prefix::Disk(_) | std::path::Prefix::UNC(_, _)
                ) {
                    return None;
                }
                result.push(part);
            }
            Component::Normal(name) => {
                #[cfg(windows)]
                {
                    let s = name.to_str()?;
                    // Win32 trims trailing space/dot and supports ADS/device aliases.
                    if s.ends_with([' ', '.']) || s.contains(':') || s.contains('\0') {
                        return None;
                    }
                    let base = s.split('.').next().unwrap_or("").to_ascii_uppercase();
                    if matches!(
                        base.as_str(),
                        "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
                    ) || (base.len() == 4
                        && (base.starts_with("COM") || base.starts_with("LPT"))
                        && base.as_bytes()[3].is_ascii_digit())
                    {
                        return None;
                    }
                }
                result.push(part);
            }
            Component::RootDir => result.push(part),
            Component::CurDir => {}
            Component::ParentDir => {
                result.pop();
            }
        }
    }
    Some(result)
}
/// Reject context-dependent drive/root-relative input.
pub fn full(path: &Path, base: &Path) -> Option<PathBuf> {
    if path.is_absolute() {
        return normalize(path);
    }
    if path.has_root() || matches!(path.components().next(), Some(Component::Prefix(_))) {
        return None;
    }
    normalize(&base.join(path))
}
fn fold(c: char) -> char {
    let mut upper = c.to_uppercase();
    let first = upper.next().unwrap_or(c);
    if upper.next().is_none() { first } else { c }
}
fn same_component(a: Component<'_>, b: Component<'_>) -> bool {
    a.as_os_str().to_string_lossy().chars().map(fold).eq(b
        .as_os_str()
        .to_string_lossy()
        .chars()
        .map(fold))
}
pub fn same(a: &Path, b: &Path) -> bool {
    let (Some(a), Some(b)) = (normalize(a), normalize(b)) else {
        return false;
    };
    a.components().count() == b.components().count()
        && a.components()
            .zip(b.components())
            .all(|(x, y)| same_component(x, y))
}
pub fn inside(target: &Path, root: &Path) -> bool {
    let (Some(target), Some(root)) = (normalize(target), normalize(root)) else {
        return false;
    };
    let mut parts = target.components();
    root.components()
        .all(|a| parts.next().is_some_and(|b| same_component(a, b)))
}
pub fn overlaps(a: &Path, b: &Path) -> bool {
    inside(a, b) || inside(b, a)
}
pub fn relative_inside(target: &Path, root: &Path) -> Option<PathBuf> {
    let target = normalize(target)?;
    let root = normalize(root)?;
    if !inside(&target, &root) {
        return None;
    }
    let rel: PathBuf = target
        .components()
        .skip(root.components().count())
        .collect();
    Some(if rel.as_os_str().is_empty() {
        PathBuf::from(".")
    } else {
        rel
    })
}
pub fn resolve_pref(path: Option<&str>, fallback: &Path, installation: &Path) -> PathBuf {
    let Some(path) = path.filter(|s| !s.trim().is_empty()) else {
        return fallback.to_owned();
    };
    let p = Path::new(path);
    full(p, installation)
        .filter(|v| p.is_absolute() || inside(v, installation))
        .unwrap_or_else(|| fallback.to_owned())
}
pub fn store_pref(path: Option<&str>, installation: &Path) -> Option<String> {
    let s = path.filter(|s| !s.trim().is_empty())?;
    let p = Path::new(s);
    if p.is_absolute()
        && let Some(r) = relative_inside(p, installation)
    {
        return Some(r.to_string_lossy().into());
    }
    Some(s.into())
}
pub fn store_project(path: &Path, projects: &Path) -> PathBuf {
    if !path.is_absolute() {
        return path.to_owned();
    }
    relative_inside(path, projects).unwrap_or_else(|| path.to_owned())
}
pub fn resolve_project(path: &Path, projects: &Path) -> Option<PathBuf> {
    if path.is_absolute() {
        Some(path.to_owned())
    } else {
        full(path, projects)
    }
}
pub fn valid_process_cache_name(name: &str) -> Option<i32> {
    let (pid, id) = name.split_once('-')?;
    let pid: i32 = pid.trim().parse().ok()?;
    (pid > 0 && id.len() == 32 && id.bytes().all(|x| x.is_ascii_hexdigit())).then_some(pid)
}
pub fn native_session_name(name: &str) -> bool {
    let parts: Vec<_> = name.split('-').collect();
    parts.len() == 3
        && parts[0].len() == 8
        && parts[1].len() == 6
        && !parts[2].is_empty()
        && parts.iter().all(|p| p.bytes().all(|b| b.is_ascii_digit()))
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DestinationError {
    OverlapsSource,
    OverlapsInstallation,
    DiskRoot,
    Protected,
}
pub fn validate_location_policy(
    target: &Path,
    source: &Path,
    installation: &Path,
) -> Result<(), DestinationError> {
    if overlaps(target, source) {
        return Err(DestinationError::OverlapsSource);
    }
    if !same(target, &installation.join("UserData")) && overlaps(target, installation) {
        return Err(DestinationError::OverlapsInstallation);
    }
    if target.parent().is_none() {
        return Err(DestinationError::DiskRoot);
    }
    Ok(())
}
pub fn validate_new_policy(target: &Path, protected: &[PathBuf]) -> Result<(), DestinationError> {
    if protected.iter().any(|root| overlaps(target, root)) {
        Err(DestinationError::Protected)
    } else {
        Ok(())
    }
}
