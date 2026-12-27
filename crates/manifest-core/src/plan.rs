use crate::{CostumeRecord, Snapshot, append_only_delta};
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct AuditState {
    pub manifest: String,
    pub unique_costumes: Option<i32>,
    pub failed: Option<i32>,
    pub full_audit: Option<bool>,
    pub checked_ticks: Option<i64>,
    pub check_only: Option<bool>,
    pub complete: Option<i32>,
    pub missing: Option<i32>,
    pub outdated: Option<i32>,
    pub preview: Option<i32>,
    pub unavailable: Option<i32>,
    pub overrides: Option<i32>,
}
pub const FULL_AUDIT_INTERVAL_TICKS: i64 = 7 * 864_000_000_000;
fn common_audit_valid(
    previous: &Snapshot,
    s: &AuditState,
    download: bool,
    now: i64,
    interval: i64,
) -> bool {
    let Some(checked) = s.checked_ticks else {
        return false;
    };
    if s.manifest != previous.manifest_name
        || s.unique_costumes != i32::try_from(previous.count()).ok()
        || s.failed != Some(0)
        || s.full_audit == Some(false)
        || !now
            .checked_sub(checked)
            .is_some_and(|d| (0..interval).contains(&d))
    {
        return false;
    }
    if download
        && s.check_only.unwrap_or(true)
        && [s.missing, s.outdated, s.preview]
            .into_iter()
            .any(|n| n.unwrap_or(1) > 0)
    {
        return false;
    }
    true
}
/// Startup's original fast path requires checkOnly to be explicitly present.
pub fn can_reuse_full_audit(previous: &Snapshot, s: &AuditState, download: bool, now: i64) -> bool {
    s.check_only.is_some()
        && common_audit_valid(previous, s, download, now, FULL_AUDIT_INTERVAL_TICKS)
}
pub fn usable_full_audit(
    previous: &Snapshot,
    s: &AuditState,
    download: bool,
    now: i64,
    interval: i64,
) -> bool {
    let classified = [
        s.complete,
        s.missing,
        s.outdated,
        s.preview,
        s.unavailable,
        s.overrides,
    ]
    .into_iter()
    .map(|n| i64::from(n.unwrap_or(0)))
    .sum::<i64>();
    common_audit_valid(previous, s, download, now, interval)
        && classified == previous.count() as i64
}
pub fn incremental_audit<'a>(
    previous: &Snapshot,
    current: &'a Snapshot,
    s: &AuditState,
    download: bool,
    now: i64,
    interval: i64,
) -> Option<Vec<&'a CostumeRecord>> {
    if !usable_full_audit(previous, s, download, now, interval) {
        return None;
    }
    append_only_delta(previous, current)
}
