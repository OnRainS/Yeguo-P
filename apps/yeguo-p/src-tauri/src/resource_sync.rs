//! Official resource completion engine:
//! 1. Costume completion via `yeguo-resource-headless` (exact original YeGuo P policy, atomic packs, previews).
//! 2. Full 13-domain visual/building asset completion (furni, floor, wall, door, room, scene, pet, npc,
//!    animal, forest, egg, dish, flower) + official `furniConfig.json` & `propConfig.json`.

use std::{
    collections::HashMap,
    fs::{self, OpenOptions},
    io::{Read, Seek, SeekFrom, Write},
    path::{Path, PathBuf},
    sync::{
        Arc, Mutex,
        atomic::{AtomicBool, AtomicUsize, Ordering},
    },
    time::{Duration, SystemTime, UNIX_EPOCH},
};

use reqwest::blocking::{Client, Response};
use serde::{Deserialize, Serialize};
use tauri::{AppHandle, Emitter, Manager};
use yeguo_import_fs::paths::ResourcePaths;
use yeguo_resource_core::retry::{Error as RetryError, TransportError};
use yeguo_resource_headless::{RunResult, Service as HeadlessService, Source};
use yeguo_resource_transfer_host::Transport;
use yeguo_resource_update_core::{
    self as update_core, CostumeRecord, Headers, Outcome, RunMode, TaskError,
};
use yeguo_resource_update_host::{Cancel, Event as HostEvent, Request as HostRequest};

use crate::worker::AppWorker;

const SITE_ROOT: &str = "https://web.picatown.com/";
pub const SYNC_PROGRESS_TOPIC: &str = "resource://sync-progress";

pub const VISUAL_DOMAINS: &[(&str, &str)] = &[
    ("furni", "家具"),
    ("floor", "地板"),
    ("wall", "墙纸"),
    ("door", "门"),
    ("room", "房型"),
    ("scene", "地图场景"),
    ("pet", "宠物"),
    ("npc", "NPC"),
    ("animal", "动物"),
    ("forest", "森林物件"),
    ("egg", "蛋"),
    ("dish", "菜品"),
    ("flower", "花卉"),
];

#[derive(Debug, Clone, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ResourceSyncStateDto {
    pub running: bool,
    pub kind: String,
    pub message: String,
    pub completed: usize,
    pub total: usize,
    pub downloaded: usize,
    pub failed: usize,
    pub done: bool,
    pub error: Option<String>,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct VisualDomainSummaryDto {
    pub domain: String,
    pub label: String,
    pub cached: usize,
    pub total: usize,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct VisualReserveSummaryDto {
    pub manifest_ready: bool,
    pub has_furni_config: bool,
    pub has_prop_config: bool,
    pub total_cached: usize,
    pub total_available: usize,
    pub domains: Vec<VisualDomainSummaryDto>,
}

pub struct ResourceSyncManager {
    paths: ResourcePaths,
    state: Arc<Mutex<ResourceSyncStateDto>>,
    cancel_flag: Mutex<Option<Arc<AtomicBool>>>,
    headless_cancel: Mutex<Option<Cancel>>,
}

impl ResourceSyncManager {
    pub fn new(paths: ResourcePaths) -> Self {
        Self {
            paths,
            state: Arc::new(Mutex::new(ResourceSyncStateDto::default())),
            cancel_flag: Mutex::new(None),
            headless_cancel: Mutex::new(None),
        }
    }

    pub fn snapshot(&self) -> ResourceSyncStateDto {
        self.state.lock().map(|g| g.clone()).unwrap_or_default()
    }

    pub fn cancel(&self) {
        if let Ok(g) = self.cancel_flag.lock()
            && let Some(flag) = g.as_ref()
        {
            flag.store(true, Ordering::SeqCst);
        }
        if let Ok(g) = self.headless_cancel.lock()
            && let Some(c) = g.as_ref()
        {
            c.cancel();
        }
    }

    fn try_begin(&self, kind: &str, message: &str) -> Result<(Arc<AtomicBool>, Cancel), String> {
        let mut st = self.state.lock().map_err(|_| "同步状态锁异常".to_owned())?;
        if st.running {
            return Err("当前已有资源补全任务正在进行，请等待完成或先取消".to_owned());
        }
        *st = ResourceSyncStateDto {
            running: true,
            kind: kind.to_owned(),
            message: message.to_owned(),
            completed: 0,
            total: 0,
            downloaded: 0,
            failed: 0,
            done: false,
            error: None,
        };
        let flag = Arc::new(AtomicBool::new(false));
        let hcancel = Cancel::default();
        if let Ok(mut g) = self.cancel_flag.lock() {
            *g = Some(flag.clone());
        }
        if let Ok(mut g) = self.headless_cancel.lock() {
            *g = Some(hcancel.clone());
        }
        Ok((flag, hcancel))
    }
}

fn build_http_client(timeout_secs: u64) -> Result<Client, String> {
    Client::builder()
        .user_agent("YeGuoP/0.3 resource-sync")
        .timeout(Duration::from_secs(timeout_secs))
        .connect_timeout(Duration::from_secs(15))
        .pool_max_idle_per_host(12)
        .build()
        .map_err(|e| format!("初始化 HTTP 客户端失败：{e}"))
}

fn now_dotnet_ticks() -> i64 {
    const EPOCH_TICKS: i64 = 621_355_968_000_000_000;
    let secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0);
    EPOCH_TICKS + secs * 10_000_000
}

