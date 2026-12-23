use super::*;
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CostumeRequest {
    pub sex: i32,
    pub part: String,
    pub serial: i32,
    pub require_archive: bool,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum EnsureStatus {
    Local,
    VerifiedLocal,
    PreviewRepaired,
    OfficialRestored,
    OfflineVerification(RetryError),
    NoOfficialResource,
    PlayerOverride,
    DownloadFailed(RetryError),
}
impl EnsureStatus {
    pub fn succeeded(self) -> bool {
        matches!(
            self,
            Self::Local | Self::VerifiedLocal | Self::PreviewRepaired | Self::OfficialRestored
        )
    }
}
pub trait EnsurePort: ItemPort {
    fn wait_pack_migration(&mut self) -> Outcome<()>;
    fn ensure_paths(&mut self) -> Outcome<()>;
    /// This is the direct local asset existence probe (not necessarily a nonempty loose preview).
    fn local_catalog_exists(&mut self, code: &str) -> Outcome<bool>;
    fn local_archive_entry(&mut self, code: &str) -> Outcome<bool>;
    fn verified_record(&mut self, code: &str) -> Outcome<Option<CostumeRecord>>;
    fn enter_costume(&mut self, code: &str) -> Outcome<()>;
    fn exit_costume(&mut self, code: &str);
}
fn local<P: EnsurePort>(p: &mut P, code: &str, require_archive: bool) -> Outcome<bool> {
    Ok(p.local_catalog_exists(code)? && (!require_archive || p.local_archive_entry(code)?))
}
pub fn ensure<P: EnsurePort>(p: &mut P, q: &CostumeRequest) -> Outcome<EnsureStatus> {
    p.wait_pack_migration()?;
    p.ensure_paths()?;
    let code = costume_code(&q.part, q.serial, q.sex);
    if local(p, &code, q.require_archive)? {
        return Ok(EnsureStatus::Local);
    }
    let r = match p.verified_record(&code) {
        Ok(Some(r)) if r.downloadable() => r,
        Ok(_) => return Ok(EnsureStatus::NoOfficialResource),
        Err(TaskError::Cancelled) => return Err(TaskError::Cancelled),
        Err(TaskError::Failed(e)) => return Ok(EnsureStatus::OfflineVerification(e)),
    };
    p.enter_costume(&code)?;
    let result = ensure_inside(p, q, &code, &r);
    p.exit_costume(&code);
    match result {
        Ok(s) => Ok(s),
        Err(TaskError::Cancelled) => Err(TaskError::Cancelled),
        Err(TaskError::Failed(e)) => Ok(EnsureStatus::DownloadFailed(e)),
    }
}
fn ensure_inside<P: EnsurePort>(
    p: &mut P,
    q: &CostumeRequest,
    code: &str,
    r: &CostumeRecord,
) -> Outcome<EnsureStatus> {
    if local(p, code, q.require_archive)? {
        return Ok(EnsureStatus::Local);
    }
    if !p.folder_exists(r)? {
        p.try_restore_legacy(r)?
    }
    let mut archive = !p.is_packed(r)? && p.find_archive(r)?;
    let status = p.inspect(r, archive, q.require_archive)?;
    if status == CacheStatus::PlayerOverride {
        return Ok(EnsureStatus::PlayerOverride);
    }
    if status == CacheStatus::Complete && p.local_catalog_exists(code)? {
        return Ok(EnsureStatus::VerifiedLocal);
    }
    let mut process = r.clone();
    process.part = q.part.clone();
    if matches!(status, CacheStatus::MissingPreview | CacheStatus::Complete) {
        if !archive {
            archive = p.find_archive(r)?
        }
        if p.repair_preview(&process, archive)? && p.has_catalog(r)? {
            p.commit_repaired(r)?;
            return Ok(EnsureStatus::PreviewRepaired);
        }
    }
    p.download(&process, true)?;
    Ok(EnsureStatus::OfficialRestored)
}
