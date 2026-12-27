#[cfg(feature = "studio")]
use crate::dto::{
    DecodedAseTemplateDto, OfficialTemplateDto, StudioProjectDto, StudioPublishRequestDto,
    StudioPublishResultDto,
};
use std::{
    cmp::Ordering,
    collections::{HashMap, HashSet, VecDeque},
    fs, io,
    path::{Path, PathBuf},
    process::Command,
    sync::{Arc, Condvar, Mutex, mpsc},
    thread,
    time::{SystemTime, UNIX_EPOCH},
};

#[cfg(feature = "studio")]
#[path = "studio.rs"]
mod studio;
#[cfg(feature = "studio")]
use studio::*;
use yeguo_app_bootstrap::{Context, Host as BootstrapHost, Request};
use yeguo_appearance::Outfit;
use yeguo_catalog::Filter;
use yeguo_diy_core::related::{self, Costume, OutfitSlots, RelatedOutfit};
use yeguo_import_bridge::Ready;
use yeguo_import_fs::paths::{ResourcePaths, StartupHooks};
use yeguo_p_app::PApp;
use yeguo_text::TextComparison;
use yeguo_wardrobe::Service as WardrobeService;
use yeguo_wardrobe_json::JsonRepository;

use crate::dto::{
    AppSnapshotDto, CatalogFilterDto, DiyGarmentDto, GarmentDto, ImportSummaryDto,
    RelatedOutfitDto, ResourceSummaryDto, StorageInfoDto, UploadedResourceFileDto,
    WardrobeEntryDto, WardrobeImportResultDto, build_equipped_slots, is_garment_equipped,
};

enum HostText {
    #[cfg(windows)]
    Icu(yeguo_text_icu::IcuText),
    Fallback,
}

impl HostText {
    fn new() -> Self {
        #[cfg(windows)]
        {
            if let Ok(icu) = yeguo_text_icu::IcuText::new("zh-CN") {
                return Self::Icu(icu);
            }
        }
        Self::Fallback
    }
}

impl TextComparison for HostText {
    fn ordinal_eq(&self, a: &str, b: &str) -> bool {
        match self {
            #[cfg(windows)]
            Self::Icu(t) => t.ordinal_eq(a, b),
            Self::Fallback => a.eq_ignore_ascii_case(b),
        }
    }

    fn ordinal_contains(&self, a: &str, b: &str) -> bool {
        match self {
            #[cfg(windows)]
            Self::Icu(t) => t.ordinal_contains(a, b),
            Self::Fallback => a.to_lowercase().contains(&b.to_lowercase()),
        }
    }

    fn name_order(&self, a: &str, b: &str) -> Ordering {
        match self {
            #[cfg(windows)]
            Self::Icu(t) => t.name_order(a, b),
            Self::Fallback => a.to_lowercase().cmp(&b.to_lowercase()),
        }
    }
}

struct DesktopBootstrapHost;