fn map_reqwest_err(e: &reqwest::Error) -> TaskError {
    if e.is_timeout() {
        RetryError::Timeout.into()
    } else if let Some(status) = e.status() {
        RetryError::Http(Some(status.as_u16()), TransportError::General).into()
    } else {
        RetryError::Http(None, TransportError::General).into()
    }
}

struct ReqwestTransport {
    client: Client,
    response: Option<Response>,
    ok_status: bool,
    eof_reached: bool,
    downloaded: Arc<AtomicUsize>,
    failed: Arc<AtomicUsize>,
    counted: bool,
}

impl ReqwestTransport {
    fn record_once(&mut self, success: bool) {
        if !self.counted {
            self.counted = true;
            if success {
                self.downloaded.fetch_add(1, Ordering::Relaxed);
            } else {
                self.failed.fetch_add(1, Ordering::Relaxed);
            }
        }
    }
}

impl Transport for ReqwestTransport {
    fn open(
        &mut self,
        r: &CostumeRecord,
        deadline_ms: u64,
        cancelled: &dyn Fn() -> bool,
    ) -> Outcome<Headers> {
        if cancelled() {
            return Err(TaskError::Cancelled);
        }
        let resp = self
            .client
            .get(&r.url)
            .timeout(Duration::from_millis(deadline_ms.max(8_000)))
            .send()
            .map_err(|e| map_reqwest_err(&e))?;
        let status = resp.status().as_u16();
        let content_length = resp.content_length();
        let retry_after_ms = resp
            .headers()
            .get(reqwest::header::RETRY_AFTER)
            .and_then(|v| v.to_str().ok())
            .and_then(|s| s.parse::<u64>().ok())
            .map(|s| s * 1000);
        self.ok_status = (200..300).contains(&status);
        self.eof_reached = false;
        self.response = Some(resp);
        Ok(Headers {
            status,
            content_length,
            retry_after_ms,
        })
    }

    fn read(&mut self, b: &mut [u8], cancelled: &dyn Fn() -> bool) -> Outcome<usize> {
        if cancelled() {
            return Err(TaskError::Cancelled);
        }
        let Some(resp) = self.response.as_mut() else {
            return Ok(0);
        };
        let n = resp
            .read(b)
            .map_err(|_| RetryError::Http(None, TransportError::General))?;
        if n == 0 && self.ok_status {
            self.eof_reached = true;
        }
        Ok(n)
    }

    fn close(&mut self) {
        self.response = None;
        if self.eof_reached {
            self.record_once(true);
        } else if self.ok_status {
            self.record_once(false);
        }
    }
}

struct ReqwestSource {
    client: Client,
    manifest_cache: PathBuf,
    downloaded: Arc<AtomicUsize>,
    failed: Arc<AtomicUsize>,
}

impl Source for ReqwestSource {
    type Asset = ReqwestTransport;

    fn text(&self, path: &str, cancelled: &dyn Fn() -> bool) -> Outcome<String> {
        if cancelled() {
            return Err(TaskError::Cancelled);
        }
        let url = format!("{SITE_ROOT}{}", path.trim_start_matches('/'));
        let resp = self
            .client
            .get(&url)
            .send()
            .map_err(|e| map_reqwest_err(&e))?;
        if !resp.status().is_success() {
            return Err(RetryError::Http(
                Some(resp.status().as_u16()),
                TransportError::General,
            )
            .into());
        }
        let text = resp
            .text()
            .map_err(|_| TaskError::from(RetryError::Http(None, TransportError::General)))?;
        // Mirror the official resource_list manifest text for visual/building asset sync
        if path.contains("resource_list_") && text.len() > 1000 {
            if let Some(parent) = self.manifest_cache.parent() {
                let _ = fs::create_dir_all(parent);
            }
            let _ = fs::write(&self.manifest_cache, &text);
        }
        Ok(text)
    }

    fn asset(&self, _record: &CostumeRecord, _priority: bool) -> Outcome<Self::Asset> {
        Ok(ReqwestTransport {
            client: self.client.clone(),
            response: None,
            ok_status: false,
            eof_reached: false,
            downloaded: Arc::clone(&self.downloaded),
            failed: Arc::clone(&self.failed),
            counted: false,
        })
    }

    fn now_ticks(&self) -> i64 {
        now_dotnet_ticks()
    }

