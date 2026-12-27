use super::*;
use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::{Path, PathBuf},
    sync::atomic::{AtomicUsize, Ordering},
};
use yeguo_resource_update_io::atomic_json;
static NONCE: AtomicUsize = AtomicUsize::new(0);
fn read(path: &Path) -> Option<String> {
    fs::read_to_string(path)
        .ok()
        .map(|s| s.strip_prefix('\u{feff}').unwrap_or(&s).to_owned())
}
fn json_file(path: &Path) -> Option<Value> {
    serde_json::from_str(read(path)?.trim_start_matches('\u{feff}')).ok()
}
fn names_obj(v: Option<&Value>) -> Option<Names> {
    let mut n = Names::new();
    for (k, v) in v?.as_object()? {
        n.insert(k.clone(), string(Some(v))?);
    }
    Some(n)
}
fn local_error(_: io::Error) -> TaskError {
    RetryError::LocalIo.into()
}
pub struct NameFiles<F, C> {
    pub path: PathBuf,
    pub fetch: F,
    pub cancelled: C,
    raw: Value,
}
impl<F, C> NameFiles<F, C> {
    pub fn new(path: PathBuf, fetch: F, cancelled: C) -> Self {
        Self {
            path,
            fetch,
            cancelled,
            raw: json!({}),
        }
    }
}
impl<F, C> NamePort for NameFiles<F, C>
where
    F: FnMut(NameSource, &str) -> Outcome<String>,
    C: Fn() -> bool,
{
    fn cancelled(&self) -> bool {
        (self.cancelled)()
    }
    fn load_cache(&mut self) -> NameCache {
        self.raw = json_file(&self.path)
            .filter(Value::is_object)
            .unwrap_or_else(|| json!({}));
        NameCache {
            prop: SourceCache {
                hash: self.raw["propHash"].as_str().map(str::to_owned),
                names: names_obj(self.raw.get("propNames")),
            },
            item: SourceCache {
                hash: self.raw["itemHash"].as_str().map(str::to_owned),
                names: names_obj(self.raw.get("itemNames")),
            },
        }
    }
    fn fetch_names(&mut self, source: NameSource, hash: &str) -> Outcome<Names> {
        let text = (self.fetch)(source, hash)?;
        parse_official_names(&parse_array(&text).ok_or(RetryError::InvalidData)?)
            .ok_or(RetryError::InvalidData.into())
    }
    fn save_cache(&mut self, cache: &NameCache) -> Outcome<()> {
        self.raw["schema"] = json!(1);
        for (h, n, s) in [
            ("propHash", "propNames", &cache.prop),
            ("itemHash", "itemNames", &cache.item),
        ] {
            if let Some(hash) = &s.hash {
                self.raw[h] = json!(hash)
            }
            if let Some(names) = &s.names {
                self.raw[n] = json!(names)
            }
        }
        atomic_json(&self.path, &self.raw).map_err(local_error)
    }
}
fn temp(path: &Path) -> io::Result<PathBuf> {
    let mut temp = path.to_path_buf();
    let name = path
        .file_name()
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidInput, "file name"))?;
    temp.set_file_name(format!(
        "{}.{}-{}.updating",
        name.to_string_lossy(),
        std::process::id(),
        NONCE.fetch_add(1, Ordering::Relaxed)
    ));
    Ok(temp)
}
fn write_new(path: &Path, text: &str) -> io::Result<()> {
    let mut f = OpenOptions::new().create_new(true).write(true).open(path)?;
    f.write_all(text.as_bytes())?;
    f.sync_all()
}
pub struct ConfigFiles<F, C> {
    pub config: PathBuf,
    pub hash: PathBuf,
    pub fetch: F,
    pub cancelled: C,
}
impl<F, C> ConfigPort for ConfigFiles<F, C>
where
    F: FnMut(&str) -> Outcome<String>,
    C: Fn() -> bool,
{
    fn cancelled(&self) -> bool {
        (self.cancelled)()
    }
    fn load_valid(&mut self, hash: &str) -> Option<String> {
        if !read(&self.hash)?.trim().eq_ignore_ascii_case(hash) {
            return None;
        }
        let text = read(&self.config)?;
        parse_array(&text)?;
        Some(text)
    }
    fn fetch_valid(&mut self, hash: &str) -> Outcome<String> {
        let text = (self.fetch)(hash)?;
        parse_array(&text).ok_or(RetryError::InvalidData)?;
        Ok(text)
    }
    fn save_pair(&mut self, hash: &str, text: &str) -> Outcome<()> {
        let a = temp(&self.config).map_err(local_error)?;
        let b = temp(&self.hash).map_err(local_error)?;
        let result = (|| {
            write_new(&a, text)?;
            write_new(&b, hash)?;
            fs::rename(&a, &self.config)?;
            fs::rename(&b, &self.hash)
        })();
        if result.is_err() {
            let _ = fs::remove_file(&a);
            let _ = fs::remove_file(&b);
        }
        result.map_err(local_error)
    }
}
pub struct IndexFiles {
    pub index: PathBuf,
    pub render: PathBuf,
    pub remote_names: PathBuf,
    pub bundled_names: PathBuf,
    pub user_names: PathBuf,
}
impl IndexFiles {
    pub fn refresh(
        &self,
        catalog: Catalog,
        manifest: &str,
        remote: &Names,
    ) -> Outcome<MergedIndex> {
        let prior = json_file(&self.index).and_then(|v| v["items"].as_array().cloned());
        let bundled = names_obj(json_file(&self.bundled_names).as_ref()).unwrap_or_default();
        let user = names_obj(json_file(&self.user_names).as_ref()).unwrap_or_default();
        let v = merge_index(catalog, manifest, prior.as_deref(), &bundled, &user, remote)
            .ok_or(RetryError::InvalidData)?;
        atomic_json(&self.index, &v.index).map_err(local_error)?;
        atomic_json(&self.render, &v.render).map_err(local_error)?;
        if let Some(names) = &v.remote_names {
            atomic_json(&self.remote_names, &json!(names)).map_err(local_error)?
        }
        Ok(v)
    }
}
