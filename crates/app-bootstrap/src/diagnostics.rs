//! Crash diagnostics are best effort; preserve the original application failure.
use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::Path,
    sync::Mutex,
};
use yeguo_storage_fs::paths::reject_link_ancestors;
static GATE: Mutex<()> = Mutex::new(());
pub const MAX_LOG_BYTES: u64 = 2 * 1024 * 1024;
#[cfg(windows)]
const NL: &str = "\r\n";
#[cfg(not(windows))]
const NL: &str = "\n";
fn record(dir: &Path, source: &str, error: &str, version: &str) -> io::Result<()> {
    let _guard = GATE.lock().unwrap_or_else(|p| p.into_inner());
    reject_link_ancestors(dir)?;
    fs::create_dir_all(dir)?;
    let file = dir.join("errors.log");
    let old = dir.join("errors.log.old");
    reject_link_ancestors(&file)?;
    reject_link_ancestors(&old)?;
    if fs::metadata(&file).is_ok_and(|m| m.len() > MAX_LOG_BYTES) {
        fs::rename(&file, &old)?;
    }
    let now = chrono::Local::now();
    let stamp = format!(
        "{}.{:07}{}",
        now.format("%Y-%m-%dT%H:%M:%S"),
        now.timestamp_subsec_nanos() / 100,
        now.format("%:z")
    );
    let mut f = OpenOptions::new().append(true).create(true).open(file)?;
    write!(f, "[{stamp}] {source} | {version}{NL}{error}{NL}{NL}")?;
    Ok(())
}
pub fn write_crash(dir: &Path, source: &str, error: &str, version: &str) -> bool {
    record(dir, source, error, version).is_ok()
}