    fn retry_wait(
        &self,
        _round: u8,
        min_ms: u64,
        _max_ms: u64,
        cancelled: &dyn Fn() -> bool,
    ) -> Outcome<()> {
        let total = min_ms.min(4_000);
        let mut waited = 0u64;
        while waited < total {
            if cancelled() {
                return Err(TaskError::Cancelled);
            }
            let step = (total - waited).min(100);
            std::thread::sleep(Duration::from_millis(step));
            waited += step;
        }
        Ok(())
    }
}

fn manifest_cache_path(paths: &ResourcePaths) -> PathBuf {
    paths.data().join("official_resource_manifest.txt")
}

fn visual_cache_root(paths: &ResourcePaths) -> PathBuf {
    paths.root.join("VisualCache")
}

fn visual_packs_root(paths: &ResourcePaths) -> PathBuf {
    paths.root.join("VisualPacks")
}

const VISUAL_PACK_MAX_BYTES: u64 = 64 * 1024 * 1024;

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct VisualPackEntry {
    pub pack: String,
    pub offset: u64,
    pub len: u64,
    pub ext: String,
    pub hash: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct VisualPackIndexFile {
    schema: u32,
    entries: HashMap<String, VisualPackEntry>,
}

impl Default for VisualPackIndexFile {
    fn default() -> Self {
        Self {
            schema: 1,
            entries: HashMap::new(),
        }
    }
}

struct VisualPackStore {
    root: PathBuf,
    max_pack_bytes: u64,
    index: VisualPackIndexFile,
}

impl VisualPackStore {
    fn open(root: PathBuf) -> Self {
        Self::open_with_limit(root, VISUAL_PACK_MAX_BYTES)
    }

    fn open_with_limit(root: PathBuf, max_pack_bytes: u64) -> Self {
        let index_path = root.join("visual_pack_index.json");
        let index = fs::read_to_string(&index_path)
            .ok()
            .and_then(|s| serde_json::from_str::<VisualPackIndexFile>(&s).ok())
            .unwrap_or_default();
        Self {
            root,
            max_pack_bytes: max_pack_bytes.max(1),
            index,
        }
    }

    fn key(domain: &str, code: &str) -> String {
        format!("{}/{}", domain.to_ascii_lowercase(), code)
    }

    fn has_valid(&self, domain: &str, code: &str, expected_hash: Option<&str>) -> bool {
        let k = Self::key(domain, code);
        let Some(e) = self.index.entries.get(&k) else {
            return false;
        };
        if e.len == 0 {
            return false;
        }
        if let Some(h) = expected_hash
            && !e.hash.is_empty()
            && !e.hash.eq_ignore_ascii_case(h)
        {
            return false;
        }
        self.root.join(&e.pack).is_file()
    }

    fn count_domain(&self, domain: &str) -> usize {
        let prefix = format!("{}/", domain.to_ascii_lowercase());
        self.index
            .entries
            .iter()
            .filter(|(k, e)| k.starts_with(&prefix) && e.len > 0 && self.root.join(&e.pack).is_file())
            .count()
    }

    fn active_pack_name(&self, domain: &str, incoming_len: u64) -> String {
        let d = domain.to_ascii_lowercase();
        let mut vol: u32 = 0;
        loop {
            let name = format!("{d}_{vol:03}.ygpack");
            let path = self.root.join(&name);
            let cur_len = fs::metadata(&path).map(|m| m.len()).unwrap_or(0);
            if cur_len == 0 || cur_len.saturating_add(incoming_len) <= self.max_pack_bytes {
                return name;
            }
            vol += 1;
        }
    }

    fn append(
        &mut self,
        domain: &str,
        code: &str,
        ext: &str,
        hash: &str,
        bytes: &[u8],
    ) -> std::io::Result<()> {
        fs::create_dir_all(&self.root)?;
        let pack_name = self.active_pack_name(domain, bytes.len() as u64);
        let pack_path = self.root.join(&pack_name);
        let mut file = OpenOptions::new()
            .create(true)
            .append(true)
            .open(&pack_path)?;
        let offset = file.seek(SeekFrom::End(0))?;
        file.write_all(bytes)?;
        file.flush()?;
        self.index.entries.insert(
            Self::key(domain, code),
            VisualPackEntry {
                pack: pack_name,
                offset,
                len: bytes.len() as u64,
                ext: ext.to_owned(),
                hash: hash.to_owned(),
            },
        );
        Ok(())
    }

    fn save_index(&self) -> std::io::Result<()> {
        fs::create_dir_all(&self.root)?;
        let index_path = self.root.join("visual_pack_index.json");
        let tmp_path = self.root.join(".visual_pack_index.json.tmp");
        let bytes = serde_json::to_vec(&self.index).map_err(std::io::Error::other)?;
        fs::write(&tmp_path, bytes)?;
        fs::rename(&tmp_path, &index_path)?;
        Ok(())
    }

    #[allow(dead_code)]
    fn read_bytes(&self, domain: &str, code: &str) -> std::io::Result<Option<(String, Vec<u8>)>> {
        let Some(entry) = self.index.entries.get(&Self::key(domain, code)) else {
            return Ok(None);
        };
        let mut file = fs::File::open(self.root.join(&entry.pack))?;
        file.seek(SeekFrom::Start(entry.offset))?;
        let mut buf = vec![0u8; entry.len as usize];
        file.read_exact(&mut buf)?;
        Ok(Some((entry.ext.clone(), buf)))
    }

    /// Pack any legacy loose files from `VisualCache/<domain>/` into volumes and delete loose copies.
    fn migrate_loose_dir(&mut self, loose_root: &Path) -> usize {
        if !loose_root.is_dir() {
            return 0;
        }
        let mut migrated = 0usize;
        for (domain, _) in VISUAL_DOMAINS {
            let dir = loose_root.join(domain);
            let Ok(rd) = fs::read_dir(&dir) else {
                continue;
            };
            for ent in rd.flatten() {
                let p = ent.path();
                if !p.is_file() {
                    continue;
                }
                let Some(code) = p.file_stem().and_then(|s| s.to_str()) else {
                    continue;
                };
                let ext = p.extension().and_then(|s| s.to_str()).unwrap_or("zip");
                if self.has_valid(domain, code, None) {
                    let _ = fs::remove_file(&p);
                    continue;
                }
                if let Ok(bytes) = fs::read(&p)
                    && !bytes.is_empty()
                    && self.append(domain, code, ext, "", &bytes).is_ok()
                {
                    let _ = fs::remove_file(&p);
                    migrated += 1;
                }
            }
            let _ = fs::remove_dir(&dir);
        }
        if migrated > 0 {
            let _ = self.save_index();
        }
        let _ = fs::remove_dir(loose_root);
        migrated
    }
}

fn ensure_manifest_text(paths: &ResourcePaths, force_refresh: bool) -> Result<String, String> {
    let cache = manifest_cache_path(paths);
    if !force_refresh
        && cache.is_file()
        && let Ok(text) = fs::read_to_string(&cache)
        && text.len() > 1000
    {
        return Ok(text);
    }

    let client = build_http_client(30)?;
    let html = client
        .get(format!("{SITE_ROOT}index.html"))
        .send()
        .and_then(Response::error_for_status)
        .and_then(Response::text)
        .map_err(|e| format!("拉取官网入口失败：{e}"))?;
    let main_js = update_core::main_js_name(&html)
        .ok_or_else(|| "未能从官网入口解析 main.js 版本".to_owned())?;
    let js_text = client
        .get(format!("{SITE_ROOT}{main_js}"))
        .send()
        .and_then(Response::error_for_status)
        .and_then(Response::text)
        .map_err(|e| format!("拉取 {main_js} 失败：{e}"))?;
    let manifest_name = update_core::resource_manifest_name(&js_text)
        .ok_or_else(|| "未能解析官方资源清单文件名".to_owned())?;
    let manifest_text = client
        .get(format!("{SITE_ROOT}release/res/{manifest_name}"))
        .send()
        .and_then(Response::error_for_status)
        .and_then(Response::text)
        .map_err(|e| format!("拉取资源清单 {manifest_name} 失败：{e}"))?;
    if manifest_text.len() < 1000 {
        return Err("拉取到的资源清单内容异常".to_owned());
    }
    let _ = fs::create_dir_all(paths.data());
    let _ = fs::write(&cache, &manifest_text);
    Ok(manifest_text)
}

#[derive(Clone)]
struct VisualEntry {
    domain: String,
    code: String,
    logical_path: String,
    hash: String,
}

impl VisualEntry {
    fn ext(&self) -> &str {
        Path::new(&self.logical_path)
            .extension()
            .and_then(|s| s.to_str())
            .unwrap_or("zip")
    }

    fn url(&self) -> String {
        if let Some(slash) = self.logical_path.rfind('/') {
            let dir = &self.logical_path[..=slash];
            let file = &self.logical_path[slash + 1..];
            format!("{SITE_ROOT}release/res/{dir}{}_{file}", self.hash)
        } else {
            format!("{SITE_ROOT}release/res/{}_{}", self.hash, self.logical_path)
        }
    }
}

fn parse_visual_manifest(text: &str) -> (HashMap<String, Vec<VisualEntry>>, HashMap<String, String>) {
    let mut by_domain: HashMap<String, Vec<VisualEntry>> = VISUAL_DOMAINS
        .iter()
        .map(|(d, _)| ((*d).to_owned(), Vec::new()))
        .collect();
    let mut configs: HashMap<String, String> = HashMap::new();

    for raw in text.lines() {
        let line = raw.trim();
        let Some((path_raw, hash_raw)) = line.split_once(',') else {
            continue;
        };
        let logical = path_raw.trim().replace('\\', "/");
        let hash = hash_raw.trim();
        if hash.len() < 8 {
            continue;
        }
        if logical.eq_ignore_ascii_case("config/furniConfig.json")
            || logical.eq_ignore_ascii_case("config/propConfig.json")
        {
            configs.insert(logical.to_ascii_lowercase(), hash.to_owned());
            continue;
        }
        let Some((domain_raw, _)) = logical.split_once('/') else {
            continue;
        };
        let domain = domain_raw.to_ascii_lowercase();
        if let Some(list) = by_domain.get_mut(&domain) {
            let lower = logical.to_ascii_lowercase();
            if !(lower.ends_with(".zip") || lower.ends_with(".tmx")) {
                continue;
            }
            let Some(code) = Path::new(&logical).file_stem().and_then(|s| s.to_str()) else {
                continue;
            };
            if !code.is_empty() {
                list.push(VisualEntry {
                    domain,
                    code: code.to_owned(),
                    logical_path: logical,
                    hash: hash.to_owned(),
                });
            }
        }
    }
    (by_domain, configs)
}

fn emit_state(app: &AppHandle, state: &Arc<Mutex<ResourceSyncStateDto>>) {
    if let Ok(g) = state.lock() {
        let _ = app.emit(SYNC_PROGRESS_TOPIC, &*g);
    }
}

#[tauri::command]
pub fn get_resource_sync_state(app: AppHandle) -> ResourceSyncStateDto {
    app.state::<ResourceSyncManager>().snapshot()
}

#[tauri::command]
pub fn cancel_resource_sync(app: AppHandle) {
    app.state::<ResourceSyncManager>().cancel();
}

#[tauri::command]
pub async fn get_visual_domains_summary(
    app: AppHandle,
    refresh_manifest: bool,
) -> Result<VisualReserveSummaryDto, String> {
    let paths = app.state::<ResourceSyncManager>().paths.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let cache = manifest_cache_path(&paths);
        let text = if refresh_manifest || cache.is_file() {
            ensure_manifest_text(&paths, refresh_manifest).ok()
        } else {
            None
        };
        let vroot = visual_cache_root(&paths);
        let mut pack_store = VisualPackStore::open(visual_packs_root(&paths));
        pack_store.migrate_loose_dir(&vroot);
        let has_furni_config = paths.data().join("official_furni_config.json").is_file();
        let has_prop_config = paths.data().join("official_prop_config.json").is_file();

        let mut total_cached = 0usize;
        let mut total_available = 0usize;
        let mut domains = Vec::with_capacity(VISUAL_DOMAINS.len());

        if let Some(t) = text {
            let (grouped, _) = parse_visual_manifest(&t);
            for (domain, label) in VISUAL_DOMAINS {
                let entries = grouped.get(*domain).map(Vec::as_slice).unwrap_or(&[]);
                let cached = entries
                    .iter()
                    .filter(|e| pack_store.has_valid(&e.domain, &e.code, Some(&e.hash)))
                    .count();
                total_cached += cached;
                total_available += entries.len();
                domains.push(VisualDomainSummaryDto {
                    domain: (*domain).to_owned(),
                    label: (*label).to_owned(),
                    cached,
                    total: entries.len(),
                });
            }
            Ok(VisualReserveSummaryDto {
                manifest_ready: true,
                has_furni_config,
                has_prop_config,
                total_cached,
                total_available,
                domains,
            })
        } else {
            for (domain, label) in VISUAL_DOMAINS {
                let cached = pack_store.count_domain(domain);
                total_cached += cached;
                domains.push(VisualDomainSummaryDto {
                    domain: (*domain).to_owned(),
                    label: (*label).to_owned(),
                    cached,
                    total: 0,
                });
            }
            Ok(VisualReserveSummaryDto {
                manifest_ready: false,
                has_furni_config,
                has_prop_config,
                total_cached,
                total_available,
                domains,
            })
        }
    })
    .await
    .map_err(|e| e.to_string())?
}

