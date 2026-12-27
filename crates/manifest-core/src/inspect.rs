use crate::{CostumeRecord, PRUNED_ARCHIVE_MARKER};
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CacheStatus {
    Complete,
    MissingArchive,
    OutdatedArchive,
    MissingPreview,
    NoOnlineResource,
    PlayerOverride,
}
/// A port bound to one costume. Loose archive can reside outside the portable directory
/// (e.g. a legacy cache). Text and digest readers distinguish missing files from errors.
pub trait CachePort {
    type Error;
    fn player_override(&self) -> Result<bool, Self::Error>;
    fn is_packed(&self) -> Result<bool, Self::Error>;
    fn packed_contains(&self, name: &str) -> Result<bool, Self::Error>;
    fn packed_text(&self, name: &str) -> Result<Option<String>, Self::Error>;
    fn packed_archive_md5(&self) -> Result<Option<String>, Self::Error>;
    fn loose_archive_nonempty(&self) -> Result<bool, Self::Error>;
    fn portable_preview_nonempty(&self) -> Result<bool, Self::Error>;
    fn portable_pruned_marker(&self) -> Result<Option<String>, Self::Error>;
    fn loose_archive_preview_nonempty(&self) -> Result<bool, Self::Error>;
    fn loose_stamp(&self) -> Result<Option<String>, Self::Error>;
    fn loose_archive_md5(&self) -> Result<String, Self::Error>;
    fn write_loose_stamp(&mut self, hash: &str) -> Result<(), Self::Error>;
}
fn matches_hash(text: Option<&str>, hash: &str) -> bool {
    text.is_some_and(|s| s.trim().eq_ignore_ascii_case(hash))
}
pub fn inspect<P: CachePort>(
    r: &CostumeRecord,
    p: &mut P,
    require_archive: bool,
) -> Result<CacheStatus, P::Error> {
    use CacheStatus::*;
    if p.player_override()? {
        return Ok(PlayerOverride);
    }
    if !r.downloadable() {
        return Ok(NoOnlineResource);
    }
    if p.is_packed()? {
        if !p.packed_contains("asset.zip")? {
            if !require_archive
                && p.packed_contains("catalog.png")?
                && let Some(marker) = p.packed_text(PRUNED_ARCHIVE_MARKER)?
            {
                return Ok(if matches_hash(Some(&marker), &r.hash) {
                    Complete
                } else {
                    OutdatedArchive
                });
            }
            return Ok(MissingArchive);
        }
        let stamp = p.packed_text("source_hash.txt")?;
        if !matches_hash(stamp.as_deref(), &r.hash) {
            let Some(digest) = p.packed_archive_md5()? else {
                return Ok(MissingArchive);
            };
            if !matches_hash(Some(&digest), &r.hash) {
                return Ok(OutdatedArchive);
            }
        }
        return Ok(if p.packed_contains("catalog.png")? {
            Complete
        } else {
            MissingPreview
        });
    }
    if !p.loose_archive_nonempty()? {
        if !require_archive
            && p.portable_preview_nonempty()?
            && let Some(marker) = p.portable_pruned_marker()?
        {
            return Ok(if matches_hash(Some(&marker), &r.hash) {
                Complete
            } else {
                OutdatedArchive
            });
        }
        return Ok(MissingArchive);
    }
    let stamp = p.loose_stamp()?;
    if !matches_hash(stamp.as_deref(), &r.hash) {
        let digest = p.loose_archive_md5()?;
        if !matches_hash(Some(&digest), &r.hash) {
            return Ok(OutdatedArchive);
        }
        // C# writes an optimization stamp only after a successful actual digest; write failure
        // is best-effort and must not convert a valid archive into a failed audit.
        let _ = p.write_loose_stamp(&r.hash);
    }
    Ok(if p.loose_archive_preview_nonempty()? {
        Complete
    } else {
        MissingPreview
    })
}
