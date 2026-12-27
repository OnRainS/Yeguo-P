use super::*;
use std::collections::BTreeMap;
pub type Names = BTreeMap<String, String>;
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct SourceCache {
    pub hash: Option<String>,
    pub names: Option<Names>,
}
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct NameCache {
    pub prop: SourceCache,
    pub item: SourceCache,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum NameSource {
    Prop,
    Item,
}
impl NameSource {
    pub fn logical(self) -> &'static str {
        match self {
            Self::Prop => "config/propConfig.json",
            Self::Item => "config/itemConfig.json",
        }
    }
}
pub trait NamePort {
    fn cancelled(&self) -> bool;
    fn load_cache(&mut self) -> NameCache;
    /// Only actual HTTP/timeout/JSON/invalid-data errors are handled as stale-cache fallback.
    fn fetch_names(&mut self, source: NameSource, hash: &str) -> Outcome<Names>;
    fn save_cache(&mut self, cache: &NameCache) -> Outcome<()>;
}
pub fn load_names<P: NamePort>(p: &mut P, m: &Manifest) -> Outcome<Names> {
    let mut cache = p.load_cache();
    let mut changed = false;
    for kind in [NameSource::Prop, NameSource::Item] {
        let Some(hash) = m.get(kind.logical()).filter(|h| !h.trim().is_empty()) else {
            continue;
        };
        let source = match kind {
            NameSource::Prop => &mut cache.prop,
            NameSource::Item => &mut cache.item,
        };
        if source
            .hash
            .as_deref()
            .is_some_and(|h| h.eq_ignore_ascii_case(hash))
            && source.names.is_some()
        {
            if kind == NameSource::Prop && source.names.as_ref().is_some_and(|n| n.len() > 1000) {
                break;
            }
            continue;
        }
        match p.fetch_names(kind, hash) {
            Ok(n) => {
                source.hash = Some(hash.into());
                source.names = Some(n);
                changed = true;
                if kind == NameSource::Prop && source.names.as_ref().is_some_and(|n| n.len() > 1000)
                {
                    break;
                }
            }
            Err(TaskError::Failed(
                RetryError::Http(..) | RetryError::Timeout | RetryError::InvalidData,
            )) if !p.cancelled() => {}
            Err(e) => return Err(e),
        }
    }
    if p.cancelled() {
        return Err(TaskError::Cancelled);
    }
    if changed {
        p.save_cache(&cache)?
    }
    let mut result = cache.item.names.unwrap_or_default();
    result.extend(cache.prop.names.unwrap_or_default());
    Ok(result)
}
pub trait ConfigPort {
    fn cancelled(&self) -> bool;
    /// Returns valid cached JSON only if both files exist and hash matches; malformed/local I/O is None.
    fn load_valid(&mut self, hash: &str) -> Option<String>;
    /// Returns valid JSON array data only; invalid download is an error and must not change cache.
    fn fetch_valid(&mut self, hash: &str) -> Outcome<String>;
    fn save_pair(&mut self, hash: &str, json: &str) -> Outcome<()>;
}
pub fn load_config<P: ConfigPort>(p: &mut P, hash: &str) -> Outcome<String> {
    if let Some(cached) = p.load_valid(hash) {
        return Ok(cached);
    }
    let json = p.fetch_valid(hash)?;
    if p.cancelled() {
        return Err(TaskError::Cancelled);
    }
    p.save_pair(hash, &json)?;
    Ok(json)
}