fn localize_costume_sync_message(raw: &str, download: bool) -> String {
    match raw.trim().to_ascii_lowercase().as_str() {
        "checking version" => "正在检查官方服装资源版本…".to_owned(),
        "snapshot ready" => {
            if download {
                "资源清单已就绪，正在高速补全缺失服装…".to_owned()
            } else {
                "资源清单已就绪，正在校验本地素材…".to_owned()
            }
        }
        "" => "正在同步官方服装资源…".to_owned(),
        _ => raw.to_owned(),
    }
}

fn estimate_pending_costume_total(paths: &ResourcePaths) -> usize {
    let snapshot_path = paths.root.join("official_resource_snapshot.json");
    let Ok(text) = fs::read_to_string(&snapshot_path) else {
        return 0;
    };
    let Ok(val) = serde_json::from_str::<serde_json::Value>(&text) else {
        return 0;
    };
    let total_records = val
        .get("records")
        .or_else(|| val.get("Records"))
        .and_then(|v| v.as_array())
        .map(|a| a.len())
        .unwrap_or(0);
    if total_records == 0 {
        return 0;
    }
    let existing = fs::read_dir(paths.root.join("CostumePacks"))
        .ok()
        .map(|rd| {
            rd.flatten()
                .filter(|e| e.path().extension().is_some_and(|x| x == "ygc"))
                .count()
        })
        .unwrap_or(0);
    total_records.saturating_sub(existing)
}

