use image::RgbaImage;
use std::{
    collections::HashMap,
    fs, io,
    path::{Path, PathBuf},
    sync::Arc,
};
use yeguo_light_preview::{NativeIndex, cache};
use yeguo_light_preview_render::{
    ArchiveFacts, ArchivePlan, Plan, archive_plan, compose,
    local::{LocalPreview, NativePreview, load_catalog, load_flags},
    plan,
};
use yeguo_light_swf as swf;
#[derive(Clone)]
pub struct NativeFlash {
    pub asset_root: PathBuf,
    pub index: Arc<NativeIndex>,
}
fn relative(code: &str, ext: &str) -> String {
    let folder = if code.starts_with("m_") {
        "boy"
    } else if code.starts_with("f_") {
        "girl"
    } else {
        "all"
    };
    format!("actorCostume/{folder}/{code}.{ext}")
}
impl NativeFlash {
    fn source(&self, code: &str) -> Option<cache::Source> {
        let key = relative(code, "swf");
        cache::open_source(
            &self.asset_root,
            self.index.clone(),
            &format!("Flash/{key}"),
            Some(&key),
        )
    }
}
impl NativePreview for NativeFlash {
    fn flash_available(&self, code: &str) -> bool {
        self.source(code).is_some_and(|s| s.is_available())
    }
    fn frame(&mut self, code: &str, class: &str) -> Option<RgbaImage> {
        let source = self.source(code)?;
        let bytes = source.bytes().ok().flatten()?;
        let swf = swf::decompress(&bytes).ok()?;
        let mut frame = swf::bitmap_symbols(&swf)
            .symbol(class, false)
            .ok()
            .flatten()?;
        for p in frame.bgra.as_chunks_mut::<4>().0 {
            p.swap(0, 2)
        }
        RgbaImage::from_raw(frame.width as u32, frame.height as u32, frame.bgra)
    }
}
pub struct PreviewPaths {
    pub base: PathBuf,
    pub resource_root: PathBuf,
    pub preview_cache: PathBuf,
    pub game_assets: PathBuf,
}
struct Facts<'a> {
    paths: &'a PreviewPaths,
    code: &'a str,
    index: Arc<NativeIndex>,
    hashes: &'a HashMap<String, String>,
}
impl Facts<'_> {
    fn loose(&self) -> PathBuf {
        self.paths.resource_root.join("h5_costumes").join(self.code)
    }
}
impl ArchiveFacts for Facts<'_> {
    fn override_file(&self) -> bool {
        self.loose().join("player_override.flag").is_file()
    }
    fn packed(&self) -> bool {
        self.paths
            .resource_root
            .join("CostumePacks")
            .join(format!("{}.ygc", self.code))
            .is_file()
    }
    fn loose_png(&self) -> bool {
        fs::read_dir(self.loose()).ok().is_some_and(|mut es| {
            es.any(|e| {
                e.ok().is_some_and(|x| {
                    x.path()
                        .extension()
                        .and_then(|x| x.to_str())
                        .is_some_and(|x| x.eq_ignore_ascii_case("png"))
                })
            })
        })
    }
    fn cached_zip(&self) -> bool {
        let dir = self.paths.preview_cache.join("zips");
        if dir.join(format!("{}.zip", self.code)).is_file() {
            return true;
        }
        fs::read_dir(dir).ok().is_some_and(|mut es| {
            es.any(|e| {
                e.ok().is_some_and(|x| {
                    let n = x.file_name().to_string_lossy().to_ascii_lowercase();
                    n.starts_with(&format!("{}_", self.code.to_ascii_lowercase()))
                        && n.ends_with(".zip")
                        && x.path().is_file()
                })
            })
        })
    }
    fn native_available(&self, key: &str) -> bool {
        cache::open_source(
            &self.paths.game_assets,
            self.index.clone(),
            &format!("Display/{key}"),
            Some(key),
        )
        .is_some_and(|s| s.is_available())
    }
    fn manifest_hash(&self, key: &str) -> Option<String> {
        self.hashes.get(&key.to_ascii_lowercase()).cloned()
    }
}
fn manifest(path: &Path) -> HashMap<String, String> {
    fs::read_to_string(path)
        .unwrap_or_default()
        .lines()
        .filter_map(|l| l.split_once(','))
        .filter(|(key, _)| !key.is_empty())
        .map(|(key, h)| (key.trim().to_ascii_lowercase(), h.trim().to_owned()))
        .collect()
}
pub struct PreviewResult {
    pub plan: Plan,
    pub png: Option<RgbaImage>,
    pub pending_downloads: Vec<ArchivePlan>,
}
pub fn prepare(
    paths: &PreviewPaths,
    index: Arc<NativeIndex>,
    slots: [i32; 10],
    variants: Option<[i32; 10]>,
) -> io::Result<PreviewResult> {
    let primary = paths
        .resource_root
        .join("data/official_costume_config.json");
    let catalog = if primary.is_file() {
        primary
    } else {
        paths.base.join("Assets/Preview/costumeConfig.json")
    };
    let codes = if catalog.is_file() {
        load_catalog(&fs::read_to_string(catalog)?).map_err(io::Error::other)?
    } else {
        Default::default()
    };
    let flags = fs::read_to_string(paths.resource_root.join("data/costume_render_meta.json"))
        .ok()
        .and_then(|x| load_flags(&x).ok())
        .unwrap_or_default();
    let hashes = manifest(&paths.base.join("Assets/Preview/resource_list.txt"));
    let mut native = NativeFlash {
        asset_root: paths.game_assets.clone(),
        index: index.clone(),
    };
    let mut port = LocalPreview {
        base: &paths.base,
        resources: &paths.resource_root,
        preview_cache: &paths.preview_cache,
        codes,
        render_flags: flags,
        archives: HashMap::new(),
        native: &mut native,
    };
    let p = plan(&port, slots, variants);
    let mut pending_downloads = vec![];
    for code in p.codes.iter().flatten() {
        let facts = Facts {
            paths,
            code,
            index: index.clone(),
            hashes: &hashes,
        };
        match archive_plan(code, &facts) {
            ArchivePlan::MaterializeNative { key } => {
                if let Some(file) = cache::resolve(
                    &paths.game_assets,
                    &index,
                    &format!("Display/{key}"),
                    Some(&key),
                )
                .filter(|x| x.is_file())
                {
                    port.archives.insert(code.clone(), file);
                }
            }
            request @ ArchivePlan::Download { .. } => pending_downloads.push(request),
            _ => {}
        }
    }
    let png = compose(&p, &mut port);
    Ok(PreviewResult {
        plan: p,
        png,
        pending_downloads,
    })
}