impl BootstrapHost for DesktopBootstrapHost {
    fn progress(&mut self, _percent: u32, _stage: &'static str) {}
    fn start_logging(&mut self) {}
    fn scratch_ready(&mut self, _scratch: &Path) -> io::Result<()> {
        Ok(())
    }
    fn run(&mut self, _context: &Context) -> io::Result<()> {
        Ok(())
    }
    fn apply_update_after_exit(&mut self) -> io::Result<()> {
        Ok(())
    }
    fn complete(&mut self) {}
}

struct DesktopStartupHooks;

impl StartupHooks for DesktopStartupHooks {
    fn clean_official_archives(&mut self, _paths: &ResourcePaths) -> io::Result<bool> {
        Ok(false)
    }
    fn start_background_pack_migration(&mut self, _paths: &ResourcePaths) {}
}

fn now_dotnet_ticks() -> i64 {
    const UNIX_EPOCH_TICKS: i64 = 621_355_968_000_000_000;
    let secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default();
    UNIX_EPOCH_TICKS + (secs.as_secs() as i64) * 10_000_000 + (secs.subsec_nanos() as i64) / 100
}

fn dir_size(path: &Path) -> u64 {
    let Ok(entries) = fs::read_dir(path) else {
        return 0;
    };
    let mut total = 0u64;
    for entry in entries.flatten() {
        let Ok(meta) = entry.metadata() else {
            continue;
        };
        if meta.is_file() {
            total = total.saturating_add(meta.len());
        } else if meta.is_dir() {
            total = total.saturating_add(dir_size(&entry.path()));
        }
    }
    total
}

fn build_related_index(app: &PApp<Ready, HostText>) -> Vec<RelatedOutfit> {
    let unavailable_ids: HashSet<i32> = app
        .catalog()
        .iter()
        .filter(|g| g.unavailable)
        .map(|g| g.id)
        .collect();
    let ctx = app.context();
    let prebuilt_paths = [
        ctx.paths.data().join("related_outfits.json"),
        ctx.paths.source.join("data").join("related_outfits.json"),
        ctx.paths.app.join("data").join("related_outfits.json"),
    ];
    let loaded = yeguo_diy_files::load_related(&prebuilt_paths);
    if !loaded.is_empty() {
        return loaded
            .into_iter()
            .filter(|r| !r.ids.iter().any(|id| unavailable_ids.contains(id)))
            .collect();
    }
    let costumes: Vec<Costume> = app
        .catalog()
        .iter()
        .map(|g| Costume {
            id: g.id,
            serial: g.serial,
            sex: g.sex,
            part: g.part.clone(),
            name: g.name.clone(),
            path: g.path.clone(),
        })
        .collect();
    related::build(&costumes, |c| !unavailable_ids.contains(&c.id))
}

fn upscale_nearest_2x(src: &yeguo_raster::RgbaImage) -> yeguo_raster::RgbaImage {
    let (w, h) = src.dimensions();
    let (nw, nh) = (w.saturating_mul(2), h.saturating_mul(2));
    let mut dst = yeguo_raster::RgbaImage::new(nw, nh);
    let src_raw = src.as_raw();
    let dst_raw = dst.as_mut();
    let w_usize = w as usize;
    let nw_usize = nw as usize;
    for y in 0..h as usize {
        let src_row = &src_raw[y * w_usize * 4..(y + 1) * w_usize * 4];
        let row0 = (y * 2) * nw_usize * 4;
        let row1 = (y * 2 + 1) * nw_usize * 4;
        for x in 0..w_usize {
            let px = &src_row[x * 4..x * 4 + 4];
            let bx = x * 2 * 4;
            dst_raw[row0 + bx..row0 + bx + 4].copy_from_slice(px);
            dst_raw[row0 + bx + 4..row0 + bx + 8].copy_from_slice(px);
            dst_raw[row1 + bx..row1 + bx + 4].copy_from_slice(px);
            dst_raw[row1 + bx + 4..row1 + bx + 8].copy_from_slice(px);
        }
    }
    dst
}

pub fn bootstrap_context() -> io::Result<(Context, PathBuf)> {
    let app_dir = if let Ok(dir) = std::env::var("YEGUO_APP_DIR") {
        PathBuf::from(dir)
    } else if cfg!(debug_assertions) {
        let sandbox = PathBuf::from(r"F:\Rust\YeGuoRustBuild\dev-sandbox\App");
        fs::create_dir_all(&sandbox)?;
        sandbox
    } else {
        std::env::current_exe()?
            .parent()
            .map(Path::to_path_buf)
            .ok_or_else(|| io::Error::other("unable to resolve executable directory"))?
    };

    let asset_override = std::env::var("YEGUO_ASSET_ROOT")
        .ok()
        .filter(|s| !s.trim().is_empty())
        .map(PathBuf::from);

    let mut host = DesktopBootstrapHost;
    let mut hooks = DesktopStartupHooks;
    let req = Request {
        app: &app_dir,
        asset_override: asset_override.as_deref(),
        other_instances_running: false,
    };
    let mut context = yeguo_app_bootstrap::prepare(req, &mut host, &mut hooks)?;
    if let Ok(source_override) = std::env::var("YEGUO_ASSET_ROOT") {
        let p = PathBuf::from(source_override.trim());
        if p.is_dir() {
            context.paths.source = p;
        }
    }
    if let Ok(resource_override) = std::env::var("YEGUO_RESOURCE_ROOT") {
        let p = PathBuf::from(resource_override.trim());
        if p.is_dir() {
            context.paths.root = p;
        }
    }
    let webview_cache_dir = context.layout.root.join("Cache").join("WebView");
    fs::create_dir_all(&webview_cache_dir)?;
    fs::create_dir_all(context.layout.root.join("Plugins").join("Themes"))?;
    fs::create_dir_all(context.layout.root.join("Projects"))?;
    Ok((context, webview_cache_dir))
}

enum WorkerMsg {
    Snapshot(mpsc::Sender<Result<AppSnapshotDto, String>>),
    FilterCatalog(
        CatalogFilterDto,
        mpsc::Sender<Result<Vec<GarmentDto>, String>>,
    ),
    Wear(i32, mpsc::Sender<Result<AppSnapshotDto, String>>),
    UnequipSlot(usize, mpsc::Sender<Result<AppSnapshotDto, String>>),
    ResetOutfit(mpsc::Sender<Result<AppSnapshotDto, String>>),
    SetModel {
        sex: i32,
        face: i32,
        reply: mpsc::Sender<Result<AppSnapshotDto, String>>,
    },
    Undo(mpsc::Sender<Result<AppSnapshotDto, String>>),
    Redo(mpsc::Sender<Result<AppSnapshotDto, String>>),
    ToggleFavorite(i32, mpsc::Sender<Result<bool, String>>),
    WardrobeList(mpsc::Sender<Result<Vec<WardrobeEntryDto>, String>>),
    SaveWardrobe {
        name: String,
        overwrite: bool,
        reply: mpsc::Sender<Result<WardrobeEntryDto, String>>,
    },
    RenameWardrobe {
        id: String,
        name: String,
        reply: mpsc::Sender<Result<(), String>>,
    },
    DeleteWardrobe {
        id: String,
        reply: mpsc::Sender<Result<(), String>>,
    },
    ExportWardrobeJson(mpsc::Sender<Result<String, String>>),
    ImportWardrobeJson {
        json: String,
        reply: mpsc::Sender<Result<WardrobeImportResultDto, String>>,
    },
    ApplyWardrobe(String, mpsc::Sender<Result<AppSnapshotDto, String>>),
    ApplyShareCode(String, mpsc::Sender<Result<AppSnapshotDto, String>>),
    RefreshCatalog(mpsc::Sender<Result<AppSnapshotDto, String>>),
    ListRelatedOutfits {
        show_all: bool,
        search: Option<String>,
        reply: mpsc::Sender<Result<Vec<RelatedOutfitDto>, String>>,
    },
    ApplyRelatedOutfit {
        set_type: i32,
        reply: mpsc::Sender<Result<AppSnapshotDto, String>>,
    },
    ListDiy(mpsc::Sender<Result<Vec<DiyGarmentDto>, String>>),
    RenameDiy {
        id: i32,
        name: String,
        reply: mpsc::Sender<Result<AppSnapshotDto, String>>,
    },
    DeleteDiy {
        id: i32,
        reply: mpsc::Sender<Result<AppSnapshotDto, String>>,
    },
    ImportResources {
        paths: Vec<String>,
        reply: mpsc::Sender<Result<ImportSummaryDto, String>>,
    },
    ImportResourceFiles {
        files: Vec<UploadedResourceFileDto>,
        reply: mpsc::Sender<Result<ImportSummaryDto, String>>,
    },
    ListOverrides(mpsc::Sender<Result<Vec<String>, String>>),
    RestoreOverride {
        code: String,
        reply: mpsc::Sender<Result<AppSnapshotDto, String>>,
    },
    ResourceSummary(mpsc::Sender<Result<ResourceSummaryDto, String>>),
    ClearTempCache(mpsc::Sender<Result<u64, String>>),
    #[cfg(feature = "studio")]
    ListStudioProjects(mpsc::Sender<Result<Vec<StudioProjectDto>, String>>),
    #[cfg(feature = "studio")]
    CreateStudioProject {
        name: String,
        part: String,
        sex: i32,
        reply: mpsc::Sender<Result<StudioProjectDto, String>>,
    },
    #[cfg(feature = "studio")]
    SaveStudioCanvasPng {
        project_dir: String,
        filename: String,
        bytes: Vec<u8>,
        overwrite: bool,
        reply: mpsc::Sender<Result<String, String>>,
    },
    #[cfg(feature = "studio")]
    OpenExternalEditor {
        path: String,
        reply: mpsc::Sender<Result<String, String>>,
    },
    OpenFolder {
        path: String,
        reply: mpsc::Sender<Result<(), String>>,
    },
    #[cfg(feature = "studio")]
    ListOfficialTemplates(mpsc::Sender<Result<Vec<OfficialTemplateDto>, String>>),
    #[cfg(feature = "studio")]
    LoadOfficialTemplate {
        filename: String,
        mode: Option<String>,
        reply: mpsc::Sender<Result<DecodedAseTemplateDto, String>>,
    },
    #[cfg(feature = "studio")]
    RenderTemplatePreview {
        filename: String,
        reply: mpsc::Sender<Result<Vec<u8>, String>>,
    },
    #[cfg(feature = "studio")]
    LoadStudioProject {
        project_dir: String,
        reply: mpsc::Sender<Result<DecodedAseTemplateDto, String>>,
    },
    #[cfg(feature = "studio")]
    RenderProjectPreview {
        project_dir: String,
        reply: mpsc::Sender<Result<Vec<u8>, String>>,
    },
    #[cfg(feature = "studio")]
    ImportGarmentToStudio {
        garment_id: i32,
        mode: Option<String>,
        reply: mpsc::Sender<Result<DecodedAseTemplateDto, String>>,
    },
    #[cfg(feature = "studio")]
    PublishStudioGarment {
        req: StudioPublishRequestDto,
        reply: mpsc::Sender<Result<StudioPublishResultDto, String>>,
    },
    RenderPreview {
        small: bool,
        direction: i32,
        elapsed: i64,
        reply: mpsc::Sender<Result<Vec<u8>, String>>,
    },
    RenderThumbnail {
        id: i32,
        w: u32,
        h: u32,
        reply: mpsc::Sender<Result<Vec<u8>, String>>,
    },
    RenderWardrobe {
        id: String,
        reply: mpsc::Sender<Result<Vec<u8>, String>>,
    },
    RenderRelatedSet {
        set_type: i32,
        reply: mpsc::Sender<Result<Vec<u8>, String>>,
    },
    SavePreviewPng {
        small: bool,
        direction: i32,
        elapsed: i64,
        reply: mpsc::Sender<Result<String, String>>,
    },
}

struct PriorityQueue {
    queues: Mutex<(VecDeque<WorkerMsg>, VecDeque<WorkerMsg>, Option<String>)>,
    notify: Condvar,
}

impl PriorityQueue {
    fn new() -> Self {
        Self {
            queues: Mutex::new((VecDeque::new(), VecDeque::new(), None)),
            notify: Condvar::new(),
        }
    }

    fn fail(&self, err: String) {
        let mut guard = self.queues.lock().expect("priority queue poisoned");
        guard.2 = Some(err);
        guard.0.clear();
        guard.1.clear();
        self.notify.notify_all();
    }

    fn push_high(&self, msg: WorkerMsg) -> Result<(), String> {
        let mut guard = self.queues.lock().expect("priority queue poisoned");
        if let Some(err) = &guard.2 {
            return Err(err.clone());
        }
        guard.0.push_back(msg);
        self.notify.notify_one();
        Ok(())
    }

    fn push_bg(&self, msg: WorkerMsg) -> Result<(), String> {
        let mut guard = self.queues.lock().expect("priority queue poisoned");
        if let Some(err) = &guard.2 {
            return Err(err.clone());
        }
        guard.1.push_back(msg);
        self.notify.notify_one();
        Ok(())
    }