#[tauri::command]
pub fn start_costume_sync(app: AppHandle, download: bool, full_audit: bool) -> Result<(), String> {
    let mgr = app.state::<ResourceSyncManager>();
    let (_flag, cancel) = mgr.try_begin(
        "costume",
        if download {
            "正在检查官方服装资源版本并补全缺失素材…"
        } else {
            "正在检查官方服装索引版本…"
        },
    )?;
    let paths = mgr.paths.clone();
    let state = mgr.state.clone();
    emit_state(&app, &state);

    std::thread::Builder::new()
        .name("yeguo-costume-sync".into())
        .spawn(move || {
            let live_dl = Arc::new(AtomicUsize::new(0));
            let live_fail = Arc::new(AtomicUsize::new(0));
            let ticker_stop = Arc::new(AtomicBool::new(false));

            // Background 250ms progress publisher so the UI always reflects live download counts
            let ticker_stop_c = Arc::clone(&ticker_stop);
            let live_dl_c = Arc::clone(&live_dl);
            let live_fail_c = Arc::clone(&live_fail);
            let state_c = Arc::clone(&state);
            let app_c = app.clone();
            let ticker = std::thread::Builder::new()
                .name("yeguo-costume-progress".into())
                .spawn(move || {
                    let mut last_dl = 0usize;
                    let mut last_fail = 0usize;
                    while !ticker_stop_c.load(Ordering::Relaxed) {
                        std::thread::sleep(Duration::from_millis(250));
                        let dl = live_dl_c.load(Ordering::Relaxed);
                        let fl = live_fail_c.load(Ordering::Relaxed);
                        if dl != last_dl || fl != last_fail {
                            last_dl = dl;
                            last_fail = fl;
                            if let Ok(mut g) = state_c.lock() {
                                g.downloaded = dl;
                                g.failed = fl;
                                g.completed = dl + fl;
                                if g.total > 0 && g.completed > g.total {
                                    g.total = g.completed;
                                }
                                g.message = if g.total > 0 {
                                    format!(
                                        "正在补全服装素材：{}/{}（已下载 {}）",
                                        g.completed, g.total, dl
                                    )
                                } else {
                                    format!("正在补全服装素材：已下载 {dl} 个资源包…")
                                };
                            }
                            emit_state(&app_c, &state_c);
                        }
                    }
                })
                .ok();

            let res: Result<String, String> = (|| {
                let client = build_http_client(45)?;
                let source = ReqwestSource {
                    client,
                    manifest_cache: manifest_cache_path(&paths),
                    downloaded: Arc::clone(&live_dl),
                    failed: Arc::clone(&live_fail),
                };
                let service = HeadlessService::new(paths.clone(), source, Vec::new())
                    .map_err(|e| format!("初始化资源同步引擎失败：{e}"))?;
                let req = HostRequest {
                    mode: RunMode {
                        download,
                        full_audit,
                    },
                    automatic: false,
                    observe_only: false,
                };
                let outcome = service
                    .refresh(req, &cancel, |ev| {
                        if let Ok(mut g) = state.lock() {
                            match ev {
                                HostEvent::Message(msg) => {
                                    let is_ready = msg.trim().eq_ignore_ascii_case("snapshot ready");
                                    g.message = localize_costume_sync_message(&msg, download);
                                    if is_ready && download && g.total == 0 {
                                        let est = estimate_pending_costume_total(&paths);
                                        if est > 0 {
                                            g.total = est;
                                        }
                                    }
                                }
                                HostEvent::Counts(c) => g.completed = c as usize,
                                HostEvent::Joined | HostEvent::WaitingForRepair => {}
                            }
                        }
                        emit_state(&app, &state);
                    })
                    .map_err(|e| format!("{e:?}"))?;

                let summary = match outcome {
                    Some(RunResult::Confirmed(n)) => format!("官方索引已是最新（共 {n} 项）"),
                    Some(RunResult::Reused(n)) => format!("已复用最新本地索引（共 {n} 项）"),
                    Some(RunResult::Audited(c)) => format!(
                        "校验完成：完整 {}，缺失 {}，待更新 {}",
                        c.complete, c.missing, c.outdated
                    ),
                    Some(RunResult::Updated(b)) => {
                        if let Ok(mut g) = state.lock() {
                            g.downloaded = b.counts.downloaded as usize;
                            g.failed = b.counts.failed as usize;
                            g.completed = (b.counts.downloaded + b.counts.skipped) as usize;
                            g.total = g.completed;
                        }
                        format!(
                            "服装补全完成：新增下载 {}，已有跳过 {}，失败 {}",
                            b.counts.downloaded, b.counts.skipped, b.counts.failed
                        )
                    }
                    None => "检查完成".to_owned(),
                };
                // Refresh live AppWorker catalog so newly downloaded costumes appear immediately!
                if let Some(worker) = app.try_state::<AppWorker>() {
                    let _ = worker.refresh_catalog();
                }
                Ok(summary)
            })();

            ticker_stop.store(true, Ordering::Relaxed);
            if let Some(handle) = ticker {
                let _ = handle.join();
            }

            if let Ok(mut g) = state.lock() {
                g.running = false;
                g.done = true;
                match res {
                    Ok(msg) => {
                        g.message = msg;
                        g.error = None;
                    }
                    Err(err) => {
                        g.message = format!("补全中断：{err}");
                        g.error = Some(err);
                    }
                }
            }
            emit_state(&app, &state);
        })
        .map_err(|e| format!("启动同步线程失败：{e}"))?;

    Ok(())
}

