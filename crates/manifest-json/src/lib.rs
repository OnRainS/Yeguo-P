#![forbid(unsafe_code)]
mod cache_io;
pub use cache_io::*;
use chrono::{DateTime, NaiveDateTime, Utc};
use serde_json::{Value, json};
use std::collections::HashMap;
use yeguo_resource_manifest_core::*;
const UNIX_EPOCH_TICKS: i64 = 621_355_968_000_000_000;
fn parsed_time(s: &str) -> Option<i64> {
    let dt = DateTime::parse_from_rfc3339(s)
        .map(|d| d.with_timezone(&Utc))
        .ok()
        .or_else(|| {
            NaiveDateTime::parse_from_str(s, "%Y-%m-%dT%H:%M:%S%.f")
                .ok()
                .map(|d| d.and_utc())
        })?;
    let t = dt
        .timestamp()
        .checked_mul(10_000_000)?
        .checked_add(UNIX_EPOCH_TICKS)?
        .checked_add(i64::from(dt.timestamp_subsec_nanos() / 100))?;
    (t > 0 && t <= 3_155_378_975_999_999_999).then_some(t)
}
fn formatted_time(t: i64) -> Option<String> {
    let unix = t.checked_sub(UNIX_EPOCH_TICKS)?;
    let dt = DateTime::<Utc>::from_timestamp(
        unix.div_euclid(10_000_000),
        (unix.rem_euclid(10_000_000) * 100) as u32,
    )?;
    Some(dt.to_rfc3339_opts(chrono::SecondsFormat::AutoSi, true))
}
fn ci<'a>(v: &'a Value, name: &str) -> Option<&'a Value> {
    v.as_object()?
        .iter()
        .find(|(k, _)| k.eq_ignore_ascii_case(name))
        .map(|(_, v)| v)
}
pub fn load_cache_json(text: &str) -> Option<Snapshot> {
    let root: Value = serde_json::from_str(text.trim_start_matches('\u{feff}')).ok()?;
    if ci(&root, "schema")?.as_i64()? != 1 {
        return None;
    }
    let name = ci(&root, "manifest")?.as_str()?.to_owned();
    let checked = parsed_time(ci(&root, "verifiedUtc")?.as_str()?)?;
    let mut items = vec![];
    for v in ci(&root, "records")?.as_array()? {
        items.push(CostumeRecord {
            code: ci(v, "code")?.as_str()?.to_owned(),
            part: ci(v, "part")?.as_str()?.to_owned(),
            url: ci(v, "url")?.as_str()?.to_owned(),
            hash: ci(v, "hash")?.as_str()?.to_owned(),
            use_mask: ci(v, "useMask").map_or(Some(false), Value::as_bool)?,
        });
    }
    Snapshot::restore(name, checked, items)
}
pub fn save_cache_json(s: &Snapshot) -> Option<String> {
    let records=s.records().iter().map(|r|json!({"Code":r.code,"Part":r.part,"Url":r.url,"Hash":r.hash,"UseMask":r.use_mask,"Downloadable":r.downloadable()})).collect::<Vec<_>>();
    Some(json!({"schema":1,"manifest":s.manifest_name,"verifiedUtc":formatted_time(s.verified_ticks)?,"records":records}).to_string())
}
fn int(v: Option<&Value>) -> Option<i32> {
    match v {
        None | Some(Value::Null) => Some(0),
        Some(v) => {
            if let Some(n) = v.as_i64() {
                i32::try_from(n).ok()
            } else if let Some(s) = v.as_str() {
                s.trim().parse().ok()
            } else if let Some(b) = v.as_bool() {
                Some(i32::from(b))
            } else if let Some(f) = v.as_f64() {
                let n = f.round_ties_even();
                (n >= i32::MIN as f64 && n <= i32::MAX as f64).then_some(n as i32)
            } else {
                None
            }
        }
    }
}
fn boolean(v: Option<&Value>) -> Option<bool> {
    match v {
        None | Some(Value::Null) => Some(false),
        Some(v) => v
            .as_bool()
            .or_else(|| v.as_f64().map(|n| n != 0.0))
            .or_else(|| {
                v.as_str()
                    .and_then(|s| match s.trim().to_ascii_lowercase().as_str() {
                        "true" => Some(true),
                        "false" => Some(false),
                        _ => None,
                    })
            }),
    }
}
fn string(v: Option<&Value>) -> Option<String> {
    match v {
        None | Some(Value::Null) => Some(String::new()),
        Some(Value::String(s)) => Some(s.clone()),
        Some(Value::Bool(b)) => Some(if *b { "True" } else { "False" }.into()),
        Some(v) if v.is_number() => Some(v.to_string()),
        _ => None,
    }
}
pub fn from_live_json(
    name: &str,
    index_json: &str,
    render_json: &str,
    manifest: &Manifest,
    verified_ticks: i64,
) -> Option<Snapshot> {
    let index: Value = serde_json::from_str(index_json).ok()?;
    let render: Value = serde_json::from_str(render_json).ok()?;
    let mut items = vec![];
    let mut masks = HashMap::new();
    for v in index.as_array()?.iter().filter(|v| v.is_object()) {
        let part = string(v.get("part"))?;
        let serial = int(v.get("serial"))?;
        let sex = int(v.get("sex"))?;
        if part.trim().is_empty() || serial <= 0 {
            continue;
        }
        let logical = string(v.get("logical"))?;
        let code = costume_code(&part, serial, sex);
        masks.insert(
            code.clone(),
            boolean(render.get(&code).and_then(|v| v.get("useMask")))?,
        );
        items.push(IndexItem {
            part,
            serial,
            sex,
            logical,
        });
    }
    Some(Snapshot::from_live(
        name.into(),
        items,
        &masks,
        manifest,
        verified_ticks,
    ))
}
pub fn audit_state_json(text: &str) -> Option<AuditState> {
    let v: Value = serde_json::from_str(text).ok()?;
    let i = |k| v.get(k).filter(|v| !v.is_null()).and_then(|v| int(Some(v)));
    Some(AuditState {
        manifest: string(v.get("manifest"))?,
        unique_costumes: i("uniqueCostumes"),
        failed: i("failed"),
        full_audit: v.get("fullAudit").and_then(|v| boolean(Some(v))),
        checked_ticks: v
            .get("checkedAt")
            .and_then(Value::as_str)
            .and_then(parsed_time),
        check_only: v.get("checkOnly").and_then(|v| boolean(Some(v))),
        complete: i("complete"),
        missing: i("missing"),
        outdated: i("outdated"),
        preview: i("preview"),
        unavailable: i("unavailable"),
        overrides: i("overrides"),
    })
}
pub fn datetime_ticks(s: &str) -> Option<i64> {
    parsed_time(s)
}
