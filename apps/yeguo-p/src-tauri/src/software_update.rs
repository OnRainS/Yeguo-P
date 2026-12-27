//! Velopack-compatible software self-updater built on `yeguo-update-core`.
//! Supports checking the static `releases.win-x64.json` feed, SHA-256 verified full `.nupkg`
//! download into `<VelopackRoot>/packages`, and invoking `Update.exe apply --package ... --waitPid`.

use std::{
    fs,
    io::{Read, Write},
    path::{Path, PathBuf},
    process::Command,
    sync::{Arc, Mutex},
    time::{Duration, SystemTime, UNIX_EPOCH},
};

#[cfg(windows)]
use std::os::windows::process::CommandExt;

use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use tauri::{AppHandle, Emitter, Manager};
use yeguo_update_core::{Decision, Gate, Phase, State, Version, is_newer, validate_release};

pub const APP_VERSION: &str = env!("CARGO_PKG_VERSION");
const REPOSITORY: &str = "OnRainS/Yeguo-P";
const DEFAULT_FEED_BASE: &str = "https://raw.githubusercontent.com/OnRainS/Yeguo-P/main/";
const FEED_FILENAME: &str = "releases.win-x64.json";
const UPDATE_EVENT_TOPIC: &str = "software-update://state";

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SoftwareUpdateSnapshotDto {
    pub current_version: String,
    pub installed: bool,
    pub stage: String,
    pub latest: Option<String>,
    pub progress: i32,
    pub error: Option<String>,
    pub can_apply: bool,
    pub download_url: Option<String>,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct PersistedUpdateState {
    attempt: i64,
    success: i64,
    latest: Option<String>,
    error: Option<String>,
    stage: String,
    progress: i32,
}

#[derive(Debug, Deserialize)]
struct VelopackFeed {
    #[serde(rename = "Assets", default)]
    assets: Vec<VelopackAsset>,
}

#[derive(Debug, Clone, Deserialize)]
struct VelopackAsset {
    #[serde(rename = "PackageId", default)]
    package_id: String,
    #[serde(rename = "Version", default)]
    version: String,
    #[serde(rename = "Type", default)]
    asset_type: String,
    #[serde(rename = "FileName", default)]
    file_name: String,
    #[serde(rename = "SHA256", default)]
    sha256: String,
    #[serde(rename = "Size", default)]
    size: i64,
}

#[derive(Debug, Clone)]
struct VelopackEnv {
    update_exe: PathBuf,
    packages_dir: PathBuf,
}

fn detect_velopack_env() -> Option<VelopackEnv> {
    let exe = std::env::current_exe().ok()?;
    let current_dir = exe.parent()?;
    if !current_dir
        .file_name()
        .is_some_and(|n| n.eq_ignore_ascii_case("current"))
    {
        return None;
    }
    if !current_dir.join("sq.version").is_file() {
        return None;
    }
    let root = current_dir.parent()?;
    let update_exe = root.join("Update.exe");
    if !update_exe.is_file() {
        return None;
    }
    Some(VelopackEnv {
        update_exe,
        packages_dir: root.join("packages"),
    })
}

fn find_pending_package(packages_dir: &Path) -> Option<(String, PathBuf)> {
    let entries = fs::read_dir(packages_dir).ok()?;
    let mut best: Option<(Version, String, PathBuf)> = None;
    for entry in entries.flatten() {
        let path = entry.path();
        if !path.is_file() {
            continue;
        }
        let Some(name) = path.file_name().and_then(|s| s.to_str()) else {
            continue;
        };
        let Some(rest) = name.strip_prefix("YeGuoP-") else {
            continue;
        };
        let Some(ver_str) = rest.strip_suffix("-win-x64-full.nupkg") else {
            continue;
        };
        if !is_newer(ver_str, APP_VERSION) {
            continue;
        }
        let Some(parsed) = Version::parse(ver_str) else {
            continue;
        };
        let replace = best
            .as_ref()
            .is_none_or(|(b, _, _)| parsed.precedence(b) == std::cmp::Ordering::Greater);
        if replace {
            best = Some((parsed, ver_str.to_owned(), path));
        }
    }
    best.map(|(_, v, p)| (v, p))
}

fn phase_str(p: Phase) -> &'static str {
    match p {
        Phase::Idle => "idle",
        Phase::Checking => "checking",
        Phase::Downloading => "downloading",
        Phase::Ready => "ready",
        Phase::Current => "current",
        Phase::Failed => "failed",
        Phase::Unmanaged => "unmanaged",
    }
}

