//! Minimal headless composition using existing policy modules, not a second update engine.
mod parallel;
use serde_json::json;
use std::{
    fs,
    hash::{DefaultHasher, Hash, Hasher},
    io,
    path::PathBuf,
    sync::{Arc, Mutex, MutexGuard, TryLockError},
    thread,
    time::Duration,
};
use yeguo_import_fs::paths::{ResourcePaths, try_restore_costume};
use yeguo_resource_index_core::{self as index, CostumeRequest, EnsurePort, EnsureStatus};
use yeguo_resource_index_json::{ConfigFiles, IndexFiles, NameFiles, build_catalog, parse_array};
use yeguo_resource_manifest_core::{Manifest, inspect};
use yeguo_resource_manifest_json::{
    FileCache, audit_state_json, from_live_json, save_cache, try_load_cache,
};
use yeguo_resource_pack::PackStore;
use yeguo_resource_transfer_host::{Adapter, Pools, Transport};
use yeguo_resource_update_core as core;
use yeguo_resource_update_core::{
    AuditCounts, BulkResult, CacheStatus, CostumeRecord, ItemPort, Outcome, RetryError, SavedState,
    Snapshot, StatePort, TaskError,
};
use yeguo_resource_update_host::{Cancel, Coordinator, Event, Failure, JobHandle, Request};
use yeguo_resource_update_io::{StateFiles, atomic_json};
use yeguo_storage_fs::paths::reject_link_ancestors;
pub trait Source: Send + Sync + 'static {
    type Asset: Transport;
    fn text(&self, path: &str, cancelled: &dyn Fn() -> bool) -> Outcome<String>;
    fn asset(&self, record: &CostumeRecord, priority: bool) -> Outcome<Self::Asset>;
    fn now_ticks(&self) -> i64;
    fn retry_wait(
        &self,
        round: u8,
        min_ms: u64,
        max_ms: u64,
        cancelled: &dyn Fn() -> bool,
    ) -> Outcome<()>;
}
fn io_error(_: io::Error) -> TaskError {
    RetryError::LocalIo.into()
}
fn invalid() -> TaskError {
    RetryError::InvalidData.into()
}
fn to_failure(e: TaskError) -> Failure {
    match e {
        TaskError::Cancelled => Failure::Cancelled,
        TaskError::Failed(e) => Failure::Failed(format!("{e:?}")),
    }
}
fn check(cancel: &dyn Fn() -> bool) -> Outcome<()> {
    if cancel() {
        Err(TaskError::Cancelled)
    } else {
        Ok(())
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum RunResult {
    Confirmed(usize),
    Reused(usize),
    Audited(AuditCounts),
    Updated(BulkResult),
}
struct Shared<S: Source> {
    paths: ResourcePaths,
    packs: PackStore,
    pools: Pools,
    source: S,
    gates: Vec<Mutex<()>>,
    legacy: Vec<PathBuf>,
}
type Job = JobHandle<Snapshot, RunResult, u32>;
type Runner = Coordinator<Snapshot, RunResult, u32>;
pub struct Service<S: Source> {
    shared: Arc<Shared<S>>,
    runner: Runner,
}
impl<S: Source> Service<S> {
    pub fn new(paths: ResourcePaths, source: S, legacy: Vec<PathBuf>) -> io::Result<Self> {
        reject_link_ancestors(&paths.root)?;
        reject_link_ancestors(&paths.runtime)?;
        paths.ensure()?;
        let packs = PackStore::new(paths.root.clone(), paths.temp());
        packs.migrate_legacy_cache("headless-bootstrap", |_, _, _| {})?;
        let cached = if paths.data().join("h5_costume_index.json").is_file()
            && paths.data().join("costume_render_meta.json").is_file()
        {
            try_load_cache(&paths.snapshot_file())
        } else {
            None
        };
        let shared = Arc::new(Shared {
            paths,
            packs,
            pools: Pools::default(),
            source,
            gates: (0..1024).map(|_| Mutex::new(())).collect(),
            legacy,
        });
        let worker = shared.clone();
        let runner = Coordinator::new(
            move |req, job| worker.run(req, job).map_err(to_failure),
            cached,
        );
        Ok(Self { shared, runner })
    }
    pub fn refresh(
        &self,
        request: Request,
        cancel: &Cancel,
        progress: impl FnMut(Event<u32>),
    ) -> Result<Option<RunResult>, Failure> {
        self.runner.request(request, cancel, progress)
    }
    pub fn snapshot(&self, cancel: &Cancel) -> Result<Snapshot, Failure> {
        self.runner.verified_snapshot(
            cancel,
            |s| s.is_fresh(self.shared.source.now_ticks()),
            |_| {},
        )
    }
    pub fn ensure(&self, q: &CostumeRequest, cancel: &Cancel) -> Outcome<EnsureStatus> {
        let lookup = |code: &str| {
            self.snapshot(cancel)
                .map(|s| s.get(code).cloned())
                .map_err(|err| {
                    if matches!(err, Failure::Cancelled) {
                        TaskError::Cancelled
                    } else {
                        RetryError::Http(None, core::TransportError::General).into()
                    }
                })
        };
        let mut p = Port::new(&self.shared, cancel, Some(&lookup));
        index::ensure(&mut p, q)
    }
    pub fn packs(&self) -> &PackStore {
        &self.shared.packs
    }
    pub fn paths(&self) -> &ResourcePaths {
        &self.shared.paths
    }
}
impl<S: Source> Shared<S> {
    fn run(&self, request: Request, job: Job) -> Outcome<RunResult> {
        let cancel = job.cancellation();
        let stopped = || cancel.is_cancelled();
        check(&stopped)?;
        let now = self.source.now_ticks();
        let data = self.paths.data();
        job.message("checking version".into());
        let html = self.source.text("index.html", &stopped)?;
        let main = core::main_js_name(&html).ok_or_else(invalid)?.to_owned();
        let marker_path = data.join("official_resource_version.json");
        let marker = fs::read_to_string(&marker_path)
            .ok()
            .and_then(|v| serde_json::from_str::<serde_json::Value>(&v).ok())
            .and_then(|v| {
                Some(core::VersionMarker {
                    main: v["mainJsName"].as_str()?.into(),
                    manifest: v["manifestName"].as_str()?.into(),
                })
            });
        let name = if let Some(m) = core::cached_manifest(&main, marker.as_ref()) {
            m.to_owned()
        } else {
            let js = self.source.text(&main, &stopped)?;
            let m = core::resource_manifest_name(&js)
                .ok_or_else(invalid)?
                .to_owned();
            atomic_json(
                &marker_path,
                &json!({"schema":1,"mainJsName":main,"manifestName":m,"checkedUtc":utc_text(now)?}),
            )
            .map_err(io_error)?;
            m
        };
        let previous = if data.join("h5_costume_index.json").is_file()
            && data.join("costume_render_meta.json").is_file()
        {
            try_load_cache(&self.paths.snapshot_file())
        } else {
            None
        };
        let audit = fs::read_to_string(self.paths.state_file())
            .ok()
            .and_then(|t| audit_state_json(&t));
        let plan = core::catalog_plan(
            &name,
            previous.as_ref(),
            audit.as_ref(),
            now,
            request.automatic,
            request.mode.full_audit,
            request.mode.download,
        );
        let (snapshot, remote_count) = if plan == core::CatalogPlan::FetchNew {
            let manifest =
                Manifest::parse(&self.source.text(&format!("release/res/{name}"), &stopped)?);
            let hash = manifest
                .get("config/costumeConfig.json")
                .ok_or_else(invalid)?;
            let mut config = ConfigFiles {
                config: data.join("official_costume_config.json"),
                hash: data.join("official_costume_config_hash.txt"),
                fetch: |h: &str| {
                    self.source.text(
                        &format!("release/res/config/{h}_costumeConfig.json"),
                        &stopped,
                    )
                },
                cancelled: stopped,
            };
            let text = index::load_config(&mut config, hash)?;
            let array = parse_array(&text).ok_or_else(invalid)?;
            let mut names = NameFiles::new(
                data.join("official_name_cache.json"),
                |source: index::NameSource, h: &str| {
                    self.source.text(
                        &format!(
                            "release/res/config/{h}_{}",
                            source.logical().rsplit('/').next().unwrap()
                        ),
                        &stopped,
                    )
                },
                stopped,
            );
            let remote = index::load_names(&mut names, &manifest)?;
            let files = IndexFiles {
                index: data.join("h5_costume_index.json"),
                render: data.join("costume_render_meta.json"),
                remote_names: data.join("costume_names.json"),
                bundled_names: self.paths.source.join("data/costume_names.json"),
                user_names: data.join("costume_names.json"),
            };
            let catalog = build_catalog(&array, &manifest).ok_or_else(invalid)?;
            let merged = files.refresh(catalog, &name, &remote)?;
            let items = merged
                .index
                .get("items")
                .and_then(|v| v.as_array())
                .ok_or_else(invalid)?;
            let s = from_live_json(
                &name,
                &json!(items).to_string(),
                &merged.render.to_string(),
                &manifest,
                now,
            )
            .ok_or_else(invalid)?;
            (s, array.len() as u32)
        } else {
            let s = previous.ok_or_else(invalid)?.revalidated(now);
            let count = s.count() as u32;
            (s, count)
        };
        // The existing manifest adapter validates and writes the same persisted schema.
        let serialized =
            yeguo_resource_manifest_json::save_cache_json(&snapshot).ok_or_else(invalid)?;
        yeguo_resource_manifest_json::load_cache_json(&serialized).ok_or_else(invalid)?;
        save_cache(&self.paths.snapshot_file(), &snapshot).map_err(io_error)?;
        let snapshot = try_load_cache(&self.paths.snapshot_file()).ok_or_else(invalid)?;
        check(&stopped)?;
        job.publish_snapshot(snapshot.clone());
        job.message("snapshot ready".into());
        if plan == core::CatalogPlan::ReuseFullAudit {
            return Ok(RunResult::Reused(snapshot.count()));
        }
        if !request.mode.download && !request.mode.full_audit {
            return Ok(RunResult::Confirmed(snapshot.count()));
        }
        let mut executor = parallel::Parallel::new(self, &cancel);
        let mut state_files = StateFiles {
            state: self.paths.state_file(),
            failures: self
                .paths
                .last_error_file()
                .with_file_name("resource_failures.json"),
        };
        if request.mode.download {
            let result = core::run_bulk_with(&mut executor, snapshot.records())?;
            let state = SavedState::checked(
                name,
                now,
                remote_count,
                snapshot.count() as u32,
                AuditCounts::default(),
            )
            .updated(&result.counts, None);
            core::persist_bulk(&mut state_files, &result, &state).map_err(io_error)?;
            job.counts(result.counts.ready());
            Ok(RunResult::Updated(result))
        } else {
            let counts = executor.audit(snapshot.records())?;
            state_files
                .save_state(&SavedState::checked(
                    name,
                    now,
                    remote_count,
                    snapshot.count() as u32,
                    counts,
                ))
                .map_err(io_error)?;
            job.counts(counts.complete);
            Ok(RunResult::Audited(counts))
        }
    }
}
type Lookup<'a> = dyn Fn(&str) -> Outcome<Option<CostumeRecord>> + 'a;
struct Port<'a, S: Source> {
    shared: &'a Shared<S>,
    cancel: &'a Cancel,
    lookup: Option<&'a Lookup<'a>>,
    held: Option<MutexGuard<'a, ()>>,
    code: String,
    archive: Option<PathBuf>,
}
impl<'a, S: Source> Port<'a, S> {
    fn new(shared: &'a Shared<S>, cancel: &'a Cancel, lookup: Option<&'a Lookup<'a>>) -> Self {
        Self {
            shared,
            cancel,
            lookup,
            held: None,
            code: String::new(),
            archive: None,
        }
    }
    fn release(&mut self) {
        self.held = None;
        self.archive = None;
        self.code.clear()
    }
    fn lock(&mut self, code: &str) -> Outcome<()> {
        if self.held.is_some() && self.code.eq_ignore_ascii_case(code) {
            return Ok(());
        }
        self.release();
        self.shared.packs.pack_path(code).map_err(io_error)?;
        let mut hash = DefaultHasher::new();
        code.to_ascii_lowercase().hash(&mut hash);
        let gate = &self.shared.gates[hash.finish() as usize % self.shared.gates.len()];
        loop {
            if self.cancelled() {
                return Err(TaskError::Cancelled);
            }
            match gate.try_lock() {
                Ok(g) => {
                    self.held = Some(g);
                    self.code = code.into();
                    return Ok(());
                }
                Err(TryLockError::WouldBlock) => thread::sleep(Duration::from_millis(5)),
                Err(TryLockError::Poisoned(_)) => return Err(RetryError::LocalIo.into()),
            }
        }
    }
    fn folder(&self, code: &str) -> PathBuf {
        self.shared.paths.costume_cache().join(code)
    }
}
impl<S: Source> ItemPort for Port<'_, S> {
    fn cancelled(&self) -> bool {
        self.cancel.is_cancelled()
    }
    fn folder_exists(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.lock(&r.code)?;
        Ok(self.folder(&r.code).is_dir())
    }
    fn try_restore_legacy(&mut self, r: &CostumeRecord) -> Outcome<()> {
        self.lock(&r.code)?;
        for p in &self.shared.legacy {
            if try_restore_costume(p, &self.shared.paths.costume_cache(), &r.code) {
                break;
            }
        }
        Ok(())
    }
    fn is_packed(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.lock(&r.code)?;
        Ok(self.shared.packs.is_packed(&r.code))
    }
    fn find_archive(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.lock(&r.code)?;
        self.archive = self
            .shared
            .packs
            .find_costume_file(&r.code, "asset.zip", &self.shared.legacy)
            .map_err(io_error)?;
        Ok(self.archive.is_some())
    }
    fn inspect(&mut self, r: &CostumeRecord, found: bool, require: bool) -> Outcome<CacheStatus> {
        self.lock(&r.code)?;
        let folder = self.folder(&r.code);
        let mut p = FileCache {
            code: &r.code,
            portable_folder: &folder,
            archive: if found { self.archive.as_deref() } else { None },
            pack: &self.shared.packs,
        };
        inspect(r, &mut p, require).map_err(io_error)
    }
    fn repair_preview(&mut self, r: &CostumeRecord, found: bool) -> Outcome<bool> {
        self.lock(&r.code)?;
        if !found {
            return Ok(false);
        }
        let Some(archive) = &self.archive else {
            return Ok(false);
        };
        let _slot = self
            .shared
            .pools
            .enter_local(&|| self.cancel.is_cancelled())?;
        Ok(yeguo_h5_package::process_official_zip_to_dir(
            archive,
            &r.code,
            &r.part,
            &self.folder(&r.code),
            r.use_mask,
            None,
        )
        .is_ok())
    }
    fn has_catalog(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        Ok(fs::metadata(self.folder(&r.code).join("catalog.png")).is_ok_and(|m| m.len() > 0))
    }
    fn commit_repaired(&mut self, r: &CostumeRecord) -> Outcome<()> {
        self.lock(&r.code)?;
        let folder = self.folder(&r.code);
        fs::write(folder.join("source_hash.txt"), &r.hash).map_err(io_error)?;
        if !self
            .shared
            .packs
            .pack_directory(&r.code, &folder, true)
            .map_err(io_error)?
        {
            return Err(RetryError::LocalIo.into());
        }
        Ok(())
    }
    fn download(&mut self, r: &CostumeRecord, priority: bool) -> Outcome<()> {
        self.lock(&r.code)?;
        let transport = self.shared.source.asset(r, priority)?;
        let cancel = || self.cancel.is_cancelled();
        let mut adapter = Adapter::new(
            transport,
            &self.shared.pools,
            &self.shared.packs,
            &self.shared.paths.temp().join("OfficialDownloads"),
            &cancel,
        )
        .map_err(io_error)?;
        adapter.download(r, priority).map(|_| ())
    }
    fn wait_retry(&mut self, round: u8, min_ms: u64, max_ms: u64) -> Outcome<()> {
        self.release();
        self.shared
            .source
            .retry_wait(round, min_ms, max_ms, &|| self.cancel.is_cancelled())
    }
}
impl<S: Source> EnsurePort for Port<'_, S> {
    fn wait_pack_migration(&mut self) -> Outcome<()> {
        Ok(())
    } // completed against actual PackStore in Service::new
    fn ensure_paths(&mut self) -> Outcome<()> {
        self.shared.paths.ensure().map_err(io_error)
    }
    fn local_catalog_exists(&mut self, code: &str) -> Outcome<bool> {
        self.shared.packs.pack_path(code).map_err(io_error)?;
        Ok(self
            .shared
            .packs
            .asset_exists(&format!("ygcostume://{code}/catalog.png")))
    }
    fn local_archive_entry(&mut self, code: &str) -> Outcome<bool> {
        Ok(self.shared.packs.contains_entry(code, "asset.zip"))
    }
    fn verified_record(&mut self, code: &str) -> Outcome<Option<CostumeRecord>> {
        self.lookup.ok_or_else(invalid)?(code)
    }
    fn enter_costume(&mut self, code: &str) -> Outcome<()> {
        self.lock(code)
    }
    fn exit_costume(&mut self, _: &str) {
        self.release()
    }
}
/// Exact frozen C# scheduler limits. The bounded host uses these values;
/// transfer slots still use the real adaptive limiter and local admission.
pub fn original_worker_limits(logical_cpus: usize) -> (usize, usize, usize, usize, usize) {
    let local = logical_cpus
        .saturating_mul(4)
        .saturating_div(5)
        .clamp(8, 16);
    (24, local, 24 + local, 2, 3)
}

fn utc_text(ticks: i64) -> Outcome<String> {
    let t = ticks.checked_sub(621355968000000000).ok_or_else(invalid)?;
    chrono::DateTime::<chrono::Utc>::from_timestamp(
        t.div_euclid(10000000),
        (t.rem_euclid(10000000) * 100) as u32,
    )
    .map(|d| d.to_rfc3339())
    .ok_or_else(invalid)
}
