//! Headless composition. Domain decisions remain in catalog, appearance, wardrobe and import.
use serde_json::Value;
use std::{
    collections::{HashMap, HashSet},
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_app_bootstrap::Context;
use yeguo_appearance::{
    Outfit,
    history::{History, InvalidOutfit},
};
use yeguo_diy_h5_bridge::H5Processor;
use yeguo_import_bridge::{MigrationFence, ResourceImport, diy::DiyRoutesImpl};
use yeguo_p_actor_preview::{Equipped, Frames, Meta, Preview, WardrobeCache, render};
use yeguo_p_asset_host::Host;
use yeguo_p_catalog::{self as catalog, Garment};
use yeguo_raster::RgbaImage;
use yeguo_resource_pack::{PackStore, address::is_costume_uri};
use yeguo_studio_core::motion::Step;
use yeguo_text::TextComparison;
use yeguo_wardrobe::{Entry, Error as WardrobeError, Service};
use yeguo_wardrobe_json::{Error as JsonError, JsonRepository};
pub struct PApp<F: MigrationFence, T: TextComparison> {
    context: Context,
    assets: Host,
    importer: ResourceImport<F, DiyRoutesImpl<H5Processor>>,
    wardrobe: JsonRepository,
    text: T,
    all: Vec<Garment>,
    official_meta: HashMap<String, Meta>,
    diy_meta: HashMap<i32, Meta>,
    motion: HashMap<String, Vec<Step>>,
    favorites: HashSet<i32>,
    history: History,
    frames: Frames,
    baked: WardrobeCache,
}
fn load_json(paths: &yeguo_import_fs::paths::ResourcePaths, name: &str) -> Option<Value> {
    let p = paths.data_file(Path::new(name)).ok()?;
    serde_json::from_str(&yeguo_text::decode_bom(&fs::read(p).ok()?)).ok()
}
fn load_meta(v: Option<Value>) -> HashMap<String, Meta> {
    let Some(Value::Object(map)) = v else {
        return HashMap::new();
    };
    map.into_iter()
        .filter_map(|(k, v)| {
            v.is_object().then(|| {
                (
                    k,
                    Meta {
                        cover_head: v["coverHead"].as_bool().unwrap_or(false),
                        display_template: v["displaytemplate"].as_bool().unwrap_or(false),
                        use_mask: v["useMask"].as_bool().unwrap_or(false),
                        motion_name: v["motionName"].as_str().unwrap_or("").into(),
                    },
                )
            })
        })
        .collect()
}
fn load_steps(v: Option<Value>) -> HashMap<String, Vec<Step>> {
    let Some(Value::Object(map)) = v else {
        return HashMap::new();
    };
    map.into_iter()
        .filter_map(|(k, v)| {
            let steps: Vec<_> = v
                .as_array()?
                .iter()
                .filter_map(|s| {
                    Some(Step {
                        frame: i32::try_from(s.get("frame")?.as_i64()?).ok()?,
                        duration: i32::try_from(s.get("duration")?.as_i64()?).ok()?,
                    })
                })
                .collect();
            (!steps.is_empty()).then_some((k, steps))
        })
        .collect()
}
impl<F: MigrationFence, T: TextComparison> PApp<F, T> {
    /// Caller supplies bootstrap context and migration fence from the same startup.
    pub fn open(context: Context, fence: F, text: T, now_ticks: i64) -> io::Result<Self> {
        let paths = &context.paths;
        let assets = Host::new(
            PackStore::new(&paths.root, paths.temp()),
            paths.source.clone(),
            paths.app.clone(),
            None,
            paths.root.join("CustomFaces"),
        );
        let importer = ResourceImport::new(
            paths.clone(),
            &paths.temp(),
            fence,
            DiyRoutesImpl::new(H5Processor),
        );
        let wardrobe = JsonRepository::new(context.layout.wardrobe());
        let favorites =
            catalog::load_favorites(&fs::read(context.layout.favorites()).unwrap_or_default());
        let mut app = Self {
            context,
            assets,
            importer,
            wardrobe,
            text,
            all: vec![],
            official_meta: HashMap::new(),
            diy_meta: HashMap::new(),
            motion: HashMap::new(),
            favorites,
            history: History::default(),
            frames: Frames::default(),
            baked: WardrobeCache::default(),
        };
        app.refresh(now_ticks)?;
        Ok(app)
    }
    pub fn context(&self) -> &Context {
        &self.context
    }
    pub fn catalog(&self) -> &[Garment] {
        &self.all
    }
    pub fn favorites(&self) -> &HashSet<i32> {
        &self.favorites
    }
    pub fn current(&self) -> &Outfit {
        self.history.current()
    }
    pub fn filter(&self, options: &yeguo_catalog::Filter<'_>) -> Vec<&Garment> {
        yeguo_catalog::apply(&self.all, options, &self.text)
    }
    pub fn refresh(&mut self, now_ticks: i64) -> io::Result<()> {
        self.assets.clear_images();
        self.frames.clear();
        self.baked.clear();
        self.assets
            .load_verified(&self.context.paths.snapshot_file());
        if self
            .assets
            .verified
            .as_ref()
            .is_some_and(|s| !s.is_fresh(now_ticks))
        {
            self.assets.verified = None;
        }
        let paths = &self.context.paths;
        let index = paths.data_file(Path::new("h5_costume_index.json"))?;
        let changed = yeguo_diy_h5_bridge::fill_missing_official_names_h5(
            &paths.data(),
            &paths.costume_cache(),
            &index,
        )?;
        if changed > 0 {
            yeguo_diy_files::refresh(&paths.data(), &paths.costume_cache())?;
        }
        let items = yeguo_diy_files::load(&paths.data())?;
        let mut all = catalog::official(&self.assets);
        let metadata = catalog::append_diy(
            &mut all,
            &items,
            |code| {
                paths
                    .costume_cache()
                    .join(code)
                    .join("catalog.png")
                    .to_string_lossy()
                    .into_owned()
            },
            |p| Path::new(p).is_file(),
        );
        let diy_meta = metadata
            .into_iter()
            .map(|(id, m)| {
                (
                    id,
                    Meta {
                        cover_head: m.cover_head,
                        display_template: m.display_template,
                        use_mask: m.use_mask,
                        motion_name: m.motion_name.unwrap_or_default(),
                    },
                )
            })
            .collect();
        let official_meta = load_meta(load_json(paths, "costume_render_meta.json"));
        let mut motion = load_steps(load_json(paths, "costume_motion_timing.json"));
        catalog::add_diy_motion(&mut motion, &items);
        self.all = all;
        self.diy_meta = diy_meta;
        self.official_meta = official_meta;
        self.motion = motion;
        Ok(())
    }
    pub fn set_outfit(&mut self, mut state: Outfit) -> Result<bool, InvalidOutfit> {
        catalog::apply_constraints(&mut state);
        self.history.apply(state)
    }
    pub fn wear(&mut self, id: i32) -> Result<bool, InvalidOutfit> {
        let Some(item) = self.all.iter().find(|g| g.id == id) else {
            return Ok(false);
        };
        let Some(next) = catalog::wear(self.history.current(), item) else {
            return Ok(false);
        };
        self.history.apply(next)
    }
    pub fn undo(&mut self) -> bool {
        self.history.undo()
    }
    pub fn redo(&mut self) -> bool {
        self.history.redo()
    }
    pub fn toggle_favorite(&mut self, id: i32) -> io::Result<bool> {
        let mut next = self.favorites.clone();
        let added = if next.remove(&id) {
            false
        } else {
            next.insert(id);
            true
        };
        yeguo_storage_fs::atomic::write(
            &self.context.layout.favorites(),
            &catalog::save_favorites(&next),
            false,
        )?;
        self.favorites = next;
        Ok(added)
    }
    pub fn import(
        &mut self,
        files: &[PathBuf],
        external_roots: &[PathBuf],
        now_ticks: i64,
    ) -> io::Result<yeguo_import_fs::import::ImportResult> {
        let result = self.importer.import(files, external_roots);
        // The import service may report partial success or fail after some physical work.
        // Always invalidate caches and read the actual persisted resource state.
        let refresh = self.refresh(now_ticks);
        match (result, refresh) {
            (Ok(v), Ok(())) => Ok(v),
            (Err(e), _) => Err(e),
            (Ok(_), Err(e)) => Err(e),
        }
    }
    fn view_equipped(&self, state: &Outfit) -> [Option<Equipped>; 10] {
        catalog::resolve_equipped(state, &self.all).map(|g| {
            g.map(|g| Equipped {
                id: g.id,
                sex: g.sex,
                serial: g.serial,
                path: g.path.clone(),
                virtual_asset: is_costume_uri(&g.path),
                authored: self.diy_meta.contains_key(&g.id),
            })
        })
    }
    /// Read-only outfit selection using the same catalog resolution as the normal preview.
    pub fn preview_equipped(&self, state: &Outfit) -> [Option<Equipped>; 10] {
        self.view_equipped(state)
    }
    /// Execute a headless actor preview over the shared renderer context, without
    /// applying the supplied outfit to the wardrobe history.
    pub fn with_actor_preview<R>(
        &mut self,
        state: &Outfit,
        eq: &[Option<Equipped>; 10],
        direction: i32,
        elapsed: i64,
        op: impl FnOnce(&Preview<'_>, &mut Host, &mut Frames) -> R,
    ) -> R {
        let view = Preview {
            outfit: state,
            equipped: eq,
            official: &self.official_meta,
            diy: &self.diy_meta,
            motion: &self.motion,
            draft: None,
            posed: false,
            baked: false,
            direction,
            elapsed,
        };
        op(&view, &mut self.assets, &mut self.frames)
    }
    pub fn preview(&mut self, small: bool, direction: i32, elapsed: i64) -> RgbaImage {
        let state = self.history.current().clone();
        let eq = self.view_equipped(&state);
        self.with_actor_preview(&state, &eq, direction, elapsed, |view, assets, frames| {
            let plan = if small {
                view.small(assets, frames)
            } else {
                view.large(assets, frames)
            };
            render(&plan, assets, small)
        })
    }
    pub fn catalog_thumbnail(&self, id: i32, w: u32, h: u32) -> io::Result<RgbaImage> {
        let g = self
            .all
            .iter()
            .find(|g| g.id == id)
            .ok_or_else(|| io::Error::new(io::ErrorKind::NotFound, "unknown garment"))?;
        let code = yeguo_diy_core::runtime_code(g.sex, &g.part, g.serial);
        let mask = self
            .diy_meta
            .get(&id)
            .or_else(|| self.official_meta.get(&code))
            .is_some_and(|m| m.use_mask);
        yeguo_catalog_face::catalog::build(
            &self.assets.thumbnail(&g.path),
            &g.part,
            g.sex,
            w,
            h,
            mask,
        )
    }
    pub fn wardrobe_preview(&mut self, state: &Outfit) -> RgbaImage {
        let eq = self.view_equipped(state);
        let view = Preview {
            outfit: state,
            equipped: &eq,
            official: &self.official_meta,
            diy: &self.diy_meta,
            motion: &self.motion,
            draft: None,
            posed: false,
            baked: true,
            direction: 5,
            elapsed: 0,
        };
        self.baked.bake(&view, &mut self.assets, &mut self.frames)
    }
    pub fn wardrobe_list(&self) -> Result<Vec<Entry>, WardrobeError<JsonError>> {
        Service::new(&self.wardrobe, &self.text).list()
    }
    pub fn save_wardrobe(&mut self, name: &str) -> Result<Entry, WardrobeError<JsonError>> {
        self.save_wardrobe_with_overwrite(name, false)
    }
    pub fn save_wardrobe_with_overwrite(
        &mut self,
        name: &str,
        overwrite: bool,
    ) -> Result<Entry, WardrobeError<JsonError>> {
        let state = self.history.current().clone();
        let img = self.wardrobe_preview(&state);
        let png =
            yeguo_raster::encode_png(&img).map_err(|e| WardrobeError::Backend(JsonError::Io(e)))?;
        yeguo_p_actions::save_wardrobe(
            &Service::new(&self.wardrobe, &self.text),
            &self.text,
            name,
            &state,
            Some(&png),
            overwrite,
        )
    }
    pub fn apply_wardrobe(&mut self, entry: &Entry) -> Result<bool, InvalidOutfit> {
        self.set_outfit(entry.outfit.clone())
    }
}
