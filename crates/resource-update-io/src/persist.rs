use chrono::{DateTime, Utc};
use serde_json::{Value, json};
use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::{Path, PathBuf},
    sync::atomic::{AtomicUsize, Ordering},
};
use yeguo_resource_update_core::*;
static NONCE: AtomicUsize = AtomicUsize::new(0);
fn time(t: i64) -> Option<String> {
    let u = t.checked_sub(621_355_968_000_000_000)?;
    Some(
        DateTime::<Utc>::from_timestamp(
            u.div_euclid(10_000_000),
            (u.rem_euclid(10_000_000) * 100) as u32,
        )?
        .to_rfc3339_opts(chrono::SecondsFormat::AutoSi, true),
    )
}
pub fn state_json(s: &SavedState) -> Option<Value> {
    let c = s.counts;
    let mut v = json!({"manifest":s.manifest,"checkedAt":time(s.checked_ticks)?,"remoteCount":s.remote_count,"uniqueCostumes":s.unique_costumes,"complete":c.complete,"missing":c.missing,"outdated":c.outdated,"preview":c.preview,"unavailable":c.unavailable,"overrides":c.overrides,"failed":c.failed,"checkOnly":s.check_only,"fullAudit":s.full_audit});
    if !s.check_only {
        v["downloaded"] = json!(s.downloaded);
        v["updated"] = json!(s.updated);
        v["retryAttempts"] = json!(s.retry_attempts);
        v["recovered"] = json!(s.recovered)
    }
    Some(v)
}
pub fn failures_json(manifest: &str, t: i64, r: &BulkResult) -> Option<Value> {
    Some(
        json!({"manifest":manifest,"checkedAt":time(t)?,"retryAttempts":r.counts.retry_attempts,"recovered":r.counts.recovered,"failures":r.failures.iter().map(|f|json!({"code":f.code,"reason":f.failure.kind,"httpStatus":f.failure.status,"retryable":f.failure.retryable,"attempts":f.attempts})).collect::<Vec<_>>()}),
    )
}
pub fn atomic_json(path: &Path, v: &Value) -> io::Result<()> {
    let name = path
        .file_name()
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidInput, "missing file name"))?;
    let mut tmp = path.to_path_buf();
    tmp.set_file_name(format!(
        "{}.{}-{}.tmp",
        name.to_string_lossy(),
        std::process::id(),
        NONCE.fetch_add(1, Ordering::Relaxed)
    ));
    let result = (|| {
        let mut f = OpenOptions::new().create_new(true).write(true).open(&tmp)?;
        serde_json::to_writer_pretty(&mut f, v).map_err(io::Error::other)?;
        f.flush()?;
        f.sync_all()?;
        drop(f);
        fs::rename(&tmp, path)
    })();
    if result.is_err() {
        let _ = fs::remove_file(tmp);
    }
    result
}
pub struct StateFiles {
    pub state: PathBuf,
    pub failures: PathBuf,
}
impl StatePort for StateFiles {
    type Error = io::Error;
    fn save_failures(&mut self, manifest: &str, t: i64, r: &BulkResult) -> io::Result<()> {
        atomic_json(
            &self.failures,
            &failures_json(manifest, t, r)
                .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "bad timestamp"))?,
        )
    }
    fn save_state(&mut self, s: &SavedState) -> io::Result<()> {
        atomic_json(
            &self.state,
            &state_json(s)
                .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "bad timestamp"))?,
        )
    }
}
