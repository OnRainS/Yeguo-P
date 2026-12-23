use super::{NativeIndex, ident, safe_relative, valid_download};
use std::{
    fs, io,
    path::{Path, PathBuf},
    sync::{
        Arc,
        atomic::{AtomicU64, Ordering},
    },
    time::{Duration, SystemTime, UNIX_EPOCH},
};
fn safe(root: &Path, key: &str) -> Option<PathBuf> {
    Some(
        safe_relative(key)?
            .split('/')
            .fold(root.to_owned(), |p, segment| p.join(segment)),
    )
}
fn extracted(root: &Path, exact: &str, versioned: bool) -> Option<PathBuf> {
    safe(
        &root.join("Native"),
        &if versioned {
            exact.replace("?v=", ".v_")
        } else {
            exact.into()
        },
    )
}
const FILETIME_EPOCH_TICKS: i128 = 504911232000000000;
const UNIX_EPOCH_TICKS: i128 = 621355968000000000;
fn ticks(time: Option<SystemTime>) -> i128 {
    time.map_or(FILETIME_EPOCH_TICKS, |t| {
        match t.duration_since(UNIX_EPOCH) {
            Ok(d) => UNIX_EPOCH_TICKS + d.as_nanos() as i128 / 100,
            Err(e) => UNIX_EPOCH_TICKS - e.duration().as_nanos() as i128 / 100,
        }
    })
}
#[derive(Clone)]
pub struct Source {
    native: Option<Arc<NativeIndex>>,
    key: String,
    native_identity: Option<String>,
    pub local_path: PathBuf,
}
impl Source {
    pub fn is_native(&self) -> bool {
        self.native_identity.is_some()
    }
    pub fn is_available(&self) -> bool {
        (self.is_native()
            && self
                .native
                .as_ref()
                .and_then(|n| n.identity(&self.key))
                .is_some())
            || fs::metadata(&self.local_path).is_ok_and(|m| m.is_file() && m.len() >= 8)
    }
    pub fn identity(&self) -> String {
        if let Some(i) = &self.native_identity {
            format!("cef|{i}")
        } else {
            format!(
                "file|{}|{}",
                self.local_path.display(),
                ticks(
                    fs::metadata(&self.local_path)
                        .and_then(|m| m.modified())
                        .ok()
                )
            )
        }
    }
    pub fn bytes(&self) -> io::Result<Option<Vec<u8>>> {
        if self.is_native()
            && let Some(b) = self.native.as_ref().and_then(|n| n.read(&self.key))
        {
            return Ok(Some(b));
        }
        if self.local_path.is_file() {
            fs::read(&self.local_path).map(Some)
        } else {
            Ok(None)
        }
    }
    pub fn open_read(&self) -> io::Result<Option<Box<dyn io::Read>>> {
        if self.is_native()
            && let Some(b) = self.native.as_ref().and_then(|n| n.read(&self.key))
        {
            return Ok(Some(Box::new(io::Cursor::new(b))));
        }
        if self.local_path.is_file() {
            fs::File::open(&self.local_path).map(|f| Some(Box::new(f) as Box<dyn io::Read>))
        } else {
            Ok(None)
        }
    }
}
pub fn open_source(
    root: &Path,
    index: Arc<NativeIndex>,
    resource: &str,
    key: Option<&str>,
) -> Option<Source> {
    let local = safe(root, resource)?;
    let Some(key) = key.filter(|k| !k.is_empty()) else {
        return Some(Source {
            native: None,
            key: String::new(),
            native_identity: None,
            local_path: local,
        });
    };
    safe(root, key)?;
    let exact = index.resolve_key(key);
    let versioned = exact != key;
    let path = extracted(root, &exact, versioned)?;
    let fallback = if path.is_file() || versioned {
        path
    } else {
        local
    };
    Some(Source {
        native_identity: index.identity(&exact),
        native: Some(index),
        key: exact,
        local_path: fallback,
    })
}
pub fn open_flash_source(root: &Path, index: Arc<NativeIndex>, zip_key: &str) -> Option<Source> {
    let n = zip_key.len();
    if n < 4
        || !zip_key
            .get(n - 4..)
            .is_some_and(|s| s.eq_ignore_ascii_case(".zip"))
    {
        return None;
    }
    let swf = format!("{}.swf", &zip_key[..n - 4]);
    open_source(root, index, &format!("Flash/{swf}"), Some(&swf))
}
static STAGE: AtomicU64 = AtomicU64::new(0);
fn publish(target: &Path, bytes: &[u8]) -> io::Result<()> {
    use std::io::Write;
    let dir = target
        .parent()
        .ok_or_else(|| io::Error::other("missing parent"))?;
    fs::create_dir_all(dir)?;
    let id = STAGE.fetch_add(1, Ordering::Relaxed);
    let temp = target.with_file_name(format!(
        "{}.{}.{}.tmp",
        target.file_name().unwrap_or_default().to_string_lossy(),
        std::process::id(),
        id
    ));
    let mut owned = false;
    let result = (|| {
        let mut f = fs::OpenOptions::new()
            .create_new(true)
            .write(true)
            .open(&temp)?;
        owned = true;
        f.write_all(bytes)?;
        drop(f);
        fs::rename(&temp, target)
    })();
    if owned && result.is_err() {
        let _ = fs::remove_file(temp);
    }
    result
}
pub fn resolve(
    root: &Path,
    index: &NativeIndex,
    resource: &str,
    key: Option<&str>,
) -> Option<PathBuf> {
    let local = safe(root, resource)?;
    let Some(key) = key.filter(|k| !k.is_empty()) else {
        return Some(local);
    };
    safe(root, key)?;
    let exact = index.resolve_key(key);
    let versioned = exact != key;
    let target = extracted(root, &exact, versioned)?;
    if target.is_file() && fs::metadata(&target).and_then(|m| m.modified()).ok() >= index.stamp() {
        return Some(target);
    }
    if let Some(b) = index.read(&exact)
        && publish(&target, &b).is_ok()
    {
        return Some(target);
    }
    if target.is_file() {
        Some(target)
    } else if versioned {
        None
    } else {
        Some(local)
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct FurnitureRequest {
    key: String,
    exact: String,
    target: PathBuf,
    url: String,
}
impl FurnitureRequest {
    pub fn url(&self) -> &str {
        &self.url
    }
    pub fn target(&self) -> &Path {
        &self.target
    }
}
pub fn furniture_request(root: &Path, index: &NativeIndex, code: &str) -> Option<FurnitureRequest> {
    if !ident(code) {
        return None;
    }
    let key = format!("furni/{code}.swf");
    let exact = index.resolve_key(&key);
    if exact == key {
        return None;
    }
    let target = extracted(root, &exact, true)?;
    if target.is_file() || index.identity(&exact).is_some() {
        return None;
    }
    Some(FurnitureRequest {
        url: format!("https://cct.picatown.com/fpktgame20120715/res/{exact}"),
        key,
        exact,
        target,
    })
}
pub fn publish_furniture(
    index: &NativeIndex,
    request: &FurnitureRequest,
    status: u16,
    declared_length: Option<u64>,
    bytes: &[u8],
) -> io::Result<bool> {
    if request.target.is_file() {
        return Ok(true);
    }
    if status != 200
        || declared_length.is_some_and(|n| n > super::MAX_ASSET as u64)
        || !valid_download(bytes)
        || index.resolve_key(&request.key) != request.exact
    {
        return Ok(false);
    }
    publish(&request.target, bytes)?;
    Ok(true)
}
#[derive(Clone, Debug, PartialEq, Eq)]
struct Fingerprint {
    index: (u64, SystemTime),
    blocks: (u64, SystemTime),
}
fn fingerprint(root: &Path) -> Option<Fingerprint> {
    let i = fs::metadata(root.join("index")).ok()?;
    let b = fs::metadata(root.join("data_1")).ok()?;
    Some(Fingerprint {
        index: (i.len(), i.modified().ok()?),
        blocks: (b.len(), b.modified().ok()?),
    })
}
#[derive(Default)]
pub struct SnapshotCache {
    current: Option<Arc<NativeIndex>>,
    root: PathBuf,
    fingerprint: Option<Fingerprint>,
    refresh_at: Duration,
}
impl SnapshotCache {
    pub fn get(&mut self, root: &Path, now: Duration) -> Arc<NativeIndex> {
        let new_root = self.current.is_none()
            || !self
                .root
                .to_string_lossy()
                .eq_ignore_ascii_case(&root.to_string_lossy());
        if new_root || now >= self.refresh_at {
            let f = fingerprint(root);
            if new_root
                || f != self.fingerprint
                || self
                    .current
                    .as_ref()
                    .is_some_and(|n| n.has_invalid_entries())
            {
                self.current = Some(Arc::new(NativeIndex::open(root.to_owned())));
                self.root = root.to_owned();
                self.fingerprint = f;
            }
            self.refresh_at = now.saturating_add(Duration::from_secs(30));
        }
        self.current.as_ref().unwrap().clone()
    }
}
