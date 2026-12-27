use std::{
    collections::{HashMap, HashSet},
    fs::{self, File},
    io::{self, Read, Seek, SeekFrom},
    path::PathBuf,
    sync::Mutex,
    time::SystemTime,
};
pub const MAX_ASSET: usize = 32 * 1024 * 1024;
const VERSION_MANIFEST: &str = "@flash-versions";
fn ident(s: &str) -> bool {
    !s.is_empty()
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-')
}
fn version(s: &str) -> bool {
    !s.is_empty()
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'-' | b'.'))
}
fn eq(a: &str, b: &str) -> bool {
    a.eq_ignore_ascii_case(b)
}
fn pref(a: &str, b: &str) -> bool {
    a.get(..b.len()).is_some_and(|v| eq(v, b))
}
fn suf(a: &str, b: &str) -> bool {
    a.len() >= b.len() && a.get(a.len() - b.len()..).is_some_and(|v| eq(v, b))
}
fn strip_hash(s: &str) -> &str {
    if s.len() > 33
        && s.as_bytes()[..32].iter().all(u8::is_ascii_hexdigit)
        && s.as_bytes()[32] == b'_'
    {
        &s[33..]
    } else {
        s
    }
}
pub fn safe_relative(path: &str) -> Option<String> {
    let s = path.replace('\\', "/");
    if s.split('/').any(|p| {
        p.is_empty()
            || p == "."
            || p == ".."
            || !p
                .bytes()
                .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'-' | b'.'))
    }) {
        None
    } else {
        Some(s)
    }
}
// Conservative parser for the known CEF static resource URL namespace only.
// Do not accept credentials, non-default ports, escapes or dot-segment aliases.
pub fn resource_key(url: &str) -> Option<String> {
    let (scheme, rest) = url.split_once("://")?;
    if !eq(scheme, "http") && !eq(scheme, "https") {
        return None;
    }
    let i = rest.find('/')?;
    let (authority, rest) = rest.split_at(i);
    let host = if let Some((h, port)) = authority.split_once(':') {
        if (!eq(scheme, "https") || port != "443") && (!eq(scheme, "http") || port != "80") {
            return None;
        }
        h
    } else {
        authority
    };
    if host.contains('@') {
        return None;
    }
    let no_fragment = rest.split('#').next()?;
    let (path, query) = no_fragment
        .split_once('?')
        .map_or((no_fragment, None), |(p, q)| (p, Some(q)));
    if eq(host, "cct.picatown.com") {
        let vprefix = "/fpktgame20120715/config/rv/";
        if pref(path, vprefix) && suf(path, "/resVersion.xml") {
            let v = &path[vprefix.len()..path.len() - "/resVersion.xml".len()];
            if !v.is_empty() && v.bytes().all(|b| b.is_ascii_digit() || b == b'_') {
                return Some(VERSION_MANIFEST.into());
            }
        }
        let prefix = "/fpktgame20120715/res/";
        if !pref(path, prefix) || !suf(path, ".swf") {
            return None;
        }
        let path = &path[prefix.len()..];
        let parts = path.split('/').collect::<Vec<_>>();
        const FOLDERS: [&str; 22] = [
            "furni",
            "npc",
            "pet",
            "animal",
            "forest",
            "scene",
            "floor",
            "wall",
            "door",
            "actorCostume",
            "petCostume",
            "item",
            "flower",
            "egg",
            "crop",
            "dish",
            "equipment",
            "faceLook",
            "bmd",
            "roombg",
            "animation",
            "effect",
        ];
        if parts.len() > 1
            && (!FOLDERS.iter().any(|f| eq(parts[0], f))
                || parts[1..parts.len() - 1].iter().any(|x| !ident(x)))
        {
            return None;
        }
        let file = *parts.last()?;
        if !ident(&file[..file.len() - 4]) {
            return None;
        }
        return match query {
            None | Some("") => Some(path.into()),
            Some(q) => q
                .strip_prefix("v=")
                .filter(|v| version(v))
                .map(|_| format!("{path}?{q}")),
        };
    }
    let prefix = "/release/res/";
    if !eq(host, "web.picatown.com") || !pref(path, prefix) || !suf(path, ".zip") {
        return None;
    }
    let path = &path[prefix.len()..];
    safe_relative(path)?;
    if let Some((dir, file)) = path.rsplit_once('/') {
        Some(format!("{dir}/{}", strip_hash(file)))
    } else {
        let file = strip_hash(path);
        let lower = file.to_ascii_lowercase();
        (lower.len() == 10
            && lower.starts_with("actor")
            && matches!(lower.as_bytes()[5], b'2'..=b'8')
            && lower.ends_with(".zip"))
        .then(|| file.to_owned())
    }
}
#[derive(Clone, Debug)]
struct Entry {
    address: u32,
    length: usize,
    created: i64,
    offset: u64,
    url: Vec<u8>,
}
fn u32at(b: &[u8], i: usize) -> u32 {
    u32::from_le_bytes(b[i..i + 4].try_into().unwrap())
}
fn i32at(b: &[u8], i: usize) -> i32 {
    i32::from_le_bytes(b[i..i + 4].try_into().unwrap())
}
fn i64at(b: &[u8], i: usize) -> i64 {
    i64::from_le_bytes(b[i..i + 8].try_into().unwrap())
}
fn read_u32(f: &mut File) -> io::Result<u32> {
    let mut b = [0; 4];
    f.read_exact(&mut b)?;
    Ok(u32::from_le_bytes(b))
}
fn read_i32(f: &mut File) -> io::Result<i32> {
    Ok(read_u32(f)? as i32)
}
#[derive(Debug)]
pub struct NativeIndex {
    root: PathBuf,
    entries: HashMap<String, Entry>,
    invalid: Mutex<HashSet<String>>,
    versions: HashMap<String, String>,
    stamp: Option<SystemTime>,
}
impl NativeIndex {
    pub fn open(root: PathBuf) -> Self {
        let stamp = fs::metadata(root.join("data_1"))
            .and_then(|m| m.modified())
            .ok();
        let mut this = Self {
            root,
            entries: HashMap::new(),
            invalid: Mutex::new(HashSet::new()),
            versions: HashMap::new(),
            stamp,
        };
        let _ = this.load();
        if let Some(bytes) = this.read(VERSION_MANIFEST) {
            this.versions = manifest::versions(&bytes).unwrap_or_default();
        }
        this
    }
    pub fn stamp(&self) -> Option<SystemTime> {
        self.stamp
    }
    pub fn has_invalid_entries(&self) -> bool {
        !self.invalid.lock().unwrap().is_empty()
    }
    fn load(&mut self) -> io::Result<()> {
        let mut idx = File::open(self.root.join("index"))?;
        let mut blocks = File::open(self.root.join("data_1"))?;
        if read_u32(&mut idx)? != 0xc103cac3 || read_u32(&mut idx)? != 0x20001 {
            return Ok(());
        }
        idx.seek(SeekFrom::Start(28))?;
        let buckets = read_i32(&mut idx)?;
        if !(1..=1048576).contains(&buckets) || idx.metadata()?.len() != 368 + buckets as u64 * 4 {
            return Ok(());
        }
        idx.seek(SeekFrom::Start(368))?;
        let mut seen = HashSet::new();
        for _ in 0..buckets {
            let mut address = read_u32(&mut idx)?;
            for _ in 0..1024 {
                if address & 0xf0ff0000 != 0xa0010000 || !seen.insert(address) {
                    break;
                }
                let offset = 8192 + (address & 65535) as u64 * 256;
                if offset + 256 > blocks.metadata()?.len() {
                    break;
                }
                blocks.seek(SeekFrom::Start(offset))?;
                let mut b = [0; 256];
                if blocks.read_exact(&mut b).is_err() {
                    break;
                }
                address = u32at(&b, 4);
                let key_len = i32at(&b, 32);
                if i32at(&b, 20) != 0
                    || !(12..=159).contains(&key_len)
                    || u32at(&b, 36) != 0
                    || b[96 + key_len as usize] != 0
                {
                    continue;
                }
                let url = b[96..96 + key_len as usize].to_vec();
                let Some(key) = resource_key(&String::from_utf8_lossy(&url)) else {
                    continue;
                };
                let length = i32at(&b, 44);
                if length < 8 || length as usize > MAX_ASSET {
                    continue;
                }
                let created = i64at(&b, 24);
                let key = key.to_ascii_lowercase();
                if self
                    .entries
                    .get(&key)
                    .is_none_or(|old| created > old.created)
                {
                    self.entries.insert(
                        key,
                        Entry {
                            address: u32at(&b, 60),
                            length: length as usize,
                            created,
                            offset,
                            url,
                        },
                    );
                }
            }
        }
        Ok(())
    }
    pub fn resolve_key(&self, key: &str) -> String {
        self.versions
            .get(&key.to_ascii_lowercase())
            .map_or_else(|| key.into(), |v| format!("{key}?v={v}"))
    }
    pub fn identity(&self, key: &str) -> Option<String> {
        let lower = key.to_ascii_lowercase();
        if self.invalid.lock().unwrap().contains(&lower) {
            return None;
        }
        let e = self.entries.get(&lower)?;
        Some(format!("{key}|{}|{}|{}", e.created, e.address, e.length))
    }
    fn still_current(&self, e: &Entry) -> bool {
        let Ok(mut f) = File::open(self.root.join("data_1")) else {
            return false;
        };
        if f.seek(SeekFrom::Start(e.offset)).is_err() {
            return false;
        }
        let mut b = [0; 256];
        if f.read_exact(&mut b).is_err() {
            return false;
        }
        i32at(&b, 20) == 0
            && i64at(&b, 24) == e.created
            && i32at(&b, 32) == e.url.len() as i32
            && i32at(&b, 44) == e.length as i32
            && u32at(&b, 60) == e.address
            && b[96..96 + e.url.len()] == e.url
    }
    pub fn read(&self, key: &str) -> Option<Vec<u8>> {
        let lower = key.to_ascii_lowercase();
        if self.invalid.lock().unwrap().contains(&lower) {
            return None;
        }
        let e = self.entries.get(&lower)?;
        let bytes = self.read_entry(key, e);
        if bytes.is_none() {
            self.invalid.lock().unwrap().insert(lower);
        }
        bytes
    }
    fn read_entry(&self, key: &str, e: &Entry) -> Option<Vec<u8>> {
        let a = e.address;
        if a & 0x80000000 == 0 {
            return None;
        }
        let typ = (a >> 28) & 7;
        let (name, offset) = if typ == 0 {
            (format!("f_{:06x}", a & 0xffffff), 0)
        } else if (2..=4).contains(&typ) {
            let size = match typ {
                2 => 256,
                3 => 1024,
                _ => 4096,
            };
            if e.length > size * (1 + ((a >> 24) & 3) as usize) {
                return None;
            }
            (
                format!("data_{}", (a >> 16) & 255),
                8192 + (a & 65535) as u64 * size as u64,
            )
        } else {
            return None;
        };
        if !self.still_current(e) {
            return None;
        }
        let mut f = File::open(self.root.join(name)).ok()?;
        if offset + e.length as u64 > f.metadata().ok()?.len() {
            return None;
        }
        f.seek(SeekFrom::Start(offset)).ok()?;
        let mut bytes = vec![0; e.length];
        f.read_exact(&mut bytes).ok()?;
        if !self.still_current(e) {
            return None;
        }
        if key == VERSION_MANIFEST
            || if key.to_ascii_lowercase().contains(".swf") {
                is_swf(&bytes)
            } else {
                bytes.starts_with(b"PK\x03\x04")
            }
        {
            Some(bytes)
        } else {
            None
        }
    }
}
pub fn is_swf(bytes: &[u8]) -> bool {
    bytes.len() >= 8 && matches!(bytes[0], b'F' | b'C' | b'Z') && &bytes[1..3] == b"WS"
}
pub fn valid_download(bytes: &[u8]) -> bool {
    is_swf(bytes) && bytes.len() <= MAX_ASSET && (8..=MAX_ASSET as u32).contains(&u32at(bytes, 4))
}
pub mod manifest;

