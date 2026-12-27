#![forbid(unsafe_code)]
mod inspect;
mod plan;
pub use inspect::*;
pub use plan::*;
use std::collections::{HashMap, HashSet};
pub const SITE_ROOT: &str = "https://web.picatown.com/release/res/";
pub const PRUNED_ARCHIVE_MARKER: &str = "official_archive_pruned.flag";
fn key(s: &str) -> String {
    s.to_ascii_lowercase()
}
fn starts_ci(s: &str, prefix: &str) -> bool {
    s.get(..prefix.len())
        .is_some_and(|p| p.eq_ignore_ascii_case(prefix))
}
fn filename_without_ext(s: &str) -> &str {
    let f = s.rsplit(['/', '\\']).next().unwrap_or(s);
    f.rsplit_once('.').map_or(f, |(base, _)| base)
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CostumeRecord {
    pub code: String,
    pub part: String,
    pub url: String,
    pub hash: String,
    pub use_mask: bool,
}
impl CostumeRecord {
    pub fn downloadable(&self) -> bool {
        !self.url.is_empty() && self.hash.len() == 32
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Manifest {
    entries: Vec<(String, String)>,
    index: HashMap<String, usize>,
}
impl Manifest {
    pub fn parse(text: &str) -> Self {
        let mut result = Self {
            entries: vec![],
            index: HashMap::new(),
        };
        for raw in text.split(['\r', '\n']) {
            if let Some((k, v)) = raw.split_once(',') {
                let (k, v) = (k.trim(), v.trim());
                if !k.is_empty() && !v.is_empty() {
                    let lower = key(k);
                    if let Some(&i) = result.index.get(&lower) {
                        result.entries[i].1 = v.into()
                    } else {
                        result.index.insert(lower, result.entries.len());
                        result.entries.push((k.into(), v.into()));
                    }
                }
            }
        }
        result
    }
    pub fn get(&self, name: &str) -> Option<&str> {
        self.index
            .get(&key(name))
            .map(|&i| self.entries[i].1.as_str())
    }
    pub fn entries(&self) -> impl Iterator<Item = (&str, &str)> {
        self.entries.iter().map(|(a, b)| (a.as_str(), b.as_str()))
    }
    pub fn costume_logical(&self) -> HashMap<String, String> {
        let mut map = HashMap::new();
        for (k, _) in self.entries() {
            if starts_ci(k, "actorCostume/")
                && k.get(k.len().saturating_sub(4)..)
                    .is_some_and(|s| s.eq_ignore_ascii_case(".zip"))
            {
                map.entry(key(filename_without_ext(k)))
                    .or_insert(k.to_owned());
            }
        }
        map
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct IndexItem {
    pub part: String,
    pub serial: i32,
    pub sex: i32,
    pub logical: String,
}
pub fn costume_code(part: &str, serial: i32, sex: i32) -> String {
    let prefix = match sex {
        1 => "m",
        2 => "f",
        _ => "u",
    };
    format!("{prefix}_{part}{serial:03}")
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Snapshot {
    pub manifest_name: String,
    pub verified_ticks: i64,
    records: Vec<CostumeRecord>,
    index: HashMap<String, usize>,
}
impl Snapshot {
    pub fn from_live(
        name: String,
        items: impl IntoIterator<Item = IndexItem>,
        masks: &HashMap<String, bool>,
        manifest: &Manifest,
        verified_ticks: i64,
    ) -> Self {
        let mut result = Self::new(name, verified_ticks);
        for item in items {
            if item.part.trim().is_empty()
                || item.serial <= 0
                || starts_ci(&item.logical, "player:")
            {
                continue;
            }
            let code = costume_code(&item.part, item.serial, item.sex);
            let mut url = String::new();
            let mut hash = String::new();
            if starts_ci(&item.logical, "actorCostume/")
                && filename_without_ext(&item.logical).eq_ignore_ascii_case(&code)
                && let Some(digest) = manifest.get(&item.logical)
                && digest.len() == 32
                && digest.bytes().all(|b| b.is_ascii_hexdigit())
            {
                let (folder, file) = item
                    .logical
                    .rsplit_once('/')
                    .expect("prefix requires slash");
                hash = digest.into();
                url = format!("{SITE_ROOT}{folder}/{hash}_{file}");
            }
            let record = CostumeRecord {
                use_mask: masks.get(&code).copied().unwrap_or(false),
                code,
                part: item.part,
                url,
                hash,
            };
            let k = key(&record.code);
            if let Some(&i) = result.index.get(&k) {
                if !result.records[i].downloadable() && record.downloadable() {
                    result.records[i] = record;
                }
            } else {
                result.index.insert(k, result.records.len());
                result.records.push(record);
            }
        }
        result
    }
    fn new(manifest_name: String, verified_ticks: i64) -> Self {
        Self {
            manifest_name,
            verified_ticks,
            records: vec![],
            index: HashMap::new(),
        }
    }
    pub fn restore(name: String, verified_ticks: i64, records: Vec<CostumeRecord>) -> Option<Self> {
        if !valid_manifest_name(&name) || records.is_empty() {
            return None;
        }
        let mut result = Self::new(name, verified_ticks);
        for record in records {
            if !valid_record(&record) {
                return None;
            }
            let k = key(&record.code);
            if result.index.insert(k, result.records.len()).is_some() {
                return None;
            }
            result.records.push(record);
        }
        result
            .records
            .iter()
            .any(CostumeRecord::downloadable)
            .then_some(result)
    }
    pub fn records(&self) -> &[CostumeRecord] {
        &self.records
    }
    pub fn count(&self) -> usize {
        self.records.len()
    }
    pub fn get(&self, code: &str) -> Option<&CostumeRecord> {
        self.index.get(&key(code)).map(|&i| &self.records[i])
    }
    pub fn can_download(&self, code: &str) -> bool {
        self.get(code).is_some_and(CostumeRecord::downloadable)
    }
    pub fn is_fresh(&self, now_ticks: i64) -> bool {
        now_ticks
            .checked_sub(self.verified_ticks)
            .is_some_and(|v| (0..864_000_000_000).contains(&v))
    }
    pub fn revalidated(&self, now_ticks: i64) -> Self {
        let mut new = self.clone();
        new.verified_ticks = now_ticks;
        new
    }
}
pub fn valid_manifest_name(s: &str) -> bool {
    let s = s.strip_suffix('\n').unwrap_or(s);
    s.strip_prefix("resource_list_")
        .and_then(|p| p.strip_suffix(".txt"))
        .is_some_and(|p| {
            !p.is_empty()
                && p.bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-')
        })
}
pub fn valid_record(r: &CostumeRecord) -> bool {
    let Some((sex, tail)) = r.code.split_once('_') else {
        return false;
    };
    if !matches!(sex, "m" | "f" | "u")
        || r.part.is_empty()
        || !r.part.bytes().all(|b| b.is_ascii_alphabetic())
        || !tail
            .strip_prefix(&r.part)
            .is_some_and(|v| !v.is_empty() && v.bytes().all(|b| b.is_ascii_digit()))
    {
        return false;
    }
    if r.url.is_empty() && r.hash.is_empty() {
        return true;
    }
    r.downloadable()
        && r.hash.bytes().all(|b| b.is_ascii_hexdigit())
        && valid_official_url(&r.url, &r.hash, &r.code)
}
fn valid_official_url(raw: &str, hash: &str, code: &str) -> bool {
    // Official manifest paths are plain HTTPS absolute paths. Reject noncanonical or
    // ambiguous authority/path encodings rather than widening the download boundary.
    let raw = raw.trim();
    if raw.contains(['?', '#', '\\']) {
        return false;
    }
    let Some(rest) = raw.get(8..).filter(|_| starts_ci(raw, "https://")) else {
        return false;
    };
    let Some((authority, path)) = rest.split_once('/') else {
        return false;
    };
    if !authority.eq_ignore_ascii_case("web.picatown.com")
        && !authority.eq_ignore_ascii_case("web.picatown.com:443")
    {
        return false;
    }
    let path = format!("/{path}");
    if path.split('/').any(|v| matches!(v, "." | "..")) || path.contains('%') {
        return false;
    }
    starts_ci(&path, "/release/res/actorCostume/")
        && path
            .get(path.len().saturating_sub(hash.len() + code.len() + 6)..)
            .is_some_and(|p| p.eq_ignore_ascii_case(&format!("/{hash}_{code}.zip")))
}
pub fn append_only_delta<'a>(
    previous: &Snapshot,
    current: &'a Snapshot,
) -> Option<Vec<&'a CostumeRecord>> {
    let mut seen = HashSet::new();
    let mut added = vec![];
    for item in current.records() {
        if let Some(old) = previous.get(&item.code) {
            seen.insert(key(&item.code));
            if old.part != item.part
                || !old.hash.eq_ignore_ascii_case(&item.hash)
                || old.url != item.url
                || old.use_mask != item.use_mask
                || old.downloadable() != item.downloadable()
            {
                return None;
            }
        } else {
            added.push(item)
        }
    }
    (seen.len() == previous.count()).then_some(added)
}
