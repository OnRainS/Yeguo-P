use super::*;
use std::collections::BTreeMap;
use yeguo_resource_core::retry::{MAX_RETRY_ROUNDS, classify, delay_range_ms};
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct AuditCounts {
    pub complete: u32,
    pub missing: u32,
    pub outdated: u32,
    pub preview: u32,
    pub unavailable: u32,
    pub overrides: u32,
    pub failed: u32,
}
impl AuditCounts {
    pub fn add(&mut self, status: CacheStatus) {
        match status {
            CacheStatus::Complete => self.complete += 1,
            CacheStatus::MissingArchive => self.missing += 1,
            CacheStatus::OutdatedArchive => self.outdated += 1,
            CacheStatus::MissingPreview => self.preview += 1,
            CacheStatus::NoOnlineResource => self.unavailable += 1,
            CacheStatus::PlayerOverride => self.overrides += 1,
        }
    }
    pub fn merge(self, b: Self) -> Self {
        Self {
            complete: self.complete + b.complete,
            missing: self.missing + b.missing,
            outdated: self.outdated + b.outdated,
            preview: self.preview + b.preview,
            unavailable: self.unavailable + b.unavailable,
            overrides: self.overrides + b.overrides,
            failed: self.failed + b.failed,
        }
    }
}
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct BulkCounts {
    pub downloaded: u32,
    pub updated: u32,
    pub skipped: u32,
    pub unavailable: u32,
    pub repaired: u32,
    pub failed: u32,
    pub retry_attempts: u32,
    pub recovered: u32,
}
impl BulkCounts {
    pub fn ready(&self) -> u32 {
        self.downloaded + self.updated + self.skipped + self.repaired
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct FailedItem {
    pub code: String,
    pub failure: Failure,
    pub attempts: u8,
}
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct BulkResult {
    pub counts: BulkCounts,
    pub failures: Vec<FailedItem>,
}
/// Calls for one costume are serialized by the host gate. No raw path or network client in core.
pub trait ItemPort {
    fn cancelled(&self) -> bool;
    fn folder_exists(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn try_restore_legacy(&mut self, r: &CostumeRecord) -> Outcome<()>;
    fn is_packed(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn find_archive(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn inspect(
        &mut self,
        r: &CostumeRecord,
        archive_found: bool,
        require_archive: bool,
    ) -> Outcome<CacheStatus>;
    fn repair_preview(&mut self, r: &CostumeRecord, archive_found: bool) -> Outcome<bool>;
    fn has_catalog(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn commit_repaired(&mut self, r: &CostumeRecord) -> Outcome<()>;
    fn download(&mut self, r: &CostumeRecord, priority: bool) -> Outcome<()>;
    fn wait_retry(&mut self, round: u8, min_ms: u64, max_ms: u64) -> Outcome<()>;
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ItemDone {
    Skipped,
    Unavailable,
    Repaired,
    Downloaded,
    Updated,
}
fn canceled<P: ItemPort>(p: &P) -> Outcome<()> {
    if p.cancelled() {
        Err(TaskError::Cancelled)
    } else {
        Ok(())
    }
}
pub fn process_item<P: ItemPort>(p: &mut P, r: &CostumeRecord) -> Outcome<ItemDone> {
    canceled(p)?;
    if r.downloadable() && !p.folder_exists(r)? {
        p.try_restore_legacy(r)?
    }
    let was_packed = p.is_packed(r)?;
    let mut existing = r.downloadable() && !was_packed && p.find_archive(r)?;
    match p.inspect(r, existing, false)? {
        CacheStatus::Complete | CacheStatus::PlayerOverride => return Ok(ItemDone::Skipped),
        CacheStatus::NoOnlineResource => return Ok(ItemDone::Unavailable),
        CacheStatus::MissingPreview => {
            if !existing {
                existing = p.find_archive(r)?
            }
            if p.repair_preview(r, existing)? && p.has_catalog(r)? {
                p.commit_repaired(r)?;
                return Ok(ItemDone::Repaired);
            }
        }
        _ => {}
    }
    p.download(r, false)?;
    Ok(if !existing && !was_packed {
        ItemDone::Downloaded
    } else {
        ItemDone::Updated
    })
}
fn apply_done(c: &mut BulkCounts, v: ItemDone) {
    match v {
        ItemDone::Skipped => c.skipped += 1,
        ItemDone::Unavailable => c.unavailable += 1,
        ItemDone::Repaired => c.repaired += 1,
        ItemDone::Downloaded => c.downloaded += 1,
        ItemDone::Updated => c.updated += 1,
    }
}
/// A round executor supplies scheduling only. Item behavior, retry selection,
/// accounting, ordering and failure classification remain in this reducer.
pub trait RoundExecutor {
    fn cancelled(&self) -> bool;
    fn wait_retry(&mut self, round: u8, min_ms: u64, max_ms: u64) -> Outcome<()>;
    fn execute_round(
        &mut self,
        round: u8,
        records: &[CostumeRecord],
        queue: &[usize],
        accept: &mut dyn FnMut(usize, Outcome<ItemDone>) -> Outcome<()>,
    ) -> Outcome<()>;
}
struct Sequential<'a, P>(&'a mut P);
impl<P: ItemPort> RoundExecutor for Sequential<'_, P> {
    fn cancelled(&self) -> bool {
        self.0.cancelled()
    }
    fn wait_retry(&mut self, round: u8, min_ms: u64, max_ms: u64) -> Outcome<()> {
        self.0.wait_retry(round, min_ms, max_ms)
    }
    fn execute_round(
        &mut self,
        _: u8,
        records: &[CostumeRecord],
        queue: &[usize],
        accept: &mut dyn FnMut(usize, Outcome<ItemDone>) -> Outcome<()>,
    ) -> Outcome<()> {
        for &i in queue {
            canceled(self.0)?;
            accept(i, process_item(self.0, &records[i]))?;
        }
        Ok(())
    }
}
pub fn run_bulk<P: ItemPort>(p: &mut P, records: &[CostumeRecord]) -> Outcome<BulkResult> {
    run_bulk_with(&mut Sequential(p), records)
}
pub fn run_bulk_with<E: RoundExecutor>(
    p: &mut E,
    records: &[CostumeRecord],
) -> Outcome<BulkResult> {
    let mut c = BulkCounts::default();
    let mut failures: BTreeMap<String, (usize, FailedItem)> = BTreeMap::new();
    let mut queue = (0..records.len()).collect::<Vec<_>>();
    for round in 0..=MAX_RETRY_ROUNDS {
        if round > 0 {
            queue = failures
                .values()
                .filter(|(_, f)| f.failure.retryable)
                .map(|(i, _)| *i)
                .collect();
            if queue.is_empty() {
                break;
            }
            let (lo, hi) = delay_range_ms(i32::from(round));
            p.wait_retry(round, lo, hi)?;
        }
        if p.cancelled() {
            return Err(TaskError::Cancelled);
        }
        p.execute_round(round, records, &queue, &mut |i, result| {
            let r = &records[i];
            let key = r.code.to_ascii_lowercase();
            if round > 0 {
                c.retry_attempts += 1
            }
            match result {
                Ok(done) => {
                    apply_done(&mut c, done);
                    if failures.remove(&key).is_some() {
                        c.recovered += 1;
                        c.failed -= 1;
                    }
                }
                Err(TaskError::Cancelled) => return Err(TaskError::Cancelled),
                Err(TaskError::Failed(e)) => {
                    if failures
                        .insert(
                            key,
                            (
                                i,
                                FailedItem {
                                    code: r.code.clone(),
                                    failure: classify(e),
                                    attempts: round + 1,
                                },
                            ),
                        )
                        .is_none()
                    {
                        c.failed += 1;
                    }
                }
            }
            Ok(())
        })?;
    }
    Ok(BulkResult {
        counts: c,
        failures: failures.into_values().map(|(_, f)| f).collect(),
    })
}
pub fn inspect_item<P: ItemPort>(p: &mut P, r: &CostumeRecord) -> Outcome<CacheStatus> {
    canceled(p)?;
    let archive = r.downloadable() && !p.is_packed(r)? && p.find_archive(r)?;
    p.inspect(r, archive, false)
}
pub fn reduce_audit(
    results: impl IntoIterator<Item = Outcome<CacheStatus>>,
) -> Outcome<AuditCounts> {
    let mut counts = AuditCounts::default();
    for result in results {
        match result {
            Ok(s) => counts.add(s),
            Err(TaskError::Failed(RetryError::LocalIo)) => counts.failed += 1,
            Err(e) => return Err(e),
        }
    }
    Ok(counts)
}
pub fn audit<P: ItemPort>(p: &mut P, records: &[CostumeRecord]) -> Outcome<AuditCounts> {
    reduce_audit(records.iter().map(|r| inspect_item(p, r)))
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SavedState {
    pub manifest: String,
    pub checked_ticks: i64,
    pub remote_count: u32,
    pub unique_costumes: u32,
    pub check_only: bool,
    pub full_audit: bool,
    pub counts: AuditCounts,
    pub downloaded: u32,
    pub updated: u32,
    pub retry_attempts: u32,
    pub recovered: u32,
}
impl SavedState {
    pub fn checked(
        manifest: String,
        ticks: i64,
        remote_count: u32,
        unique_costumes: u32,
        counts: AuditCounts,
    ) -> Self {
        Self {
            manifest,
            checked_ticks: ticks,
            remote_count,
            unique_costumes,
            check_only: true,
            full_audit: true,
            counts,
            downloaded: 0,
            updated: 0,
            retry_attempts: 0,
            recovered: 0,
        }
    }
    pub fn updated(mut self, c: &BulkCounts, incremental: Option<AuditCounts>) -> Self {
        self.check_only = false;
        self.downloaded = c.downloaded;
        self.updated = c.updated;
        self.retry_attempts = c.retry_attempts;
        self.recovered = c.recovered;
        self.counts = if let Some(delta) = incremental {
            let mut a = self.counts.merge(delta);
            a.failed += c.failed;
            if a.missing + a.outdated + a.preview > 0 {
                a.failed = a.failed.max(1)
            }
            a
        } else {
            AuditCounts {
                complete: c.ready(),
                unavailable: c.unavailable,
                failed: c.failed,
                ..Default::default()
            }
        };
        self
    }
}
pub trait StatePort {
    type Error;
    fn save_failures(
        &mut self,
        manifest: &str,
        ticks: i64,
        result: &BulkResult,
    ) -> Result<(), Self::Error>;
    fn save_state(&mut self, state: &SavedState) -> Result<(), Self::Error>;
}
/// Failure summary write is best-effort; final audit state write is required.
pub fn persist_bulk<P: StatePort>(
    p: &mut P,
    result: &BulkResult,
    state: &SavedState,
) -> Result<bool, P::Error> {
    let summary_saved = p
        .save_failures(&state.manifest, state.checked_ticks, result)
        .is_ok();
    p.save_state(state)?;
    Ok(summary_saved)
}
