#![forbid(unsafe_code)]
mod files;
pub use files::*;
use serde_json::{Value, json};
use std::collections::BTreeSet;
use yeguo_resource_index_core::*;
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
fn string(v: Option<&Value>) -> Option<String> {
    match v {
        None | Some(Value::Null) => Some(String::new()),
        Some(Value::String(s)) => Some(s.clone()),
        Some(Value::Bool(b)) => Some(if *b { "True" } else { "False" }.into()),
        Some(v) if v.is_number() => Some(v.to_string()),
        _ => None,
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
pub fn parse_array(text: &str) -> Option<Vec<Value>> {
    serde_json::from_str::<Value>(text.trim_start_matches('\u{feff}'))
        .ok()?
        .as_array()
        .cloned()
}
pub fn parse_official_names(data: &[Value]) -> Option<Names> {
    let mut result = Names::new();
    for x in data.iter().filter(|v| v.is_object()) {
        let id = int(["type", "Type", "Id", "id"]
            .into_iter()
            .find_map(|k| x.get(k).filter(|v| !v.is_null())))?;
        let name = string(
            ["name", "Name"]
                .into_iter()
                .find_map(|k| x.get(k).filter(|v| !v.is_null())),
        )?;
        let n = name.trim();
        let len = n.encode_utf16().count();
        if id > 0 && (1..=80).contains(&len) && !n.contains('\u{fffd}') {
            result.insert(id.to_string(), n.into());
        }
    }
    Some(result)
}
#[derive(Debug, Clone, PartialEq)]
pub struct Catalog {
    pub items: Vec<Value>,
    pub render: Value,
    pub source: String,
    pub missing_urls: u32,
}
pub fn build_catalog(config: &[Value], manifest: &Manifest) -> Option<Catalog> {
    let logical_by_code = manifest.costume_logical();
    let hash = manifest.get("config/costumeConfig.json")?;
    let source = format!("{SITE_ROOT}config/{hash}_costumeConfig.json");
    let mut out = Catalog {
        items: vec![],
        render: json!({}),
        source,
        missing_urls: 0,
    };
    for row in config.iter().filter(|v| v.is_object()) {
        let part = string(row.get("part"))?;
        let serial = int(row.get("serial"))?;
        let sex = int(row.get("sex"))?;
        let kind = int(row.get("type"))?;
        if part.is_empty() || serial <= 0 {
            continue;
        }
        let code = costume_code(&part, serial, sex);
        let logical = logical_by_code.get(&code.to_ascii_lowercase());
        let url = logical
            .and_then(|l| manifest.get(l).map(|h| (l, h)))
            .map(|(l, h)| {
                let (folder, file) = l.rsplit_once('/').unwrap_or(("", l));
                let folder = if folder.is_empty() {
                    String::new()
                } else {
                    format!("{folder}/")
                };
                format!("{SITE_ROOT}{folder}{h}_{file}")
            });
        if url.is_none() {
            out.missing_urls += 1;
        }
        out.items.push(json!({"type":kind,"part":part,"sex":sex,"serial":serial,"logical":logical.map(String::as_str).unwrap_or(""),"url":url.unwrap_or_default()}));
        out.render[code] = json!({"type":kind,"coverHead":boolean(row.get("coverHead"))?,"useMask":boolean(row.get("useMask"))?,"motionName":string(row.get("motionName"))?,"displaytemplate":boolean(row.get("displaytemplate"))?});
    }
    Some(out)
}
#[derive(Debug, Clone, PartialEq)]
pub struct MergedIndex {
    pub index: Value,
    pub render: Value,
    pub remote_names: Option<Names>,
}
pub fn merge_index(
    mut catalog: Catalog,
    manifest: &str,
    prior: Option<&[Value]>,
    bundled: &Names,
    user: &Names,
    remote: &Names,
) -> Option<MergedIndex> {
    let mut live_types = BTreeSet::new();
    for row in &catalog.items {
        if row.is_object() {
            live_types.insert(int(row.get("type"))?);
        }
    }
    let mut names = Names::new();
    for map in [bundled, user] {
        for (k, v) in map {
            if !v.trim().is_empty() {
                names.insert(k.clone(), v.clone());
            }
        }
    }
    if let Some(prior) = prior {
        for row in prior.iter().filter(|v| v.is_object()) {
            let id = int(row.get("type"))?;
            let logical = string(row.get("logical"))?;
            if logical
                .get(..7)
                .is_some_and(|s| s.eq_ignore_ascii_case("player:"))
                && live_types.insert(id)
            {
                catalog.items.push(row.clone());
            }
            let name = string(row.get("name"))?;
            if !name.trim().is_empty() {
                names.insert(id.to_string(), name);
            }
        }
    }
    for (k, v) in remote {
        if !v.trim().is_empty() {
            names.insert(k.clone(), v.clone());
        }
    }
    for row in catalog.items.iter_mut().filter(|v| v.is_object()) {
        let id = int(row.get("type"))?.to_string();
        let name = string(row.get("name"))?;
        if name.trim().is_empty()
            && let Some(n) = names.get(&id)
        {
            row["name"] = json!(n);
        }
    }
    let index = json!({"source":catalog.source,"manifest":manifest,"count":catalog.items.len(),"missingUrls":catalog.missing_urls,"items":catalog.items});
    Some(MergedIndex {
        index,
        render: catalog.render,
        remote_names: (!remote.is_empty()).then_some(remote.clone()),
    })
}
