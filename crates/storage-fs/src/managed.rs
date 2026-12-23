use crate::{
    core,
    paths::{is_link, reject_link_ancestors},
};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;

pub fn make_temporary(root: &Path, pid: u32) -> io::Result<PathBuf> {
    let path = root.join(format!("{pid}-{}", Uuid::new_v4().simple()));
    fs::create_dir_all(&path)?;
    Ok(path)
}
pub fn size(path: &Path) -> u64 {
    fn walk(path: &Path) -> u64 {
        let Ok(m) = fs::symlink_metadata(path) else {
            return 0;
        };
        if is_link(&m) {
            return 0;
        }
        if m.is_file() {
            return m.len();
        }
        if !m.is_dir() {
            return 0;
        }
        fs::read_dir(path)
            .ok()
            .into_iter()
            .flatten()
            .filter_map(Result::ok)
            .map(|e| walk(&e.path()))
            .fold(0u64, u64::saturating_add)
    }
    if path.is_dir() { walk(path) } else { 0 }
}
pub fn delete_tree(path: &Path) -> io::Result<bool> {
    let m = match fs::symlink_metadata(path) {
        Ok(m) => m,
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(true),
        Err(e) => return Err(e),
    };
    if is_link(&m) {
        return Ok(false);
    }
    if !m.is_dir() {
        return Ok(true);
    }
    if reject_link_ancestors(path).is_err() {
        return Ok(false);
    }
    let mut pending = vec![path.to_owned()];
    while let Some(root) = pending.pop() {
        for entry in fs::read_dir(root)? {
            let entry = entry?;
            let path = entry.path();
            let m = fs::symlink_metadata(&path)?;
            if is_link(&m) {
                return Ok(false);
            }
            if m.is_dir() {
                pending.push(path)
            }
        }
    }
    fs::remove_dir_all(path)?;
    Ok(true)
}
pub fn clear_temporary(root: &Path, alive: impl Fn(i32) -> bool) -> usize {
    if !root.is_dir() || reject_link_ancestors(root).is_err() {
        return 0;
    }
    let Ok(entries) = fs::read_dir(root) else {
        return 0;
    };
    entries
        .filter_map(Result::ok)
        .filter(|e| {
            let Some(pid) = e
                .file_name()
                .to_str()
                .and_then(core::valid_process_cache_name)
            else {
                return false;
            };
            e.path().is_dir() && !alive(pid) && matches!(delete_tree(&e.path()), Ok(true))
        })
        .count()
}
pub fn clear_logs(logs: &Path, editor: &Path) -> usize {
    let files = [
        logs.join("errors.log"),
        logs.join("errors.log.old"),
        logs.join("startup-timing.log"),
        editor.join("embedded-editor.log"),
        logs.join("embedded-editor.log"),
    ];
    files
        .iter()
        .filter(|path| {
            fs::symlink_metadata(path).is_ok_and(|m| m.is_file() && !is_link(&m))
                && reject_link_ancestors(path).is_ok()
                && fs::remove_file(path).is_ok()
        })
        .count()
}
/// Archive deletion has a separate pack/manifest port. The caller must supply
/// already verified downloadable records and a pack implementation.
pub struct OfficialRecord {
    pub code: String,
    pub md5: String,
}
pub trait OfficialArchivePort {
    fn packed(&self, code: &str) -> bool;
    fn remove_packed_archive(&mut self, code: &str, authoritative_hash: &str) -> io::Result<bool>;
    fn md5(&self, path: &Path) -> io::Result<String>;
}
pub fn clear_official_archives(
    cache: &Path,
    records: &[OfficialRecord],
    port: &mut impl OfficialArchivePort,
    mut progress: impl FnMut(usize, usize),
) -> usize {
    if !cache.is_dir() || reject_link_ancestors(cache).is_err() {
        return 0;
    }
    let mut removed = 0usize;
    for (index, r) in records.iter().enumerate() {
        let result = (|| -> io::Result<bool> {
            // Reject traversal and malformed digest even when a caller is compromised.
            if r.code.is_empty()
                || !r
                    .code
                    .bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'_')
                || r.md5.len() != 32
                || !r.md5.bytes().all(|b| b.is_ascii_hexdigit())
            {
                return Ok(false);
            }
            let folder = cache.join(&r.code);
            if folder.is_dir()
                && (reject_link_ancestors(&folder).is_err()
                    || folder.join("player_override.flag").exists())
            {
                return Ok(false);
            }
            if port.packed(&r.code) {
                return port.remove_packed_archive(&r.code, &r.md5);
            }
            if !folder.is_dir() || reject_link_ancestors(&folder).is_err() {
                return Ok(false);
            }
            let zip = folder.join("asset.zip");
            let preview = folder.join("catalog.png");
            let marker = folder.join("official_archive_pruned.flag");
            let safe_file =
                |p: &Path| fs::symlink_metadata(p).is_ok_and(|m| m.is_file() && !is_link(&m));
            if !safe_file(&zip)
                || !port.md5(&zip)?.eq_ignore_ascii_case(&r.md5)
                || !safe_file(&preview)
                || fs::metadata(&preview)?.len() == 0
                || fs::symlink_metadata(&marker).is_ok_and(|m| is_link(&m))
            {
                return Ok(false);
            }
            crate::atomic::write(&marker, &r.md5, false)?;
            fs::remove_file(zip)?;
            Ok(true)
        })();
        if matches!(result, Ok(true)) {
            removed += 1
        }
        if (index + 1) % 128 == 0 || index + 1 == records.len() {
            progress(index + 1, records.len())
        }
    }
    removed
}

pub fn md5_file(path: &Path) -> io::Result<String> {
    use md5::{Digest, Md5};
    use std::io::Read;
    let mut file = fs::File::open(path)?;
    let mut h = Md5::new();
    let mut buf = [0u8; 65536];
    loop {
        let n = file.read(&mut buf)?;
        if n == 0 {
            break;
        }
        h.update(&buf[..n]);
    }
    Ok(format!("{:X}", h.finalize()))
}