fn parse_phase(s: &str) -> Phase {
    match s {
        "checking" => Phase::Checking,
        "downloading" => Phase::Downloading,
        "ready" => Phase::Ready,
        "current" => Phase::Current,
        "failed" => Phase::Failed,
        "unmanaged" => Phase::Unmanaged,
        _ => Phase::Idle,
    }
}

fn now_unix() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0)
}

struct Inner {
    state: State,
    gate: Gate,
    in_flight: bool,
    download_url: Option<String>,
}

pub struct SoftwareUpdateManager {
    state_path: PathBuf,
    velopack: Option<VelopackEnv>,
    inner: Arc<Mutex<Inner>>,
}

impl SoftwareUpdateManager {
    pub fn new(settings_dir: PathBuf) -> Self {
        let state_path = settings_dir.join("software-update-v2.json");
        let persisted = fs::read_to_string(&state_path)
            .ok()
            .and_then(|s| serde_json::from_str::<PersistedUpdateState>(&s).ok())
            .map(|p| {
                State {
                    attempt: p.attempt,
                    success: p.success,
                    latest: p.latest,
                    error: p.error,
                    stage: parse_phase(&p.stage),
                    progress: p.progress,
                }
                .restored()
            })
            .unwrap_or_default();

        Self {
            state_path,
            velopack: detect_velopack_env(),
            inner: Arc::new(Mutex::new(Inner {
                state: persisted,
                gate: Gate::default(),
                in_flight: false,
                download_url: None,
            })),
        }
    }

    pub fn snapshot(&self) -> SoftwareUpdateSnapshotDto {
        let installed = self.velopack.is_some();
        let pending = self
            .velopack
            .as_ref()
            .and_then(|v| find_pending_package(&v.packages_dir));
        let guard = self.inner.lock().ok();
        let (view, download_url) = match guard {
            Some(g) => {
                let v = if installed {
                    g.state.view(
                        true,
                        g.in_flight,
                        pending.as_ref().map(|(ver, _)| ver.as_str()),
                    )
                } else {
                    g.state.clone()
                };
                (v, g.download_url.clone())
            }
            None => (State::default(), None),
        };
        let stage = if !installed && view.stage == Phase::Idle {
            "unmanaged".to_owned()
        } else {
            phase_str(view.stage).to_owned()
        };
        let can_apply = installed && view.prepared(APP_VERSION) && pending.is_some();
        SoftwareUpdateSnapshotDto {
            current_version: APP_VERSION.to_owned(),
            installed,
            stage,
            latest: view.latest,
            progress: view.progress,
            error: view.error,
            can_apply,
            download_url,
        }
    }

    fn persist_state(&self, state: &State) {
        if let Some(parent) = self.state_path.parent() {
            let _ = fs::create_dir_all(parent);
        }
        let doc = PersistedUpdateState {
            attempt: state.attempt,
            success: state.success,
            latest: state.latest.clone(),
            error: state.error.clone(),
            stage: phase_str(state.stage).to_owned(),
            progress: state.progress,
        };
        if let Ok(json) = serde_json::to_string_pretty(&doc) {
            let tmp = self.state_path.with_extension("json.tmp");
            if fs::write(&tmp, json).is_ok() {
                let _ = fs::rename(&tmp, &self.state_path);
            }
        }
    }

    fn publish(&self, app: &AppHandle, state: State, persist: bool) {
        if let Ok(mut g) = self.inner.lock() {
            g.state = state.clone();
        }
        if persist {
            self.persist_state(&state);
        }
        let _ = app.emit(UPDATE_EVENT_TOPIC, self.snapshot());
    }

