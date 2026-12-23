pub mod address;
use address::{costume_uri, is_costume_uri, parse_costume_uri, safe_entry, valid_code};
use md5::{Digest, Md5};
use std::{
    collections::{HashMap, HashSet},
    fs::{self, File},
    hash::{DefaultHasher, Hash, Hasher},
    io::{self, Read, Seek, Write},
    path::{Path, PathBuf},
    sync::{Mutex, MutexGuard, OnceLock},
    time::UNIX_EPOCH,
};
use uuid::Uuid;
use zip::{CompressionMethod, ZipArchive, ZipWriter, write::SimpleFileOptions};

fn invalid(msg: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, msg)
}
fn missing(msg: &str) -> io::Error {
    io::Error::new(io::ErrorKind::NotFound, msg)
}
fn temp(path: &Path) -> PathBuf {
    let mut x = path.as_os_str().to_owned();
    x.push(format!(".{}.tmp", Uuid::new_v4().simple()));
    x.into()
}
struct Temp(PathBuf);
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_file(&self.0);
        let _ = fs::remove_dir_all(&self.0);
    }
}
fn reparse(m: &fs::Metadata) -> bool {
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        m.file_attributes() & 0x400 != 0
    }
    #[cfg(not(windows))]
    {
        m.file_type().is_symlink()
    }
}
fn checked_join(root: &Path, name: &str) -> io::Result<PathBuf> {
    if !safe_entry(name) {
        return Err(invalid("unsafe relative path"));
    }
    if let Ok(m) = fs::symlink_metadata(root)
        && reparse(&m)
    {
        return Err(invalid("reparse point in root"));
    }
    let mut p = root.to_path_buf();
    for part in name.split('/') {
        p.push(part);
        match fs::symlink_metadata(&p) {
            Ok(m) if reparse(&m) => return Err(invalid("reparse point in path")),
            Ok(_) => {}
            Err(e) if e.kind() == io::ErrorKind::NotFound => {}
            Err(e) => return Err(e),
        }
    }
    Ok(p)
}
fn gate(code: &str) -> MutexGuard<'static, ()> {
    static G: OnceLock<Vec<Mutex<()>>> = OnceLock::new();
    let mut h = DefaultHasher::new();
    code.to_ascii_lowercase().hash(&mut h);
    G.get_or_init(|| (0..1024).map(|_| Mutex::new(())).collect())[(h.finish() % 1024) as usize]
        .lock()
        .unwrap_or_else(|e| e.into_inner())
}
fn open_zip(p: &Path) -> io::Result<ZipArchive<File>> {
    Ok(ZipArchive::new(File::open(p)?)?)
}
fn opt(stored: bool) -> SimpleFileOptions {
    SimpleFileOptions::default()
        .compression_method(if stored {
            CompressionMethod::Stored
        } else {
            CompressionMethod::Deflated
        })
        .compression_level(if stored { None } else { Some(1) })
}
fn timestamp(p: &Path) -> String {
    match p
        .metadata()
        .and_then(|m| m.modified())
        .and_then(|t| t.duration_since(UNIX_EPOCH).map_err(io::Error::other))
    {
        Ok(t) => format!("{:016x}", 621355968000000000u128 + t.as_nanos() / 100),
        Err(_) => "loose".into(),
    }
}
#[derive(Debug, Clone)]
pub struct PackStore {
    pub root: PathBuf,
    pub materialized_root: PathBuf,
}
impl PackStore {
    pub fn new(root: impl Into<PathBuf>, temporary_dir: impl AsRef<Path>) -> Self {
        Self {
            root: root.into(),
            materialized_root: temporary_dir.as_ref().join("CostumeFiles"),
        }
    }
    pub fn pack_root(&self) -> PathBuf {
        self.root.join("CostumePacks")
    }
    pub fn costume_cache(&self) -> PathBuf {
        self.root.join("h5_costumes")
    }
    pub fn data(&self) -> PathBuf {
        self.root.join("data")
    }
    fn check(&self, code: &str) -> io::Result<()> {
        if !valid_code(code) {
            return Err(invalid("invalid costume code"));
        }
        checked_join(&self.costume_cache(), code)?;
        checked_join(
            &self.pack_root(),
            &format!("{}.ygc", code.to_ascii_lowercase()),
        )?;
        Ok(())
    }
    pub fn pack_path(&self, code: &str) -> io::Result<PathBuf> {
        self.check(code)?;
        Ok(self
            .pack_root()
            .join(format!("{}.ygc", code.to_ascii_lowercase())))
    }
    fn loose(&self, code: &str) -> io::Result<PathBuf> {
        self.check(code)?;
        checked_join(&self.costume_cache(), code)
    }
    fn loose_path(&self, code: &str, name: &str) -> io::Result<PathBuf> {
        checked_join(&self.loose(code)?, name)
    }
    pub fn override_exists(&self, code: &str) -> bool {
        self.loose_path(code, "player_override.flag")
            .is_ok_and(|p| p.is_file())
    }
    pub fn is_packed(&self, code: &str) -> bool {
        self.pack_path(code).is_ok_and(|p| p.is_file())
    }
    pub fn has_packed_catalog(&self, code: &str) -> bool {
        self.is_packed(code) && !self.override_exists(code)
    }
    pub fn packed_codes(&self) -> io::Result<Vec<String>> {
        let mut v = Vec::new();
        let root = self.pack_root();
        if !root.exists() {
            return Ok(v);
        }
        for e in fs::read_dir(root)? {
            let e = e?;
            let p = e.path();
            if e.file_type()?.is_file()
                && p.extension().is_some_and(|s| s.eq_ignore_ascii_case("ygc"))
                && let Some(s) = p
                    .file_stem()
                    .and_then(|s| s.to_str())
                    .filter(|s| valid_code(s))
            {
                v.push(s.to_owned())
            }
        }
        v.sort_by_key(|x| x.to_ascii_lowercase());
        Ok(v)
    }
    pub fn preview_layers(&self, code: &str) -> io::Result<Vec<String>> {
        if !valid_code(code) {
            return Ok(vec![]);
        }
        let mut zip = open_zip(&self.pack_path(code)?)?;
        let mut out = vec![];
        for i in 0..zip.len() {
            let e = zip.by_index(i)?;
            let s = e.name();
            if !s.contains('/') && safe_entry(s) && s.to_ascii_lowercase().ends_with(".png") {
                out.push(costume_uri(code, s));
            }
        }
        Ok(out)
    }
    pub fn contains_entry(&self, code: &str, name: &str) -> bool {
        let Ok(loose) = self.loose_path(code, name) else {
            return false;
        };
        if loose.is_file() {
            return true;
        }
        if self.override_exists(code) {
            return false;
        }
        let Ok(p) = self.pack_path(code) else {
            return false;
        };
        open_zip(&p).is_ok_and(|mut z| z.by_name(name).is_ok())
    }
    pub fn copy_entry(
        &self,
        code: &str,
        name: &str,
        out: &mut impl Write,
    ) -> io::Result<Option<u64>> {
        let loose = self.loose_path(code, name)?;
        if loose.is_file() {
            match File::open(loose) {
                Ok(mut f) => return Ok(Some(io::copy(&mut f, out)?)),
                Err(e) if e.kind() == io::ErrorKind::NotFound => {}
                Err(e) => return Err(e),
            }
        }
        if self.override_exists(code) {
            return Ok(None);
        }
        let p = self.pack_path(code)?;
        if !p.is_file() {
            return Ok(None);
        }
        let mut z = open_zip(&p)?;
        match z.by_name(name) {
            Ok(mut e) => Ok(Some(io::copy(&mut e, out)?)),
            Err(zip::result::ZipError::FileNotFound) => Ok(None),
            Err(e) => Err(e.into()),
        }
    }
    pub fn read_entry(&self, code: &str, name: &str) -> io::Result<Option<Vec<u8>>> {
        let mut out = Vec::new();
        Ok(self.copy_entry(code, name, &mut out)?.map(|_| out))
    }
    fn cache_root(&self, code: &str) -> io::Result<PathBuf> {
        let p = self.pack_path(code)?;
        let tag = timestamp(&p);
        checked_join(
            &self.materialized_root,
            &format!("{}/{tag}", code.to_ascii_lowercase()),
        )
    }
    fn clear_cache(&self, code: &str) {
        if let Ok(p) = checked_join(&self.materialized_root, &code.to_ascii_lowercase()) {
            let _ = fs::remove_dir_all(p);
        }
    }
    pub fn materialize_file(&self, code: &str, name: &str) -> io::Result<Option<PathBuf>> {
        let loose = self.loose_path(code, name)?;
        if loose.is_file() {
            return Ok(Some(loose));
        }
        if self.override_exists(code) {
            return Ok(None);
        }
        let _lock = gate(code);
        let destination = checked_join(&self.cache_root(code)?, name)?;
        if destination.is_file() {
            return Ok(Some(destination));
        }
        fs::create_dir_all(destination.parent().ok_or_else(|| invalid("no parent"))?)?;
        let stage = Temp(temp(&destination));
        let mut out = File::create_new(&stage.0)?;
        if self.copy_entry(code, name, &mut out)?.unwrap_or(0) == 0 {
            return Ok(None);
        }
        out.flush()?;
        drop(out);
        fs::rename(&stage.0, &destination)?;
        Ok(Some(destination))
    }
    pub fn materialize_directory(&self, code: &str) -> io::Result<PathBuf> {
        let _lock = gate(code);
        let loose = self.loose(code)?;
        let pack = self.pack_path(code)?;
        if loose.is_dir() && (self.override_exists(code) || !pack.is_file()) {
            return Ok(loose);
        }
        if !pack.is_file() {
            return Err(missing("costume pack missing"));
        }
        let dest = self.cache_root(code)?;
        if dest.join(".pack-materialized").is_file() {
            return Ok(dest);
        }
        let stage = Temp(temp(&dest));
        fs::create_dir_all(&stage.0)?;
        let mut z = open_zip(&pack)?;
        for i in 0..z.len() {
            let mut e = z.by_index(i)?;
            if e.is_dir() {
                continue;
            }
            let path = checked_join(&stage.0, e.name())?;
            fs::create_dir_all(path.parent().ok_or_else(|| invalid("no parent"))?)?;
            let mut f = File::create_new(path)?;
            io::copy(&mut e, &mut f)?;
        }
        fs::write(stage.0.join(".pack-materialized"), "1")?;
        if dest.exists() {
            fs::remove_dir_all(&dest)?
        }
        fs::rename(&stage.0, &dest)?;
        Ok(dest)
    }
    pub fn asset_exists(&self, path: &str) -> bool {
        if let Some((code, name)) = parse_costume_uri(path) {
            return (name.eq_ignore_ascii_case("catalog.png") && self.has_packed_catalog(&code))
                || self.contains_entry(&code, &name);
        }
        !is_costume_uri(path) && Path::new(path).is_file()
    }
    pub fn read_asset(&self, path: &str) -> io::Result<Option<Vec<u8>>> {
        if let Some((code, name)) = parse_costume_uri(path) {
            return self.read_entry(&code, &name);
        }
        if is_costume_uri(path) {
            return Err(invalid("invalid costume uri"));
        }
        match fs::read(path) {
            Ok(x) => Ok(Some(x)),
            Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(None),
            Err(e) => Err(e),
        }
    }
    pub fn materialize_asset(&self, path: &str) -> io::Result<Option<PathBuf>> {
        if let Some((code, name)) = parse_costume_uri(path) {
            return self.materialize_file(&code, &name);
        }
        if is_costume_uri(path) {
            return Err(invalid("invalid costume uri"));
        }
        Ok(Path::new(path).is_file().then(|| PathBuf::from(path)))
    }
    // Ordered legacy roots are explicit inputs; no implicit installed version.
    pub fn resolve_costume_asset(
        &self,
        code: &str,
        name: &str,
        legacy: &[PathBuf],
    ) -> io::Result<Option<String>> {
        let current = self.loose_path(code, name)?;
        if self.override_exists(code) {
            return Ok(current
                .is_file()
                .then(|| current.to_string_lossy().into_owned()));
        }
        if self.loose(code)?.is_dir() || self.is_packed(code) {
            return Ok(Some(costume_uri(code, name)));
        }
        for p in legacy {
            let x = checked_join(p, &format!("{code}/{name}"))?;
            if x.is_file() {
                return Ok(Some(x.to_string_lossy().into_owned()));
            }
        }
        Ok(None)
    }
    pub fn find_costume_file(
        &self,
        code: &str,
        name: &str,
        legacy: &[PathBuf],
    ) -> io::Result<Option<PathBuf>> {
        let current = self.loose_path(code, name)?;
        if current.is_file() {
            return Ok(Some(current));
        }
        if self.override_exists(code) {
            return Ok(None);
        }
        for p in legacy {
            let x = checked_join(p, &format!("{code}/{name}"))?;
            if x.is_file() {
                return Ok(Some(x));
            }
        }
        self.materialize_file(code, name)
    }
}
mod write;
pub use write::{PRUNED_MARKER, PackIoTimings};

#[cfg(test)]
mod tests;
