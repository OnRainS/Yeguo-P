use std::{
    collections::HashMap,
    fs,
    path::{Path, PathBuf},
};
use yeguo_catalog_face::catalog::{Asset, Assets as CatalogAssets};
use yeguo_p_actor_preview::{Assets, FrameSource};
use yeguo_raster::{RgbaImage, decode_image};
use yeguo_resource_manifest_core::Snapshot;
use yeguo_resource_pack::{
    PackStore,
    address::{costume_uri, is_costume_uri, parse_costume_uri},
};
pub struct Host {
    pub store: PackStore,
    pub original: PathBuf,
    pub app: PathBuf,
    pub legacy: Option<PathBuf>,
    pub custom_faces: PathBuf,
    pub verified: Option<Snapshot>,
    bitmap_cache: HashMap<String, RgbaImage>,
}
fn strpath(p: impl AsRef<Path>) -> String {
    p.as_ref().to_string_lossy().into_owned()
}
fn cache_dir(p: &Path) -> PathBuf {
    p.join("cache").join("h5_costumes")
}
fn samples(p: &Path) -> PathBuf {
    p.join("Assets").join("CostumeSamples")
}
impl Host {
    pub fn new(
        store: PackStore,
        original: PathBuf,
        app: PathBuf,
        legacy: Option<PathBuf>,
        custom_faces: PathBuf,
    ) -> Self {
        Self {
            store,
            original,
            app,
            legacy,
            custom_faces,
            verified: None,
            bitmap_cache: HashMap::new(),
        }
    }
    pub fn load_verified(&mut self, path: &Path) {
        self.verified = yeguo_resource_manifest_json::try_load_cache(path);
    }
    pub fn clear_images(&mut self) {
        self.bitmap_cache.clear();
    }
    pub fn image_cache_len(&self) -> usize {
        self.bitmap_cache.len()
    }
    fn legacy_root(&self) -> &Path {
        self.legacy.as_deref().unwrap_or(&self.app)
    }
    fn legacy_costume_roots(&self) -> Vec<PathBuf> {
        vec![
            cache_dir(&self.app),
            cache_dir(&self.original),
            samples(&self.original),
            cache_dir(self.legacy_root()),
            samples(self.legacy_root()),
        ]
    }
    fn asset_location(&self, group: &str, file: &str) -> PathBuf {
        let local = self.store.root.join("Assets").join(group).join(file);
        if local.exists() {
            return local;
        }
        let original = self.original.join("Assets").join(group).join(file);
        if original.exists() {
            return original;
        }
        if let Some(legacy) = &self.legacy {
            let p = legacy.join("Assets").join(group).join(file);
            if p.exists() {
                return p;
            }
        }
        local
    }
    fn decode(&self, path: &str) -> Option<RgbaImage> {
        self.store
            .read_asset(path)
            .ok()
            .flatten()
            .and_then(|b| decode_image(&b).ok())
    }
    pub fn thumbnail<'a>(&'a self, catalog: &'a str) -> Thumbnail<'a> {
        Thumbnail {
            host: self,
            path: catalog,
        }
    }
}
impl Assets for Host {
    fn asset(&self, group: &str, file: &str) -> String {
        strpath(self.asset_location(group, file))
    }
    fn exists(&self, path: &str) -> bool {
        self.store.asset_exists(path)
    }
    fn costume(&self, code: &str, file: &str) -> Option<String> {
        self.store
            .resolve_costume_asset(code, file, &self.legacy_costume_roots())
            .ok()
            .flatten()
    }
    fn packed_catalog(&self, code: &str) -> bool {
        self.store.has_packed_catalog(code)
    }
    fn dynamic_files(&mut self, source: &FrameSource, prefix: &str) -> Vec<String> {
        if let FrameSource::Packed(code) = source {
            return self.store.preview_layers(code).unwrap_or_default();
        }
        let folder = match source {
            FrameSource::Packed(_) => unreachable!(),
            FrameSource::Materialize(c) => match self.store.materialize_directory(c) {
                Ok(p) => p,
                Err(_) => return vec![],
            },
            FrameSource::Loose(p) => PathBuf::from(p),
        };
        fs::read_dir(folder)
            .into_iter()
            .flatten()
            .flatten()
            .filter_map(|e| {
                let name = e.file_name();
                let name = name.to_str()?;
                (e.path().is_file()
                    && name
                        .to_ascii_lowercase()
                        .starts_with(&prefix.to_ascii_lowercase())
                    && name.to_ascii_lowercase().ends_with(".png"))
                .then(|| strpath(e.path()))
            })
            .collect()
    }
    fn original_dynamic_exists(&self, code: &str, file: &str) -> bool {
        self.original
            .join("Assets")
            .join("Dynamic")
            .join(code)
            .join(file)
            .is_file()
    }
    fn custom_face(&self, id: i32, file: &str) -> String {
        strpath(yeguo_catalog_face::face::file_for(
            &self.custom_faces,
            id,
            file,
        ))
    }
    fn image(&mut self, path: &str) -> Option<RgbaImage> {
        let key = if is_costume_uri(path) {
            path.to_owned()
        } else {
            strpath(fs::canonicalize(path).ok()?)
        };
        if let Some(img) = self.bitmap_cache.get(&key) {
            return Some(img.clone());
        }
        let img = self.decode(path)?;
        self.bitmap_cache.insert(key, img.clone());
        Some(img)
    }
}
pub struct Thumbnail<'a> {
    host: &'a Host,
    path: &'a str,
}
impl Thumbnail<'_> {
    fn location(&self, asset: Asset<'_>) -> Option<String> {
        match asset {
            Asset::Catalog => Some(self.path.into()),
            Asset::Sibling(f) => {
                if let Some((code, _)) = parse_costume_uri(self.path) {
                    Some(costume_uri(&code, f))
                } else {
                    Some(strpath(Path::new(self.path).parent()?.join(f)))
                }
            }
            Asset::Actor(f) => Some(strpath(self.host.asset_location("ActorBase", "").join(f))),
            Asset::Dynamic00 => {
                let (code, _) = parse_costume_uri(self.path)?;
                let actor = self.host.asset_location("ActorBase", "");
                Some(strpath(
                    actor.parent()?.join("Dynamic").join(code).join("00.png"),
                ))
            }
        }
    }
}
impl CatalogAssets for Thumbnail<'_> {
    fn exists(&self, asset: Asset<'_>) -> bool {
        self.location(asset)
            .is_some_and(|p| self.host.store.asset_exists(&p))
    }
    fn decode(&self, asset: Asset<'_>) -> Option<RgbaImage> {
        self.host.decode(&self.location(asset)?)
    }
}
impl yeguo_p_catalog::Sources for Host {
    fn index(&self) -> Option<serde_json::Value> {
        let managed = self.store.data().join("h5_costume_index.json");
        let path = if managed.is_file() {
            managed
        } else {
            self.original.join("data").join("h5_costume_index.json")
        };
        serde_json::from_slice(&fs::read(path).ok()?).ok()
    }
    fn roots(&self) -> Vec<String> {
        [
            self.store.costume_cache(),
            cache_dir(&self.original),
            cache_dir(self.legacy_root()),
            cache_dir(&self.app),
            samples(&self.original),
            samples(self.legacy_root()),
        ]
        .into_iter()
        .map(strpath)
        .collect()
    }
    fn directories(&self, root: &str) -> Vec<String> {
        fs::read_dir(root)
            .into_iter()
            .flatten()
            .flatten()
            .filter(|e| e.path().is_dir())
            .filter_map(|e| e.file_name().into_string().ok())
            .collect()
    }
    fn loose_catalog(&self, root: &str, code: &str) -> String {
        strpath(Path::new(root).join(code).join("catalog.png"))
    }
    fn virtual_catalog(&self, code: &str) -> String {
        costume_uri(code, "catalog.png")
    }
    fn exists(&self, p: &str) -> bool {
        self.store.asset_exists(p)
    }
    fn packed_codes(&self) -> Vec<String> {
        self.store.packed_codes().unwrap_or_default()
    }
    fn can_download(&self, code: &str) -> Option<bool> {
        self.verified.as_ref().map(|s| s.can_download(code))
    }
}