    pub fn trigger_check(&self, app: AppHandle, manual: bool) -> SoftwareUpdateSnapshotDto {
        let installed = self.velopack.is_some();
        let pending_ver = self
            .velopack
            .as_ref()
            .and_then(|v| find_pending_package(&v.packages_dir).map(|(ver, _)| ver));

        {
            let Ok(mut g) = self.inner.lock() else {
                return self.snapshot();
            };
            if g.in_flight {
                return self.snapshot();
            }
            if installed {
                let view = g.state.view(true, false, pending_ver.as_deref());
                let decision = g.gate.begin(manual, true, view.prepared(APP_VERSION));
                if decision != Decision::Start {
                    return self.snapshot();
                }
            } else if !manual {
                // Portable / dev sandbox: skip automatic startup check, allow manual version check
                return self.snapshot();
            }
            g.in_flight = true;
            g.state = g.state.clone().checking(now_unix());
        }

        let initial = self.snapshot();
        let _ = app.emit(UPDATE_EVENT_TOPIC, &initial);

        let state_path = self.state_path.clone();
        let velopack = self.velopack.clone();
        let inner = Arc::clone(&self.inner);

        std::thread::Builder::new()
            .name("yeguo-software-update".into())
            .spawn(move || {
                let worker = SoftwareUpdateManager {
                    state_path,
                    velopack,
                    inner,
                };
                worker.run_check(&app);
            })
            .ok();

        initial
    }

    #[cfg(not(feature = "sync"))]
    fn run_check(&self, app: &AppHandle) {
        let final_state = self
            .inner
            .lock()
            .map(|g| g.state.clone())
            .unwrap_or_default()
            .failed("当前构建未启用网络同步模块。".to_owned());
        if let Ok(mut g) = self.inner.lock() {
            g.in_flight = false;
            g.gate.finish();
        }
        self.publish(app, final_state, true);
    }

    #[cfg(feature = "sync")]
    fn run_check(&self, app: &AppHandle) {
        let base_state = self
            .inner
            .lock()
            .map(|g| g.state.clone())
            .unwrap_or_default();

        let outcome = self.execute_check_and_download(app, base_state.clone());
        let final_state = match outcome {
            Ok(s) => s,
            Err(msg) => base_state.failed(msg),
        };

        if let Ok(mut g) = self.inner.lock() {
            g.in_flight = false;
            g.gate.finish();
        }
        self.publish(app, final_state, true);
    }

