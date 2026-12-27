use super::*;
use yeguo_resource_manifest_core::can_reuse_full_audit;
fn first_pattern<'a>(
    text: &'a str,
    prefix: &str,
    suffix: &str,
    valid: impl Fn(u8) -> bool,
) -> Option<&'a str> {
    let b = text.as_bytes();
    for i in 0..b.len() {
        if b.get(i..i + prefix.len())
            .is_some_and(|p| p.eq_ignore_ascii_case(prefix.as_bytes()))
        {
            let start = i + prefix.len();
            let mut end = start;
            while end < b.len() && valid(b[end]) {
                end += 1
            }
            if end > start
                && b.get(end..end + suffix.len())
                    .is_some_and(|p| p.eq_ignore_ascii_case(suffix.as_bytes()))
            {
                return text.get(i..end + suffix.len());
            }
        }
    }
    None
}
pub fn main_js_name(text: &str) -> Option<&str> {
    first_pattern(text, "Main_", ".js", |b| b.is_ascii_digit())
}
pub fn resource_manifest_name(text: &str) -> Option<&str> {
    first_pattern(text, "resource_list_", ".txt", |b| {
        b.is_ascii_alphanumeric() || matches!(b, b'_' | b'-')
    })
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct VersionMarker {
    pub main: String,
    pub manifest: String,
}
impl VersionMarker {
    pub fn valid(&self) -> bool {
        main_js_name(&self.main) == Some(self.main.as_str())
            && resource_manifest_name(&self.manifest) == Some(self.manifest.as_str())
    }
}
pub fn cached_manifest<'a>(main: &str, marker: Option<&'a VersionMarker>) -> Option<&'a str> {
    marker
        .filter(|m| m.valid() && m.main == main)
        .map(|m| m.manifest.as_str())
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CatalogPlan {
    ReuseFullAudit,
    ConfirmOnly,
    AuditExisting,
    FetchNew,
}
pub fn catalog_plan(
    manifest: &str,
    previous: Option<&Snapshot>,
    audit: Option<&AuditState>,
    now: i64,
    automatic: bool,
    full_audit: bool,
    download: bool,
) -> CatalogPlan {
    if let Some(s) = previous.filter(|s| s.manifest_name == manifest) {
        if automatic && audit.is_some_and(|a| can_reuse_full_audit(s, a, download, now)) {
            CatalogPlan::ReuseFullAudit
        } else if !full_audit {
            CatalogPlan::ConfirmOnly
        } else {
            CatalogPlan::AuditExisting
        }
    } else {
        CatalogPlan::FetchNew
    }
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct RunMode {
    pub download: bool,
    pub full_audit: bool,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum JoinDecision {
    None,
    Start,
    Join,
    WaitThenRepair,
}
pub fn join_decision(
    active: Option<RunMode>,
    request: RunMode,
    observe_only: bool,
) -> JoinDecision {
    match active {
        None => {
            if observe_only {
                JoinDecision::None
            } else {
                JoinDecision::Start
            }
        }
        Some(a) => {
            if !observe_only
                && ((request.download && !a.download) || (request.full_audit && !a.full_audit))
            {
                JoinDecision::WaitThenRepair
            } else {
                JoinDecision::Join
            }
        }
    }
}