    fn pop(&self) -> WorkerMsg {
        let mut guard = self.queues.lock().expect("priority queue poisoned");
        loop {
            if let Some(msg) = guard.0.pop_front() {
                return msg;
            }
            if let Some(msg) = guard.1.pop_front() {
                return msg;
            }
            guard = self.notify.wait(guard).expect("priority queue poisoned");
        }
    }
}

#[derive(Clone)]
pub struct AppWorker {
    queue: Arc<PriorityQueue>,
}

impl AppWorker {
    pub fn spawn(context: Context, webview_cache_dir: PathBuf) -> Result<Self, String> {
        let queue = Arc::new(PriorityQueue::new());
        let worker_queue = Arc::clone(&queue);

        thread::Builder::new()
            .name("yeguo-p-app".into())
            .spawn(move || {
                let text = HostText::new();
                let mut app = match PApp::open(context, Ready, text, now_dotnet_ticks()) {
                    Ok(app) => app,
                    Err(e) => {
                        worker_queue.fail(e.to_string());
                        return;
                    }
                };
                let cmp = HostText::new();
                let mut related_cache: Option<Vec<RelatedOutfit>> = None;
                let mut preview_revision: u64 = 1;
                let mut thumb_cache: HashMap<(i32, u32, u32), Vec<u8>> = HashMap::new();
                let mut preview_cache: HashMap<(u64, bool, i32), Vec<u8>> = HashMap::new();
                let mut set_cache: HashMap<i32, Vec<u8>> = HashMap::new();
                #[cfg(feature = "studio")]
                let mut template_preview_cache: HashMap<String, Vec<u8>> = HashMap::new();

                loop {
                    let msg = worker_queue.pop();
                    // Dropping the failed message closes its reply channel. Keep serving other requests.
                    if std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| match msg {
                        WorkerMsg::Snapshot(reply) => {
                            let _ = reply.send(Ok(make_snapshot(
                                &app,
                                &webview_cache_dir,
                                preview_revision,
                            )));
                        }
                        WorkerMsg::FilterCatalog(filter, reply) => {
                            let favorites = app.favorites().clone();
                            let current = app.current().clone();
                            let part_ref = filter
                                .part
                                .as_deref()
                                .filter(|s| !s.trim().is_empty() && *s != "all");
                            let search_ref = filter.search.as_deref();
                            let opts = Filter {
                                favorite_ids: &favorites,
                                favorites_only: filter.favorites_only,
                                part: part_ref,
                                search: search_ref,
                                sex: filter.sex_filter(),
                                order: filter.sort_order(),
                            };
                            let rows: Vec<GarmentDto> = app
                                .filter(&opts)
                                .into_iter()
                                .map(|g| GarmentDto {
                                    id: g.id,
                                    serial: g.serial,
                                    sex: g.sex,
                                    part: g.part.clone(),
                                    name: g.name.clone(),
                                    unavailable: g.unavailable,
                                    unverified: g.unverified,
                                    is_favorite: favorites.contains(&g.id),
                                    is_equipped: is_garment_equipped(&current, g),
                                })
                                .collect();
                            let _ = reply.send(Ok(rows));
                        }
                        WorkerMsg::Wear(id, reply) => {
                            let res = app
                                .wear(id)
                                .map(|changed| {
                                    if changed {
                                        preview_revision += 1;
                                    }
                                    make_snapshot(&app, &webview_cache_dir, preview_revision)
                                })
                                .map_err(|e| format!("{e:?}"));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::UnequipSlot(slot_index, reply) => {
                            let mut next = app.current().clone();
                            if slot_index < next.slots.len() {
                                next.slots[slot_index] = 0;
                                next.variants[slot_index] = 0;
                            }
                            let res = app
                                .set_outfit(next)
                                .map(|changed| {
                                    if changed {
                                        preview_revision += 1;
                                    }
                                    make_snapshot(&app, &webview_cache_dir, preview_revision)
                                })
                                .map_err(|e| format!("{e:?}"));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ResetOutfit(reply) => {
                            let current = app.current();
                            let next = Outfit {
                                slots: [0; 10],
                                sex: current.sex,
                                face: current.face,
                                variants: [0; 10],
                            };
                            let res = app
                                .set_outfit(next)
                                .map(|changed| {
                                    if changed {
                                        preview_revision += 1;
                                    }
                                    make_snapshot(&app, &webview_cache_dir, preview_revision)
                                })
                                .map_err(|e| format!("{e:?}"));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::SetModel { sex, face, reply } => {
                            let mut next = app.current().clone();
                            next.sex = sex;
                            next.face = face;
                            let res = app
                                .set_outfit(next)
                                .map(|changed| {
                                    if changed {
                                        preview_revision += 1;
                                    }
                                    make_snapshot(&app, &webview_cache_dir, preview_revision)
                                })
                                .map_err(|e| format!("{e:?}"));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::Undo(reply) => {
                            if app.undo() {
                                preview_revision += 1;
                            }
                            let _ = reply.send(Ok(make_snapshot(
                                &app,
                                &webview_cache_dir,
                                preview_revision,
                            )));
                        }
                        WorkerMsg::Redo(reply) => {
                            if app.redo() {
                                preview_revision += 1;
                            }
                            let _ = reply.send(Ok(make_snapshot(
                                &app,
                                &webview_cache_dir,
                                preview_revision,
                            )));
                        }
                        WorkerMsg::ToggleFavorite(id, reply) => {
                            let res = app.toggle_favorite(id).map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::WardrobeList(reply) => {
                            let res = app
                                .wardrobe_list()
                                .map(|list| list.iter().map(WardrobeEntryDto::from).collect())
                                .map_err(|e| format!("{e:?}"));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::SaveWardrobe {
                            name,
                            overwrite,
                            reply,
                        } => {
                            let res = app
                                .save_wardrobe_with_overwrite(&name, overwrite)
                                .map(|entry| WardrobeEntryDto::from(&entry))
                                .map_err(|e| {
                                    let dbg = format!("{e:?}");
                                    if !overwrite && dbg.contains("DuplicateName") {
                                        format!(
                                            "CONFLICT::衣柜中已存在同名搭配「{}」，是否覆盖？",
                                            name.trim()
                                        )
                                    } else {
                                        dbg
                                    }
                                });
                            let _ = reply.send(res);
                        }
                        WorkerMsg::RenameWardrobe { id, name, reply } => {
                            let repo = JsonRepository::new(app.context().layout.wardrobe());
                            let svc = WardrobeService::new(&repo, &cmp);
                            let res = svc.list().map_err(|e| format!("{e:?}")).and_then(|list| {
                                let entry = list
                                    .into_iter()
                                    .find(|e| e.id == id)
                                    .ok_or_else(|| "未找到该衣柜穿搭".to_owned())?;
                                svc.rename(&entry, &name).map_err(|e| format!("{e:?}"))
                            });
                            let _ = reply.send(res);
                        }
                        WorkerMsg::DeleteWardrobe { id, reply } => {
                            let repo = JsonRepository::new(app.context().layout.wardrobe());
                            let svc = WardrobeService::new(&repo, &cmp);
                            let res = svc.list().map_err(|e| format!("{e:?}")).and_then(|list| {
                                let entry = list
                                    .into_iter()
                                    .find(|e| e.id == id)
                                    .ok_or_else(|| "未找到该衣柜穿搭".to_owned())?;
                                svc.delete(&entry).map_err(|e| format!("{e:?}"))
                            });
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ExportWardrobeJson(reply) => {
                            let repo = JsonRepository::new(app.context().layout.wardrobe());
                            let svc = WardrobeService::new(&repo, &cmp);
                            let res = yeguo_wardrobe_json::export(&svc)
                                .map_err(|e| format!("{e:?}"))
                                .and_then(|bytes| {
                                    String::from_utf8(bytes).map_err(|e| e.to_string())
                                });
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ImportWardrobeJson { json, reply } => {
                            let repo = JsonRepository::new(app.context().layout.wardrobe());
                            let svc = WardrobeService::new(&repo, &cmp);
                            let res = yeguo_wardrobe_json::import(&svc, json.as_bytes())
                                .map(|r| WardrobeImportResultDto {
                                    imported: r.imported,
                                    duplicates: r.duplicates,
                                    invalid: r.invalid,
                                })
                                .map_err(|e| format!("{e:?}"));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ApplyWardrobe(id, reply) => {
                            let res = app.wardrobe_list().map_err(|e| format!("{e:?}")).and_then(
                                |list| {
                                    let entry = list
                                        .into_iter()
                                        .find(|e| e.id == id)
                                        .ok_or_else(|| "未找到该衣柜穿搭".to_owned())?;
                                    app.apply_wardrobe(&entry)
                                        .map(|changed| {
                                            if changed {
                                                preview_revision += 1;
                                            }
                                            make_snapshot(
                                                &app,
                                                &webview_cache_dir,
                                                preview_revision,
                                            )
                                        })
                                        .map_err(|e| format!("{e:?}"))
                                },
                            );
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ApplyShareCode(text, reply) => {
                            let res = match yeguo_appearance::parse(&text) {
                                Some(parsed) => {
                                    let current = app.current();
                                    let next = Outfit {
                                        slots: parsed.slots,
                                        sex: current.sex,
                                        face: current.face,
                                        variants: parsed.variants.unwrap_or([0; 10]),
                                    };
                                    preview_cache.clear();
                                    app.set_outfit(next)
                                        .map(|changed| {
                                            if changed {
                                                preview_revision += 1;
                                            }
                                            make_snapshot(
                                                &app,
                                                &webview_cache_dir,
                                                preview_revision,
                                            )
                                        })
                                        .map_err(|e| format!("{e:?}"))
                                }
                                None => Err("无法解析穿搭码，请检查格式".to_owned()),
                            };
                            let _ = reply.send(res);
                        }
                        WorkerMsg::RefreshCatalog(reply) => {
                            let res = app
                                .refresh(now_dotnet_ticks())
                                .map(|()| {
                                    related_cache = None;
                                    thumb_cache.clear();
                                    preview_cache.clear();
                                    set_cache.clear();
                                    preview_revision += 1;
                                    make_snapshot(&app, &webview_cache_dir, preview_revision)
                                })
                                .map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ListRelatedOutfits {
                            show_all,
                            search,
                            reply,
                        } => {
                            let related_list =
                                related_cache.get_or_insert_with(|| build_related_index(&app));
                            let current = app.current();
                            let state = OutfitSlots {
                                slots: current.slots,
                                sexes: current.variants,
                            };
                            let query = search.unwrap_or_default();
                            let trimmed = query.trim();
                            // Wearing a set must only affect ranking in recommendation mode.
                            let ordered = if show_all {
                                let mut all: Vec<_> = related_list.iter().collect();
                                all.sort_by(|a, b| {
                                    cmp.name_order(&a.name, &b.name)
                                        .then(a.set_type.cmp(&b.set_type))
                                });
                                all
                            } else {
                                related::recommend(related_list, &state, false, |a, b| {
                                    cmp.name_order(a, b)
                                })
                            };
                            let rows: Vec<RelatedOutfitDto> = ordered
                                .into_iter()
                                .filter(|r| {
                                    trimmed.is_empty() || cmp.ordinal_contains(&r.name, trimmed)
                                })
                                .map(|r| RelatedOutfitDto {
                                    name: r.name.clone(),
                                    set_type: r.set_type,
                                    slots: r.slots.clone(),
                                    serials: r.serials.clone(),
                                    sexes: r.sexes.clone(),
                                    ids: r.ids.clone(),
                                    matched_count: r.matches(&state),
                                    total_count: r.slots.len(),
                                })
                                .collect();
                            let _ = reply.send(Ok(rows));
                        }
                        WorkerMsg::ApplyRelatedOutfit { set_type, reply } => {
                            let related_list =
                                related_cache.get_or_insert_with(|| build_related_index(&app));
                            let res = related_list
                                .iter()
                                .find(|r| r.set_type == set_type)
                                .ok_or_else(|| "未找到该套装".to_owned())
                                .and_then(|item| {
                                    let current = app.current();
                                    let empty = OutfitSlots {
                                        slots: [0; 10],
                                        sexes: [0; 10],
                                    };
                                    let (applied, _) = item
                                        .apply_to(&empty)
                                        .ok_or_else(|| "套装数据无效".to_owned())?;
                                    let next = Outfit {
                                        slots: applied.slots,
                                        sex: current.sex,
                                        face: current.face,
                                        variants: applied.sexes,
                                    };
                                    preview_cache.clear();
                                    app.set_outfit(next)
                                        .map(|changed| {
                                            if changed {
                                                preview_revision += 1;
                                            }
                                            make_snapshot(
                                                &app,
                                                &webview_cache_dir,
                                                preview_revision,
                                            )
                                        })
                                        .map_err(|e| format!("{e:?}"))
                                });
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ListDiy(reply) => {
                            let data_dir = app.context().paths.data();
                            let res = yeguo_diy_files::load(&data_dir)
                                .map(|items| {
                                    items
                                        .into_iter()
                                        .map(|g| {
                                            let runtime_code = yeguo_diy_core::runtime_code(
                                                g.sex, &g.part, g.serial,
                                            );
                                            DiyGarmentDto {
                                                id: g.id,
                                                serial: g.serial,
                                                sex: g.sex,
                                                part: g.part,
                                                name: g.name,
                                                yg_code: g.yg_code,
                                                runtime_code,
                                            }
                                        })
                                        .collect()
                                })
                                .map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::RenameDiy { id, name, reply } => {
                            let trimmed = name.trim();
                            let res = if trimmed.is_empty() || trimmed.encode_utf16().count() > 60 {
                                Err("名称不能为空且不超过 60 字".to_owned())
                            } else {
                                let data_dir = app.context().paths.data();
                                let cache_dir = app.context().paths.costume_cache();
                                yeguo_diy_files::load(&data_dir)
                                    .and_then(|mut items| {
                                        let Some(item) = items.iter_mut().find(|x| x.id == id)
                                        else {
                                            return Err(io::Error::new(
                                                io::ErrorKind::NotFound,
                                                "未找到该 DIY 服装",
                                            ));
                                        };
                                        item.name = trimmed.to_owned();
                                        yeguo_diy_files::save(&data_dir, &items)?;
                                        yeguo_diy_files::refresh(&data_dir, &cache_dir)?;
                                        app.refresh(now_dotnet_ticks())?;
                                        related_cache = None;
                                        preview_revision += 1;
                                        Ok(make_snapshot(
                                            &app,
                                            &webview_cache_dir,
                                            preview_revision,
                                        ))
                                    })
                                    .map_err(|e| e.to_string())
                            };
                            let _ = reply.send(res);
                        }
                        WorkerMsg::DeleteDiy { id, reply } => {
                            let data_dir = app.context().paths.data();
                            let cache_dir = app.context().paths.costume_cache();
                            let res = yeguo_diy_files::load(&data_dir)
                                .and_then(|mut items| {
                                    let removed = items.iter().find(|x| x.id == id).cloned();
                                    let Some(removed) = removed else {
                                        return Err(io::Error::new(
                                            io::ErrorKind::NotFound,
                                            "未找到该 DIY 服装",
                                        ));
                                    };
                                    items.retain(|x| x.id != id);
                                    yeguo_diy_files::save(&data_dir, &items)?;
                                    // Clean up orphaned DIY costume files from costume cache
                                    let runtime_code = yeguo_diy_core::runtime_code(
                                        removed.sex,
                                        &removed.part,
                                        removed.serial,
                                    );
                                    if let Ok(entries) = fs::read_dir(&cache_dir) {
                                        for entry in entries.flatten() {
                                            let fname = entry.file_name();
                                            let name = fname.to_string_lossy();
                                            if name.starts_with(&runtime_code)
                                                || (!removed.yg_code.is_empty()
                                                    && name.starts_with(&removed.yg_code))
                                            {
                                                let _ = fs::remove_file(entry.path());
                                                let _ = fs::remove_dir_all(entry.path());
                                            }
                                        }
                                    }
                                    if let Some(slot_idx) = yeguo_diy_core::part_slot(&removed.part)
                                    {
                                        let mut next = app.current().clone();
                                        if slot_idx < next.slots.len()
                                            && next.slots[slot_idx] == removed.serial
                                        {
                                            next.slots[slot_idx] = 0;
                                            next.variants[slot_idx] = 0;
                                            let _ = app.set_outfit(next);
                                        }
                                    }
                                    yeguo_diy_files::refresh(&data_dir, &cache_dir)?;
                                    app.refresh(now_dotnet_ticks())?;
                                    related_cache = None;
                                    thumb_cache.clear();
                                    preview_cache.clear();
                                    set_cache.clear();
                                    preview_revision += 1;
                                    Ok(make_snapshot(&app, &webview_cache_dir, preview_revision))
                                })
                                .map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ImportResources { paths, reply } => {
                            let file_paths: Vec<PathBuf> = paths
                                .into_iter()
                                .map(|s| PathBuf::from(s.trim().trim_matches('"')))
                                .filter(|p| !p.as_os_str().is_empty())
                                .collect();
                            let res = app
                                .import(&file_paths, &[], now_dotnet_ticks())
                                .map(|r| {
                                    related_cache = None;
                                    preview_revision += 1;
                                    ImportSummaryDto {
                                        imported: r.imported,
                                        registered: r.registered,
                                        failed: r.failed,
                                        messages: r.messages,
                                    }
                                })
                                .map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ImportResourceFiles { files, reply } => {
                            use base64::Engine as _;
                            let drop_dir = app
                                .context()
                                .layout
                                .root
                                .join("Temp")
                                .join(format!("import_drop_{}", now_dotnet_ticks()));
                            let _ = fs::create_dir_all(&drop_dir);
                            let mut saved_paths = Vec::new();
                            let mut decode_err: Option<String> = None;
                            for f in files {
                                let safe = Path::new(&f.filename)
                                    .file_name()
                                    .and_then(|s| s.to_str())
                                    .unwrap_or("upload.png");
                                match base64::engine::general_purpose::STANDARD
                                    .decode(&f.bytes_base64)
                                {
                                    Ok(bytes) => {
                                        let dest = drop_dir.join(safe);
                                        if let Err(e) = fs::write(&dest, bytes) {
                                            decode_err = Some(format!("写入临时文件失败：{e}"));
                                            break;
                                        }
                                        saved_paths.push(dest);
                                    }
                                    Err(e) => {
                                        decode_err = Some(format!("文件解码失败：{e}"));
                                        break;
                                    }
                                }
                            }
                            let res = if let Some(err) = decode_err {
                                Err(err)
                            } else {
                                app.import(&saved_paths, &[], now_dotnet_ticks())
                                    .map(|r| {
                                        related_cache = None;
                                        thumb_cache.clear();
                                        preview_cache.clear();
                                        set_cache.clear();
                                        preview_revision += 1;
                                        ImportSummaryDto {
                                            imported: r.imported,
                                            registered: r.registered,
                                            failed: r.failed,
                                            messages: r.messages,
                                        }
                                    })
                                    .map_err(|e| e.to_string())
                            };
                            let _ = fs::remove_dir_all(&drop_dir);
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ListOverrides(reply) => {
                            let res = yeguo_import_fs::overrides::list(&app.context().paths)
                                .map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::RestoreOverride { code, reply } => {
                            let res =
                                yeguo_import_fs::overrides::restore(&app.context().paths, &code)
                                    .and_then(|_| {
                                        app.refresh(now_dotnet_ticks())?;
                                        related_cache = None;
                                        preview_revision += 1;
                                        Ok(make_snapshot(
                                            &app,
                                            &webview_cache_dir,
                                            preview_revision,
                                        ))
                                    })
                                    .map_err(|e| e.to_string());
                            let _ = reply.send(res);
                        }
                        WorkerMsg::ResourceSummary(reply) => {
                            let cat = app.catalog();
                            let unavailable = cat.iter().filter(|g| g.unavailable).count();
                            let unverified = cat.iter().filter(|g| g.unverified).count();
                            let available = cat.len().saturating_sub(unavailable + unverified);
                            let diy_count = yeguo_diy_files::load(&app.context().paths.data())
                                .map(|v| v.len())
                                .unwrap_or(0);
                            let override_count =
                                yeguo_import_fs::overrides::list(&app.context().paths)
                                    .map(|v| v.len())
                                    .unwrap_or(0);
                            let ctx = app.context();
                            let summary = ResourceSummaryDto {
                                total_garments: cat.len(),
                                available_garments: available,
                                unavailable_garments: unavailable,
                                unverified_garments: unverified,
                                diy_count,
                                override_count,
                                resources_bytes: dir_size(&ctx.paths.root),
                                user_data_bytes: dir_size(&ctx.layout.root),
                                cache_bytes: dir_size(&ctx.layout.root.join("Cache")),
                                logs_bytes: dir_size(&ctx.paths.logs()),
                            };
                            let _ = reply.send(Ok(summary));
                        }
                        WorkerMsg::ClearTempCache(reply) => {
                            let temp = app.context().paths.temp();
                            let before = dir_size(&temp);
                            let res = if temp.is_dir() {
                                fs::remove_dir_all(&temp)
                                    .and_then(|()| fs::create_dir_all(&temp))
                                    .map(|()| before)
                                    .map_err(|e| e.to_string())
                            } else {
                                Ok(0)
                            };
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::ListStudioProjects(reply) => {
                            let projects_dir = app.context().layout.root.join("Projects");
                            let _ = fs::create_dir_all(&projects_dir);
                            let mut list = Vec::new();
                            if let Ok(entries) = fs::read_dir(&projects_dir) {
                                for entry in entries.flatten() {
                                    let path = entry.path();
                                    if !path.is_dir() {
                                        continue;
                                    }
                                    let meta_file = path.join("project.json");
                                    let raw = fs::read_to_string(&meta_file).ok();
                                    let parsed = raw.as_deref().and_then(|s| {
                                        serde_json::from_str::<serde_json::Value>(s).ok()
                                    });
                                    let name = parsed
                                        .as_ref()
                                        .and_then(|v| v["name"].as_str())
                                        .map(str::to_owned)
                                        .unwrap_or_else(|| {
                                            entry.file_name().to_string_lossy().into_owned()
                                        });
                                    let part = parsed
                                        .as_ref()
                                        .and_then(|v| v["part"].as_str())
                                        .unwrap_or("cset")
                                        .to_owned();
                                    let sex = parsed
                                        .as_ref()
                                        .and_then(|v| v["sex"].as_i64())
                                        .unwrap_or(2)
                                        as i32;
                                    let modified_ms = entry
                                        .metadata()
                                        .ok()
                                        .and_then(|m| m.modified().ok())
                                        .and_then(|t| t.duration_since(UNIX_EPOCH).ok())
                                        .map(|d| d.as_millis() as u64)
                                        .unwrap_or(0);
                                    list.push(StudioProjectDto {
                                        name,
                                        path: path.display().to_string(),
                                        part,
                                        sex,
                                        modified_ms,
                                    });
                                }
                            }
                            list.sort_by_key(|a| std::cmp::Reverse(a.modified_ms));
                            let _ = reply.send(Ok(list));
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::CreateStudioProject {
                            name,
                            part,
                            sex,
                            reply,
                        } => {
                            let trimmed = name.trim();
                            let res = if trimmed.is_empty() {
                                Err("工程名称不能为空".to_owned())
                            } else {
                                let safe_folder: String = trimmed
                                    .chars()
                                    .map(|c| {
                                        if matches!(
                                            c,
                                            '<' | '>' | ':' | '"' | '/' | '\\' | '|' | '?' | '*'
                                        ) {
                                            '_'
                                        } else {
                                            c
                                        }
                                    })
                                    .collect();
                                let dir = app
                                    .context()
                                    .layout
                                    .root
                                    .join("Projects")
                                    .join(&safe_folder);
                                fs::create_dir_all(&dir)
                                    .and_then(|()| {
                                        let meta = serde_json::json!({
                                            "name": trimmed,
                                            "part": part,
                                            "sex": sex,
                                        });
                                        fs::write(
                                            dir.join("project.json"),
                                            serde_json::to_string_pretty(&meta).unwrap_or_default(),
                                        )?;
                                        let now_ms = SystemTime::now()
                                            .duration_since(UNIX_EPOCH)
                                            .map(|d| d.as_millis() as u64)
                                            .unwrap_or(0);
                                        Ok(StudioProjectDto {
                                            name: trimmed.to_owned(),
                                            path: dir.display().to_string(),
                                            part,
                                            sex,
                                            modified_ms: now_ms,
                                        })
                                    })
                                    .map_err(|e| e.to_string())
                            };
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::SaveStudioCanvasPng {
                            project_dir,
                            filename,
                            bytes,
                            overwrite,
                            reply,
                        } => {
                            let clean_name: String = filename
                                .trim()
                                .chars()
                                .filter(|c| {
                                    c.is_ascii_alphanumeric() || matches!(c, '-' | '_' | '.')
                                })
                                .collect();
                            let res = if clean_name.is_empty() {
                                Err("文件名无效".to_owned())
                            } else if !bytes.starts_with(b"\x89PNG\r\n\x1a\n") {
                                Err("无效的 PNG 数据".to_owned())
                            } else {
                                let final_name = if clean_name.ends_with(".png") {
                                    clean_name
                                } else {
                                    format!("{clean_name}.png")
                                };
                                let dir = if project_dir.trim().is_empty() {
                                    app.context().layout.root.join("Projects").join("QuickDraw")
                                } else {
                                    PathBuf::from(project_dir)
                                };
                                let out = dir.join(&final_name);
                                if !overwrite && out.exists() {
                                    Err(format!(
                                        "CONFLICT::目录中已存在同名文件「{final_name}」，是否覆盖？"
                                    ))
                                } else {
                                    fs::create_dir_all(&dir)
                                        .and_then(|()| {
                                            fs::write(&out, &bytes)?;
                                            Ok(out.display().to_string())
                                        })
                                        .map_err(|e| e.to_string())
                                }
                            };
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::OpenExternalEditor { path, reply } => {
                            let res = launch_external_editor(app.context(), Path::new(&path));
                            let _ = reply.send(res);
                        }
                        WorkerMsg::OpenFolder { path, reply } => {
                            let res = open_folder(Path::new(&path));
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::ListOfficialTemplates(reply) => {
                            let _ = reply.send(Ok(scan_official_templates(app.context())));
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::LoadOfficialTemplate {
                            filename,
                            mode,
                            reply,
                        } => {
                            let res = load_official_template_file_with_mode(
                                app.context(),
                                &filename,
                                mode.as_deref(),
                            );
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::RenderTemplatePreview { filename, reply } => {
                            if let Some(cached) = template_preview_cache.get(&filename) {
                                let _ = reply.send(Ok(cached.clone()));
                            } else {
                                let res = load_official_template_file(app.context(), &filename)
                                    .and_then(|decoded| render_decoded_template_png(&decoded));
                                if let Ok(bytes) = &res {
                                    template_preview_cache.insert(filename, bytes.clone());
                                }
                                let _ = reply.send(res);
                            }
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::LoadStudioProject { project_dir, reply } => {
                            let res = load_studio_project_doc(app.context(), &project_dir);
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::RenderProjectPreview { project_dir, reply } => {
                            let res = render_studio_project_preview(Path::new(&project_dir));
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::ImportGarmentToStudio {
                            garment_id,
                            mode,
                            reply,
                        } => {
                            let res =
                                import_garment_for_studio(&app, garment_id, mode.as_deref());
                            let _ = reply.send(res);
                        }
                        #[cfg(feature = "studio")]
                        WorkerMsg::PublishStudioGarment { req, reply } => {
                            let res = publish_studio_garment_impl(
                                &mut app,
                                &webview_cache_dir,
                                &mut related_cache,
                                &mut thumb_cache,
                                &mut preview_cache,
                                &mut set_cache,
                                &mut preview_revision,
                                req,
                            );
                            let _ = reply.send(res);
                        }
                        WorkerMsg::RenderPreview {
                            small,
                            direction,
                            elapsed,
                            reply,
                        } => {
                            if elapsed == 0 {
                                let key = (preview_revision, small, direction);
                                if let Some(cached) = preview_cache.get(&key) {
                                    let _ = reply.send(Ok(cached.clone()));
                                } else {
                                    if preview_cache.len() > 24 {
                                        preview_cache
                                            .retain(|(rev, _, _), _| *rev == preview_revision);
                                    }
                                    let img = app.preview(small, direction, 0);
                                    let res =
                                        yeguo_raster::encode_png(&img).map_err(|e| e.to_string());
                                    if let Ok(bytes) = &res {
                                        preview_cache.insert(key, bytes.clone());
                                    }
                                    let _ = reply.send(res);
                                }
                            } else {
                                let img = app.preview(small, direction, elapsed);
                                let res = yeguo_raster::encode_png(&img).map_err(|e| e.to_string());
                                let _ = reply.send(res);
                            }
                        }
                        WorkerMsg::RenderThumbnail { id, w, h, reply } => {
                            let native = w == 0 || h == 0;
                            let key = if native {
                                (id, 0, 0)
                            } else {
                                (id, w.clamp(32, 256), h.clamp(32, 256))
                            };
                            if let Some(cached) = thumb_cache.get(&key) {
                                let _ = reply.send(Ok(cached.clone()));
                            } else {
                                let res = if native {
                                    app.catalog_thumbnail(id, 600, 600)
                                        .map(|img| recover_native_from_3x(&img))
                                        .and_then(|img| yeguo_raster::encode_png(&img))
                                        .map_err(|e| e.to_string())
                                } else {
                                    app.catalog_thumbnail(id, key.1, key.2)
                                        .and_then(|img| yeguo_raster::encode_png(&img))
                                        .map_err(|e| e.to_string())
                                };
                                if let Ok(bytes) = &res {
                                    thumb_cache.insert(key, bytes.clone());
                                }
                                let _ = reply.send(res);
                            }
                        }
                        WorkerMsg::RenderWardrobe { id, reply } => {
                            let res = app.wardrobe_list().map_err(|e| format!("{e:?}")).and_then(
                                |list| {
                                    let entry = list
                                        .into_iter()
                                        .find(|e| e.id == id)
                                        .ok_or_else(|| "not found".to_owned())?;
                                    let img = app.wardrobe_preview(&entry.outfit);
                                    yeguo_raster::encode_png(&img).map_err(|e| e.to_string())
                                },
                            );
                            let _ = reply.send(res);
                        }
                        WorkerMsg::RenderRelatedSet { set_type, reply } => {
                            if let Some(cached) = set_cache.get(&set_type) {
                                let _ = reply.send(Ok(cached.clone()));
                            } else {
                                let related_list =
                                    related_cache.get_or_insert_with(|| build_related_index(&app));
                                let res = related_list
                                    .iter()
                                    .find(|r| r.set_type == set_type)
                                    .ok_or_else(|| "not found".to_owned())
                                    .and_then(|item| {
                                        let base = OutfitSlots::default();
                                        let (applied, _) = item
                                            .apply_to(&base)
                                            .ok_or_else(|| "invalid set".to_owned())?;
                                        let model_sex = item
                                            .sexes
                                            .iter()
                                            .copied()
                                            .find(|&s| s == 1 || s == 2)
                                            .unwrap_or(2);
                                        let outfit = Outfit {
                                            slots: applied.slots,
                                            sex: model_sex,
                                            face: 1,
                                            variants: applied.sexes,
                                        };
                                        let img = app.wardrobe_preview(&outfit);
                                        yeguo_raster::encode_png(&img).map_err(|e| e.to_string())
                                    });
                                if let Ok(bytes) = &res {
                                    set_cache.insert(set_type, bytes.clone());
                                }
                                let _ = reply.send(res);
                            }
                        }
                        WorkerMsg::SavePreviewPng {
                            small,
                            direction,
                            elapsed,
                            reply,
                        } => {
                            let exports_dir = app.context().layout.root.join("Exports");
                            let res = fs::create_dir_all(&exports_dir)
                                .map_err(|e| e.to_string())
                                .and_then(|()| {
                                    let img_1x = app.preview(small, direction, elapsed);
                                    let bytes_1x = yeguo_raster::encode_png(&img_1x)
                                        .map_err(|e| e.to_string())?;
                                    let img_2x = upscale_nearest_2x(&img_1x);
                                    let bytes_2x = yeguo_raster::encode_png(&img_2x)
                                        .map_err(|e| e.to_string())?;
                                    let secs = SystemTime::now()
                                        .duration_since(UNIX_EPOCH)
                                        .unwrap_or_default()
                                        .as_secs();
                                    let out_1x =
                                        exports_dir.join(format!("YeGuo-outfit-{secs}_1x.png"));
                                    let out_2x =
                                        exports_dir.join(format!("YeGuo-outfit-{secs}_2x.png"));
                                    fs::write(&out_1x, &bytes_1x).map_err(|e| e.to_string())?;
                                    fs::write(&out_2x, &bytes_2x).map_err(|e| e.to_string())?;
                                    Ok(exports_dir.display().to_string())
                                });
                            let _ = reply.send(res);
                        }
                    }))
                    .is_err()
                    {
                        eprintln!("worker request panicked");
                    }
                }
            })
            .map_err(|e| e.to_string())?;

        Ok(Self { queue })
    }

    fn call<T>(
        &self,
        make: impl FnOnce(mpsc::Sender<Result<T, String>>) -> WorkerMsg,
    ) -> Result<T, String> {
        let (reply_tx, reply_rx) = mpsc::channel();
        self.queue.push_high(make(reply_tx))?;
        reply_rx
            .recv()
            .map_err(|_| "App worker response channel closed".to_owned())?
    }

    fn call_bg<T>(
        &self,
        make: impl FnOnce(mpsc::Sender<Result<T, String>>) -> WorkerMsg,
    ) -> Result<T, String> {
        let (reply_tx, reply_rx) = mpsc::channel();
        self.queue.push_bg(make(reply_tx))?;
        reply_rx
            .recv()
            .map_err(|_| "App worker response channel closed".to_owned())?
    }

    pub fn snapshot(&self) -> Result<AppSnapshotDto, String> {
        self.call(WorkerMsg::Snapshot)
    }
    pub fn filter_catalog(&self, filter: CatalogFilterDto) -> Result<Vec<GarmentDto>, String> {
        self.call(|reply| WorkerMsg::FilterCatalog(filter, reply))
    }
    pub fn wear(&self, id: i32) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::Wear(id, reply))
    }
    pub fn unequip_slot(&self, slot_index: usize) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::UnequipSlot(slot_index, reply))
    }
    pub fn reset_outfit(&self) -> Result<AppSnapshotDto, String> {
        self.call(WorkerMsg::ResetOutfit)
    }
    pub fn set_model(&self, sex: i32, face: i32) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::SetModel { sex, face, reply })
    }
    pub fn undo(&self) -> Result<AppSnapshotDto, String> {
        self.call(WorkerMsg::Undo)
    }
    pub fn redo(&self) -> Result<AppSnapshotDto, String> {
        self.call(WorkerMsg::Redo)
    }
    pub fn toggle_favorite(&self, id: i32) -> Result<bool, String> {
        self.call(|reply| WorkerMsg::ToggleFavorite(id, reply))
    }
    pub fn wardrobe_list(&self) -> Result<Vec<WardrobeEntryDto>, String> {
        self.call(WorkerMsg::WardrobeList)
    }
    pub fn save_wardrobe(&self, name: String, overwrite: bool) -> Result<WardrobeEntryDto, String> {
        self.call(|reply| WorkerMsg::SaveWardrobe {
            name,
            overwrite,
            reply,
        })
    }
    pub fn rename_wardrobe(&self, id: String, name: String) -> Result<(), String> {
        self.call(|reply| WorkerMsg::RenameWardrobe { id, name, reply })
    }
    pub fn delete_wardrobe(&self, id: String) -> Result<(), String> {
        self.call(|reply| WorkerMsg::DeleteWardrobe { id, reply })
    }
    pub fn export_wardrobe_json(&self) -> Result<String, String> {
        self.call(WorkerMsg::ExportWardrobeJson)
    }
    pub fn import_wardrobe_json(&self, json: String) -> Result<WardrobeImportResultDto, String> {
        self.call(|reply| WorkerMsg::ImportWardrobeJson { json, reply })
    }
    pub fn apply_wardrobe(&self, id: String) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::ApplyWardrobe(id, reply))
    }
    pub fn apply_share_code(&self, text: String) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::ApplyShareCode(text, reply))
    }
    pub fn refresh_catalog(&self) -> Result<AppSnapshotDto, String> {
        self.call(WorkerMsg::RefreshCatalog)
    }
    pub fn list_related_outfits(
        &self,
        show_all: bool,
        search: Option<String>,
    ) -> Result<Vec<RelatedOutfitDto>, String> {
        self.call(|reply| WorkerMsg::ListRelatedOutfits {
            show_all,
            search,
            reply,
        })
    }
    pub fn apply_related_outfit(&self, set_type: i32) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::ApplyRelatedOutfit { set_type, reply })
    }
    pub fn list_diy(&self) -> Result<Vec<DiyGarmentDto>, String> {
        self.call(WorkerMsg::ListDiy)
    }
    pub fn rename_diy(&self, id: i32, name: String) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::RenameDiy { id, name, reply })
    }
    pub fn delete_diy(&self, id: i32) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::DeleteDiy { id, reply })
    }
    pub fn import_resources(&self, paths: Vec<String>) -> Result<ImportSummaryDto, String> {
        self.call(|reply| WorkerMsg::ImportResources { paths, reply })
    }
    pub fn import_resource_files(
        &self,
        files: Vec<UploadedResourceFileDto>,
    ) -> Result<ImportSummaryDto, String> {
        self.call(|reply| WorkerMsg::ImportResourceFiles { files, reply })
    }
    pub fn list_overrides(&self) -> Result<Vec<String>, String> {
        self.call(WorkerMsg::ListOverrides)
    }
    pub fn restore_override(&self, code: String) -> Result<AppSnapshotDto, String> {
        self.call(|reply| WorkerMsg::RestoreOverride { code, reply })
    }
    pub fn resource_summary(&self) -> Result<ResourceSummaryDto, String> {
        self.call(WorkerMsg::ResourceSummary)
    }
    pub fn clear_temp_cache(&self) -> Result<u64, String> {
        self.call(WorkerMsg::ClearTempCache)
    }
    #[cfg(feature = "studio")]
    pub fn list_studio_projects(&self) -> Result<Vec<StudioProjectDto>, String> {
        self.call(WorkerMsg::ListStudioProjects)
    }
    #[cfg(feature = "studio")]
    pub fn create_studio_project(
        &self,
        name: String,
        part: String,
        sex: i32,
    ) -> Result<StudioProjectDto, String> {
        self.call(|reply| WorkerMsg::CreateStudioProject {
            name,
            part,
            sex,
            reply,
        })
    }
    #[cfg(feature = "studio")]
    pub fn save_studio_canvas_png(
        &self,
        project_dir: String,
        filename: String,
        bytes: Vec<u8>,
        overwrite: bool,
    ) -> Result<String, String> {
        self.call(|reply| WorkerMsg::SaveStudioCanvasPng {
            project_dir,
            filename,
            bytes,
            overwrite,
            reply,
        })
    }
    #[cfg(feature = "studio")]
    pub fn open_external_editor(&self, path: String) -> Result<String, String> {
        self.call(|reply| WorkerMsg::OpenExternalEditor { path, reply })
    }
    pub fn open_folder(&self, path: String) -> Result<(), String> {
        self.call(|reply| WorkerMsg::OpenFolder { path, reply })
    }
    pub fn save_preview_png(
        &self,
        small: bool,
        direction: i32,
        elapsed: i64,
    ) -> Result<String, String> {
        self.call(|reply| WorkerMsg::SavePreviewPng {
            small,
            direction,
            elapsed,
            reply,
        })
    }
    #[cfg(feature = "studio")]
    pub fn list_official_templates(&self) -> Result<Vec<OfficialTemplateDto>, String> {
        self.call(WorkerMsg::ListOfficialTemplates)
    }
    #[cfg(feature = "studio")]
    pub fn load_official_template(
        &self,
        filename: String,
        mode: Option<String>,
    ) -> Result<DecodedAseTemplateDto, String> {
        self.call(|reply| WorkerMsg::LoadOfficialTemplate {
            filename,
            mode,
            reply,
        })
    }
    #[cfg(feature = "studio")]
    pub fn render_template_preview(&self, filename: String) -> Result<Vec<u8>, String> {
        self.call_bg(|reply| WorkerMsg::RenderTemplatePreview { filename, reply })
    }
    #[cfg(feature = "studio")]
    pub fn load_studio_project(
        &self,
        project_dir: String,
    ) -> Result<DecodedAseTemplateDto, String> {
        self.call(|reply| WorkerMsg::LoadStudioProject { project_dir, reply })
    }
    #[cfg(feature = "studio")]
    pub fn render_project_preview(&self, project_dir: String) -> Result<Vec<u8>, String> {
        self.call_bg(|reply| WorkerMsg::RenderProjectPreview { project_dir, reply })
    }
    #[cfg(feature = "studio")]
    pub fn import_garment_to_studio(
        &self,
        garment_id: i32,
        mode: Option<String>,
    ) -> Result<DecodedAseTemplateDto, String> {
        self.call(|reply| WorkerMsg::ImportGarmentToStudio {
            garment_id,
            mode,
            reply,
        })
    }
    #[cfg(feature = "studio")]
    pub fn publish_studio_garment(
        &self,
        req: StudioPublishRequestDto,
    ) -> Result<StudioPublishResultDto, String> {
        self.call(|reply| WorkerMsg::PublishStudioGarment { req, reply })
    }
    pub fn render_preview(
        &self,
        small: bool,
        direction: i32,
        elapsed: i64,
    ) -> Result<Vec<u8>, String> {
        self.call(|reply| WorkerMsg::RenderPreview {
            small,
            direction,
            elapsed,
            reply,
        })
    }
    pub fn render_thumbnail(&self, id: i32, w: u32, h: u32) -> Result<Vec<u8>, String> {
        self.call_bg(|reply| WorkerMsg::RenderThumbnail { id, w, h, reply })
    }
    pub fn render_wardrobe(&self, id: String) -> Result<Vec<u8>, String> {
        self.call_bg(|reply| WorkerMsg::RenderWardrobe { id, reply })
    }
    pub fn render_related_set(&self, set_type: i32) -> Result<Vec<u8>, String> {
        self.call_bg(|reply| WorkerMsg::RenderRelatedSet { set_type, reply })
    }
}

fn open_folder(path: &Path) -> Result<(), String> {
    #[cfg(windows)]
    {
        Command::new("explorer")
            .arg(path)
            .spawn()
            .map_err(|e| e.to_string())?;
        Ok(())
    }
    #[cfg(not(windows))]
    {
        let _ = path;
        Err("当前平台暂未适配打开目录".to_owned())
    }
}

fn make_snapshot(
    app: &PApp<Ready, HostText>,
    webview_cache_dir: &Path,
    preview_revision: u64,
) -> AppSnapshotDto {
    let outfit = app.current();
    let ctx = app.context();
    let wardrobe_count = app.wardrobe_list().map(|v| v.len()).unwrap_or(0);
    let diy_count = yeguo_diy_files::load(&ctx.paths.data())
        .map(|v| v.len())
        .unwrap_or(0);
    AppSnapshotDto {
        outfit: outfit.into(),
        equipped: build_equipped_slots(outfit, app.catalog()),
        share_code: outfit.share(true),
        plain_code: outfit.plain(),
        total_garments: app.catalog().len(),
        favorite_count: app.favorites().len(),
        wardrobe_count,
        diy_count,
        preview_revision,
        storage: StorageInfoDto {
            installation_root: ctx.installation.display().to_string(),
            active_data_root: ctx.layout.root.display().to_string(),
            resource_root: ctx.paths.root.display().to_string(),
            source_root: ctx.paths.source.display().to_string(),
            webview_cache_dir: webview_cache_dir.display().to_string(),
            logs_dir: ctx.paths.logs().display().to_string(),
            plugins_dir: ctx
                .layout
                .root
                .join("Plugins")
                .join("Themes")
                .display()
                .to_string(),
            projects_dir: ctx.layout.root.join("Projects").display().to_string(),
        },
    }
}

/// Recovers the exact 1:1 native pixel sprite from a 3× nearest-neighbor canvas produced by
/// `catalog_thumbnail(id, 600, 600)`. Because every native sprite ≤ 200×200 scales by an exact
/// integer `3.0`, cropping to the visible bounding box and sampling the center of each 3×3 block
/// restores the original crisp pixel grid with zero fractional distortion.
fn recover_native_from_3x(img: &yeguo_raster::RgbaImage) -> yeguo_raster::RgbaImage {
    let (iw, ih) = img.dimensions();
    let (mut l, mut t, mut r, mut b) = (iw, ih, 0u32, 0u32);
    for (x, y, p) in img.enumerate_pixels() {
        if p[3] > 0 {
            l = l.min(x);
            t = t.min(y);
            r = r.max(x + 1);
            b = b.max(y + 1);
        }
    }
    if r <= l || b <= t {
        return yeguo_raster::RgbaImage::new(1, 1);
    }
    let bw = r - l;
    let bh = b - t;
    let fits_3x = bw < iw && bh < ih && bw >= 3 && bh >= 3;
    if fits_3x {
        // Align to a 3×3 grid: verify inner 3×3 blocks are uniform before downsampling by 3.
        let nw = bw.div_ceil(3);
        let nh = bh.div_ceil(3);
        let mut uniform = true;
        'check: for sy in 0..nh {
            let py = t + sy * 3;
            for sx in 0..nw {
                let px = l + sx * 3;
                let ref_px = *img.get_pixel(px, py);
                for dy in 0..3 {
                    let yy = py + dy;
                    if yy >= b {
                        continue;
                    }
                    for dx in 0..3 {
                        let xx = px + dx;
                        if xx >= r {
                            continue;
                        }
                        if *img.get_pixel(xx, yy) != ref_px {
                            uniform = false;
                            break 'check;
                        }
                    }
                }
            }
        }
        if uniform {
            return yeguo_raster::RgbaImage::from_fn(nw, nh, |x, y| {
                let sx = (l + x * 3 + 1).min(r - 1);
                let sy = (t + y * 3 + 1).min(b - 1);
                *img.get_pixel(sx, sy)
            });
        }
    }
    // Fallback for oversized DIY assets (>200px): return tightly cropped image without distortion
    yeguo_raster::RgbaImage::from_fn(bw, bh, |x, y| *img.get_pixel(l + x, t + y))
}

#[cfg(test)]
mod thumb_tests {
    use super::recover_native_from_3x;

    #[test]
    fn recovers_exact_native_pixels_for_odd_and_even_sprites() {
        for (w, h) in [(41u32, 53u32), (68, 68)] {
            let mut raw = Vec::with_capacity((w * h * 4) as usize);
            for y in 0..h {
                for x in 0..w {
                    raw.extend_from_slice(&[
                        ((x * 17 + y * 7) % 255) as u8,
                        ((x * 5 + y * 29) % 255) as u8,
                        ((x * 13 + y * 11) % 255) as u8,
                        255,
                    ]);
                }
            }
            let src = yeguo_raster::RgbaImage::from_raw(w, h, raw).expect("valid raw rgba");
            let mut canvas = yeguo_raster::RgbaImage::new(600, 600);
            let ox = (600 - w * 3) / 2;
            let oy = (600 - h * 3) / 2;
            for y in 0..h {
                for x in 0..w {
                    let p = *src.get_pixel(x, y);
                    for dy in 0..3 {
                        for dx in 0..3 {
                            canvas.put_pixel(ox + x * 3 + dx, oy + y * 3 + dy, p);
                        }
                    }
                }
            }
            let recovered = recover_native_from_3x(&canvas);
            assert_eq!(recovered.dimensions(), (w, h));
            assert_eq!(recovered.as_raw(), src.as_raw());
        }
    }
}