    #[cfg(feature = "sync")]
    fn execute_check_and_download(
        &self,
        app: &AppHandle,
        state: State,
    ) -> Result<State, String> {
        let feed_spec = std::env::var("YEGUO_UPDATE_FEED")
            .ok()
            .filter(|s| !s.trim().is_empty())
            .unwrap_or_else(|| DEFAULT_FEED_BASE.to_owned());

        let local_feed_dir = Path::new(&feed_spec);
        let feed_text = if local_feed_dir.is_dir() {
            fs::read_to_string(local_feed_dir.join(FEED_FILENAME))
                .map_err(|_| "未找到本地更新索引文件。".to_owned())?
        } else {
            let feed_url = if feed_spec.ends_with(".json") {
                feed_spec.clone()
            } else {
                format!("{}/{}", feed_spec.trim_end_matches('/'), FEED_FILENAME)
            };
            let client = reqwest::blocking::Client::builder()
                .timeout(Duration::from_secs(20))
                .user_agent(format!("YeGuoP/{APP_VERSION}"))
                .build()
                .map_err(|_| "初始化网络客户端失败。".to_owned())?;
            let resp = client
                .get(&feed_url)
                .send()
                .map_err(|_| "连接更新服务失败，请检查网络后重试。".to_owned())?;
            if !resp.status().is_success() {
                return Err("更新服务暂不可用，请稍后重试。".to_owned());
            }
            resp.text()
                .map_err(|_| "读取更新索引失败，请稍后重试。".to_owned())?
        };

        let feed: VelopackFeed = serde_json::from_str(&feed_text)
            .map_err(|_| "更新索引格式无效。".to_owned())?;

        // Select newest valid Full release for YeGuoP
        let mut best: Option<(Version, VelopackAsset, String)> = None;
        for asset in feed.assets {
            if !asset.asset_type.eq_ignore_ascii_case("Full") {
                continue;
            }
            let url = validate_release(
                REPOSITORY,
                &asset.package_id,
                &asset.version,
                &asset.file_name,
                &asset.sha256,
                asset.size,
            )
            .map_err(|_| "更新索引校验未通过。".to_owned())?;
            let Some(parsed) = Version::parse(&asset.version) else {
                continue;
            };
            let replace = best
                .as_ref()
                .is_none_or(|(b, _, _)| parsed.precedence(b) == std::cmp::Ordering::Greater);
            if replace {
                best = Some((parsed, asset, url));
            }
        }

        let Some((_, target, download_url)) = best else {
            return Ok(state.current(now_unix()));
        };

        if !is_newer(&target.version, APP_VERSION) {
            if let Ok(mut g) = self.inner.lock() {
                g.download_url = None;
            }
            return Ok(state.current(now_unix()));
        }

        if let Ok(mut g) = self.inner.lock() {
            g.download_url = Some(download_url.clone());
        }

        let Some(velopack) = &self.velopack else {
            // Portable / dev build: report available version without modifying files
            let mut s = state;
            s.latest = Some(target.version);
            s.stage = Phase::Unmanaged;
            s.progress = 0;
            s.success = now_unix();
            return Ok(s);
        };

        fs::create_dir_all(&velopack.packages_dir)
            .map_err(|_| "无法创建更新缓存目录。".to_owned())?;
        let dest = velopack.packages_dir.join(&target.file_name);

        // Reuse already verified package if present
        if dest.is_file() && verify_file_sha256(&dest, &target.sha256, target.size as u64) {
            return state
                .ready(Some(target.version), now_unix())
                .map_err(|_| "更新包准备失败。".to_owned());
        }

        let downloading = state.downloading(target.version.clone());
        self.publish(app, downloading.clone(), false);

        let tmp = velopack
            .packages_dir
            .join(format!("{}.downloading.tmp", target.file_name));
        let _ = fs::remove_file(&tmp);

        let copy_res = if local_feed_dir.is_dir() {
            copy_with_progress(
                &local_feed_dir.join(&target.file_name),
                &tmp,
                target.size as u64,
                |pct| self.publish(app, downloading.clone().progress(pct), false),
            )
        } else {
            download_with_progress(&download_url, &tmp, target.size as u64, |pct| {
                self.publish(app, downloading.clone().progress(pct), false)
            })
        };

        let (actual_size, actual_sha) = match copy_res {
            Ok(v) => v,
            Err(e) => {
                let _ = fs::remove_file(&tmp);
                return Err(e);
            }
        };

        if actual_size != target.size as u64
            || !actual_sha.eq_ignore_ascii_case(&target.sha256)
        {
            let _ = fs::remove_file(&tmp);
            return Err("更新包完整性校验失败，已保留当前版本。".to_owned());
        }

        if dest.exists() {
            let _ = fs::remove_file(&dest);
        }
        fs::rename(&tmp, &dest).map_err(|_| "保存更新包失败。".to_owned())?;

        downloading
            .ready(Some(target.version), now_unix())
            .map_err(|_| "更新包未准备完成。".to_owned())
    }

    pub fn apply_and_restart(&self, app: &AppHandle) -> Result<(), String> {
        let velopack = self
            .velopack
            .as_ref()
            .ok_or_else(|| "当前为便携运行模式，请通过安装版执行自动更新。".to_owned())?;
        let (_, pkg_path) = find_pending_package(&velopack.packages_dir)
            .ok_or_else(|| "尚未下载就绪的更新包，请先检查更新。".to_owned())?;

        #[cfg(feature = "game")]
        {
            let _ = crate::light_embed::light_embed_close(app.clone());
        }

        let pid = std::process::id().to_string();
        let mut cmd = Command::new(&velopack.update_exe);
        #[cfg(windows)]
        cmd.creation_flags(CREATE_NO_WINDOW);
        cmd.arg("apply")
            .arg("--package")
            .arg(&pkg_path)
            .arg("--waitPid")
            .arg(&pid);

        cmd.spawn()
            .map_err(|e| format!("启动更新程序失败：{e}"))?;

        let app_clone = app.clone();
        std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(120));
            app_clone.exit(0);
        });
        Ok(())
    }
}

