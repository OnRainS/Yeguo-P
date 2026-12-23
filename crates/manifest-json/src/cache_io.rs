use crate::{load_cache_json, save_cache_json};
use md5::{Digest, Md5};
use std::{
    fs::{self, OpenOptions},
    io::{self, Read, Write},
    path::{Path, PathBuf},
    sync::atomic::{AtomicUsize, Ordering},
};
use yeguo_resource_manifest_core::{CachePort, PRUNED_ARCHIVE_MARKER, Snapshot};
pub trait PackLookup {
    fn is_packed(&self, code: &str) -> io::Result<bool>;
    fn contains(&self, code: &str, name: &str) -> io::Result<bool>;
    fn open(&self, code: &str, name: &str) -> io::Result<Option<Box<dyn Read>>>;
    fn archive_md5(&self, code: &str) -> io::Result<Option<String>> {
        self.open(code, "asset.zip")?.map(digest).transpose()
    }
}
pub struct FileCache<'a, P> {
    pub code: &'a str,
    pub portable_folder: &'a Path,
    pub archive: Option<&'a Path>,
    pub pack: &'a P,
}
fn exists(p: &Path) -> bool {
    p.is_file()
}
fn nonempty(p: &Path) -> io::Result<bool> {
    if !exists(p) {
        return Ok(false);
    }
    Ok(fs::metadata(p)?.len() > 0)
}
fn read_text(mut r: impl Read) -> io::Result<String> {
    let mut b = vec![];
    r.read_to_end(&mut b)?;
    if let Some(bytes) = b.strip_prefix(&[0xff, 0xfe, 0, 0]) {
        return Ok(bytes
            .as_chunks::<4>()
            .0
            .iter()
            .map(|v| {
                char::from_u32(u32::from_le_bytes([v[0], v[1], v[2], v[3]]))
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect());
    }
    if let Some(bytes) = b.strip_prefix(&[0, 0, 0xfe, 0xff]) {
        return Ok(bytes
            .as_chunks::<4>()
            .0
            .iter()
            .map(|v| {
                char::from_u32(u32::from_be_bytes([v[0], v[1], v[2], v[3]]))
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect());
    }
    if let Some(bytes) = b.strip_prefix(&[0xff, 0xfe]) {
        return Ok(String::from_utf16_lossy(
            &bytes
                .as_chunks::<2>()
                .0
                .iter()
                .map(|x| u16::from_le_bytes([x[0], x[1]]))
                .collect::<Vec<_>>(),
        ));
    }
    if let Some(bytes) = b.strip_prefix(&[0xfe, 0xff]) {
        return Ok(String::from_utf16_lossy(
            &bytes
                .as_chunks::<2>()
                .0
                .iter()
                .map(|x| u16::from_be_bytes([x[0], x[1]]))
                .collect::<Vec<_>>(),
        ));
    }
    Ok(String::from_utf8_lossy(b.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&b)).into_owned())
}
fn read_optional(p: &Path) -> io::Result<Option<String>> {
    if !exists(p) {
        return Ok(None);
    }
    read_text(fs::File::open(p)?).map(Some)
}
fn digest(mut read: impl Read) -> io::Result<String> {
    let mut md = Md5::new();
    let mut buffer = [0u8; 65536];
    loop {
        let n = read.read(&mut buffer)?;
        if n == 0 {
            break;
        }
        md.update(&buffer[..n]);
    }
    Ok(format!("{:x}", md.finalize()))
}
impl<P: PackLookup> FileCache<'_, P> {
    fn archive_folder(&self) -> io::Result<&Path> {
        self.archive
            .and_then(Path::parent)
            .ok_or_else(|| io::Error::new(io::ErrorKind::NotFound, "archive folder missing"))
    }
}
impl<P: PackLookup> CachePort for FileCache<'_, P> {
    type Error = io::Error;
    fn player_override(&self) -> io::Result<bool> {
        Ok(exists(&self.portable_folder.join("player_override.flag")))
    }
    fn is_packed(&self) -> io::Result<bool> {
        self.pack.is_packed(self.code)
    }
    fn packed_contains(&self, name: &str) -> io::Result<bool> {
        self.pack.contains(self.code, name)
    }
    fn packed_text(&self, name: &str) -> io::Result<Option<String>> {
        self.pack.open(self.code, name)?.map(read_text).transpose()
    }
    fn packed_archive_md5(&self) -> io::Result<Option<String>> {
        self.pack.archive_md5(self.code)
    }
    fn loose_archive_nonempty(&self) -> io::Result<bool> {
        self.archive.map(nonempty).unwrap_or(Ok(false))
    }
    fn portable_preview_nonempty(&self) -> io::Result<bool> {
        nonempty(&self.portable_folder.join("catalog.png"))
    }
    fn portable_pruned_marker(&self) -> io::Result<Option<String>> {
        let p = self.portable_folder.join(PRUNED_ARCHIVE_MARKER);
        if !nonempty(&p)? {
            return Ok(None);
        }
        read_optional(&p)
    }
    fn loose_archive_preview_nonempty(&self) -> io::Result<bool> {
        nonempty(&self.archive_folder()?.join("catalog.png"))
    }
    fn loose_stamp(&self) -> io::Result<Option<String>> {
        read_optional(&self.archive_folder()?.join("source_hash.txt"))
    }
    fn loose_archive_md5(&self) -> io::Result<String> {
        digest(fs::File::open(self.archive.ok_or_else(|| {
            io::Error::new(io::ErrorKind::NotFound, "archive missing")
        })?)?)
    }
    fn write_loose_stamp(&mut self, hash: &str) -> io::Result<()> {
        fs::write(self.archive_folder()?.join("source_hash.txt"), hash)
    }
}
pub fn try_load_cache(path: &Path) -> Option<Snapshot> {
    load_cache_json(&fs::read_to_string(path).ok()?)
}
static NONCE: AtomicUsize = AtomicUsize::new(0);
pub fn save_cache(path: &Path, s: &Snapshot) -> io::Result<()> {
    let data = save_cache_json(s)
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "invalid timestamp"))?;
    let folder = path.parent().unwrap_or_else(|| Path::new("."));
    if !folder.as_os_str().is_empty() {
        fs::create_dir_all(folder)?
    }
    let mut temp: PathBuf = path.into();
    let name = path
        .file_name()
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidInput, "no cache filename"))?;
    temp.set_file_name(format!(
        "{}.{}-{}.tmp",
        name.to_string_lossy(),
        std::process::id(),
        NONCE.fetch_add(1, Ordering::Relaxed)
    ));
    let result = (|| {
        let mut file = OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temp)?;
        file.write_all(data.as_bytes())?;
        file.sync_all()?;
        drop(file);
        fs::rename(&temp, path)
    })();
    if result.is_err() {
        let _ = fs::remove_file(&temp);
    }
    result
}

// Compose the actual resource pack adapter with the snapshot port. Hash the
// archive entry in a streaming writer rather than allocating another ZIP in memory.
impl PackLookup for yeguo_resource_pack::PackStore {
    fn is_packed(&self, code: &str) -> io::Result<bool> {
        Ok(self.is_packed(code))
    }
    fn contains(&self, code: &str, name: &str) -> io::Result<bool> {
        Ok(self.contains_entry(code, name))
    }
    fn open(&self, code: &str, name: &str) -> io::Result<Option<Box<dyn Read>>> {
        Ok(self
            .read_entry(code, name)?
            .map(|v| Box::new(io::Cursor::new(v)) as Box<dyn Read>))
    }
    fn archive_md5(&self, code: &str) -> io::Result<Option<String>> {
        struct HashWriter(Md5);
        impl Write for HashWriter {
            fn write(&mut self, b: &[u8]) -> io::Result<usize> {
                self.0.update(b);
                Ok(b.len())
            }
            fn flush(&mut self) -> io::Result<()> {
                Ok(())
            }
        }
        let mut h = HashWriter(Md5::new());
        Ok(self
            .copy_entry(code, "asset.zip", &mut h)?
            .map(|_| format!("{:x}", h.0.finalize())))
    }
}