pub mod cache;

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn restricted_static_origin() {
        assert!(
            resource_key("https://user@cct.picatown.com/fpktgame20120715/res/furni/a.swf")
                .is_none()
        );
        assert!(
            resource_key("https://cct.picatown.com:9000/fpktgame20120715/res/furni/a.swf")
                .is_none()
        );
        assert!(
            resource_key("https://cct.picatown.com/fpktgame20120715/res/furni/../a.swf").is_none()
        );
        assert!(resource_key("https://web.picatown.com/release/res/%2e%2e/a.zip").is_none());
        assert_eq!(
            resource_key("https://cct.picatown.com:443/fpktgame20120715/res/furni/a.swf?v=1"),
            Some("furni/a.swf?v=1".into())
        );
    }
    #[test]
    fn bounded_swf_validation() {
        assert!(valid_download(b"FWS\x09\x08\0\0\0"));
        assert!(!valid_download(b"FWS\x09\x07\0\0\0"));
        assert!(!valid_download(b"FWS\x09\xff\xff\xff\xff"));
        assert!(!valid_download(b"PK\x03\x04xxxx"));
    }
    #[test]
    fn manifest_limits_entities() {
        assert!(manifest::versions(b"<!DOCTYPE x><x/>").is_none());
        assert!(
            manifest::versions(br#"<root><res code="a" v="&unknown;" type="furni"/></root>"#)
                .is_none()
        );
    }
}