#[tauri::command]
pub fn start_visual_sync(app: AppHandle, domains: Vec<String>) -> Result<(), String> {
    let mgr = app.state::<ResourceSyncManager>();
    let (cancel_flag, _hcancel) = mgr.try_begin("visual", "正在拉取官方资源清单与家具配置…")?;
    let paths = mgr.paths.clone();
    let state = mgr.state.clone();
    emit_state(&app, &state);

    std::thread::Builder::new()
        .name("yeguo-visual-sync".into())
        .spawn(move || {
            let res: Result<String, String> = (|| {
                let text = ensure_manifest_text(&paths, false)?;
                let (grouped, configs) = parse_visual_manifest(&text);
                let client = build_http_client(45)?;
                let data_dir = paths.data();
                let _ = fs::create_dir_all(&data_dir);

                // Always ensure official furniConfig.json and propConfig.json for building/Room Studio
                for (logical_key, out_name) in [
                    ("config/furniconfig.json", "official_furni_config.json"),
                    ("config/propconfig.json", "official_prop_config.json"),
                ] {
                    let out_path = data_dir.join(out_name);
                    if !out_path.is_file()
                        && let Some(hash) = configs.get(logical_key)
                    {
                        let file_part = if logical_key.contains("furni") {
                            "furniConfig.json"
                        } else {
                            "propConfig.json"
                        };
                        let url = format!("{SITE_ROOT}release/res/config/{hash}_{file_part}");
                        if let Ok(resp) = client.get(&url).send().and_then(Response::error_for_status)
                            && let Ok(body) = resp.bytes()
                            && body.len() > 1000
                        {
                            let tmp = data_dir.join(format!(".{out_name}.tmp"));
                            if fs::write(&tmp, &body).is_ok() {
                                let _ = fs::rename(&tmp, &out_path);
                            }
                        }
                    }
                }

                let selected: Vec<String> = if domains.is_empty() {
                    VISUAL_DOMAINS.iter().map(|(d, _)| (*d).to_owned()).collect()
                } else {
                    domains.into_iter().map(|d| d.to_ascii_lowercase()).collect()
                };

                let vroot = visual_cache_root(&paths);
                let mut pack_store = VisualPackStore::open(visual_packs_root(&paths));
                pack_store.migrate_loose_dir(&vroot);

                let mut pending: Vec<VisualEntry> = Vec::new();
                let mut already_cached = 0usize;
                for d in &selected {
                    if let Some(list) = grouped.get(d) {
                        for entry in list {
                            if pack_store.has_valid(&entry.domain, &entry.code, Some(&entry.hash)) {
                                already_cached += 1;
                            } else {
                                pending.push(entry.clone());
                            }
                        }
                    }
                }

                let total = pending.len();
                if let Ok(mut g) = state.lock() {
                    g.total = total;
                    g.completed = 0;
                    g.message = if total == 0 {
                        format!("所选分类全部 {already_cached} 项已分卷打包就绪，无需重复下载")
                    } else {
                        format!(
                            "开始并行下载并分卷打包 {total} 项建造与世界资源（已跳过 {already_cached} 项）…"
                        )
                    };
                }
                emit_state(&app, &state);
                if total == 0 {
                    return Ok(format!("全部 {already_cached} 项资源已分卷打包就绪"));
                }

                let pack_store = Arc::new(Mutex::new(pack_store));
                let queue = Arc::new(Mutex::new(pending));
                let completed = Arc::new(AtomicUsize::new(0));
                let downloaded = Arc::new(AtomicUsize::new(0));
                let failed = Arc::new(AtomicUsize::new(0));
                let workers = 8usize.min(total).max(1);

                std::thread::scope(|scope| {
                    for _ in 0..workers {
                        let q = queue.clone();
                        let store = pack_store.clone();
                        let c_done = completed.clone();
                        let c_dl = downloaded.clone();
                        let c_fail = failed.clone();
                        let flag = cancel_flag.clone();
                        let st = state.clone();
                        let app_c = app.clone();
                        let http = client.clone();

                        scope.spawn(move || {
                            loop {
                                if flag.load(Ordering::SeqCst) {
                                    break;
                                }
                                let next = q.lock().ok().and_then(|mut g| g.pop());
                                let Some(entry) = next else {
                                    break;
                                };
                                let url = entry.url();
                                let mut fetched: Option<Vec<u8>> = None;
                                for _attempt in 0..2 {
                                    if flag.load(Ordering::SeqCst) {
                                        break;
                                    }
                                    if let Ok(resp) =
                                        http.get(&url).send().and_then(Response::error_for_status)
                                        && let Ok(bytes) = resp.bytes()
                                        && !bytes.is_empty()
                                    {
                                        fetched = Some(bytes.to_vec());
                                        break;
                                    }
                                }
                                let ok = if let Some(bytes) = fetched {
                                    if let Ok(mut ps) = store.lock() {
                                        let appended = ps
                                            .append(
                                                &entry.domain,
                                                &entry.code,
                                                entry.ext(),
                                                &entry.hash,
                                                &bytes,
                                            )
                                            .is_ok();
                                        if appended
                                            && c_dl.load(Ordering::Relaxed).is_multiple_of(64)
                                        {
                                            let _ = ps.save_index();
                                        }
                                        appended
                                    } else {
                                        false
                                    }
                                } else {
                                    false
                                };

                                if ok {
                                    c_dl.fetch_add(1, Ordering::Relaxed);
                                } else if !flag.load(Ordering::SeqCst) {
                                    c_fail.fetch_add(1, Ordering::Relaxed);
                                }
                                let done_now = c_done.fetch_add(1, Ordering::Relaxed) + 1;
                                if done_now.is_multiple_of(8) || done_now == total {
                                    if let Ok(mut g) = st.lock() {
                                        g.completed = done_now;
                                        g.downloaded = c_dl.load(Ordering::Relaxed);
                                        g.failed = c_fail.load(Ordering::Relaxed);
                                        g.message = format!(
                                            "正在下载并分卷打包：{done_now} / {total}（失败 {}）",
                                            g.failed
                                        );
                                    }
                                    emit_state(&app_c, &st);
                                }
                            }
                        });
                    }
                });

                if let Ok(ps) = pack_store.lock() {
                    let _ = ps.save_index();
                }

                let dl = downloaded.load(Ordering::Relaxed);
                let fl = failed.load(Ordering::Relaxed);
                if cancel_flag.load(Ordering::SeqCst) {
                    Ok(format!("已停止：本次已打包 {dl} 项（索引已保存，可随时续传）"))
                } else {
                    Ok(format!(
                        "分卷打包完成：新增打包 {dl} 项，跳过 {already_cached} 项，失败 {fl} 项"
                    ))
                }
            })();

            if let Ok(mut g) = state.lock() {
                g.running = false;
                g.done = true;
                match res {
                    Ok(msg) => {
                        g.message = msg;
                        g.error = None;
                    }
                    Err(err) => {
                        g.message = format!("下载失败：{err}");
                        g.error = Some(err);
                    }
                }
            }
            emit_state(&app, &state);
        })
        .map_err(|e| format!("启动视觉资源下载线程失败：{e}"))?;

    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn visual_pack_store_rolls_volumes_reads_exact_bytes_and_migrates_loose() {
        let base = std::env::temp_dir().join(format!("yeguo_vpack_{}", now_dotnet_ticks()));
        let packs_dir = base.join("VisualPacks");
        let loose_dir = base.join("VisualCache");

        // 1. Append with tiny 32-byte limit to force volume rollover
        let mut store = VisualPackStore::open_with_limit(packs_dir.clone(), 32);
        store
            .append("furni", "bed01", "zip", "h11111111", b"0123456789abcdef0123")
            .unwrap();
        store
            .append("furni", "bed02", "zip", "h22222222", b"ABCDEFGHIJKLMNOPQRST")
            .unwrap();
        store.save_index().unwrap();

        assert!(packs_dir.join("furni_000.ygpack").is_file());
        assert!(packs_dir.join("furni_001.ygpack").is_file());

        // 2. Reload from disk and verify O(1) exact byte readback
        let mut reloaded = VisualPackStore::open_with_limit(packs_dir.clone(), 32);
        assert!(reloaded.has_valid("furni", "bed01", Some("h11111111")));
        assert!(!reloaded.has_valid("furni", "bed01", Some("different")));
        assert_eq!(
            reloaded.read_bytes("furni", "bed01").unwrap(),
            Some(("zip".to_owned(), b"0123456789abcdef0123".to_vec()))
        );
        assert_eq!(
            reloaded.read_bytes("furni", "bed02").unwrap(),
            Some(("zip".to_owned(), b"ABCDEFGHIJKLMNOPQRST".to_vec()))
        );

        // 3. Migrate loose file from VisualCache into packs and verify loose deletion
        fs::create_dir_all(loose_dir.join("floor")).unwrap();
        let loose_file = loose_dir.join("floor").join("fl01.zip");
        fs::write(&loose_file, b"floor-tile-data").unwrap();
        assert_eq!(reloaded.migrate_loose_dir(&loose_dir), 1);
        assert!(!loose_file.exists());
        assert_eq!(
            reloaded.read_bytes("floor", "fl01").unwrap(),
            Some(("zip".to_owned(), b"floor-tile-data".to_vec()))
        );

        let _ = fs::remove_dir_all(&base);
    }
}