#[cfg(feature = "sync")]
fn verify_file_sha256(path: &Path, expected_hex: &str, expected_size: u64) -> bool {
    let Ok(meta) = fs::metadata(path) else {
        return false;
    };
    if meta.len() != expected_size {
        return false;
    }
    let Ok(mut file) = fs::File::open(path) else {
        return false;
    };
    let mut hasher = Sha256::new();
    let mut buf = [0u8; 65536];
    loop {
        match file.read(&mut buf) {
            Ok(0) => break,
            Ok(n) => hasher.update(&buf[..n]),
            Err(_) => return false,
        }
    }
    let digest = format!("{:x}", hasher.finalize());
    digest.eq_ignore_ascii_case(expected_hex)
}

#[cfg(feature = "sync")]
fn copy_with_progress(
    src: &Path,
    dst: &Path,
    total: u64,
    mut on_progress: impl FnMut(i32),
) -> Result<(u64, String), String> {
    let mut reader = fs::File::open(src).map_err(|_| "无法读取本地更新包。".to_owned())?;
    stream_to_file(&mut reader, dst, total, &mut on_progress)
}

#[cfg(feature = "sync")]
fn download_with_progress(
    url: &str,
    dst: &Path,
    total: u64,
    mut on_progress: impl FnMut(i32),
) -> Result<(u64, String), String> {
    let client = reqwest::blocking::Client::builder()
        .timeout(Duration::from_secs(600))
        .user_agent(format!("YeGuoP/{APP_VERSION}"))
        .build()
        .map_err(|_| "初始化下载客户端失败。".to_owned())?;
    let mut resp = client
        .get(url)
        .send()
        .map_err(|_| "下载更新包失败，请检查网络后重试。".to_owned())?;
    if !resp.status().is_success() {
        return Err("更新包下载失败，请稍后重试。".to_owned());
    }
    stream_to_file(&mut resp, dst, total, &mut on_progress)
}

#[cfg(feature = "sync")]
fn stream_to_file(
    reader: &mut impl Read,
    dst: &Path,
    total: u64,
    on_progress: &mut impl FnMut(i32),
) -> Result<(u64, String), String> {
    let mut file = fs::File::create(dst).map_err(|_| "无法写入临时更新文件。".to_owned())?;
    let mut hasher = Sha256::new();
    let mut buf = [0u8; 65536];
    let mut written: u64 = 0;
    let mut last_pct: i32 = -1;
    loop {
        let n = reader
            .read(&mut buf)
            .map_err(|_| "下载更新包中断，请稍后重试。".to_owned())?;
        if n == 0 {
            break;
        }
        file.write_all(&buf[..n])
            .map_err(|_| "写入更新包失败，请检查磁盘空间。".to_owned())?;
        hasher.update(&buf[..n]);
        written += n as u64;
        if let Some(raw_pct) = written.saturating_mul(100).checked_div(total) {
            let pct = raw_pct.min(100) as i32;
            if pct != last_pct {
                last_pct = pct;
                on_progress(pct);
            }
        }
    }
    file.flush()
        .map_err(|_| "刷新更新包到磁盘失败。".to_owned())?;
    Ok((written, format!("{:x}", hasher.finalize())))
}

#[tauri::command]
pub fn get_software_update_state(app: AppHandle) -> SoftwareUpdateSnapshotDto {
    app.state::<SoftwareUpdateManager>().snapshot()
}

#[tauri::command]
pub fn check_software_update(app: AppHandle, manual: bool) -> SoftwareUpdateSnapshotDto {
    app.state::<SoftwareUpdateManager>()
        .trigger_check(app.clone(), manual)
}

#[tauri::command]
pub fn apply_software_update(app: AppHandle) -> Result<(), String> {
    app.state::<SoftwareUpdateManager>().apply_and_restart(&app)
}
