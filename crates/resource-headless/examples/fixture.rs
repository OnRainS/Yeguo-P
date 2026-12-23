use serde_json::json;
use std::{
    collections::BTreeMap,
    env, fs,
    io::{self, Read},
    path::{Path, PathBuf},
    sync::{Arc, Mutex},
};
use yeguo_import_fs::paths::ResourcePaths;
use yeguo_resource_headless::{RunResult, Service, Source, original_worker_limits};
use yeguo_resource_index_core::{CostumeRequest, EnsureStatus};
use yeguo_resource_transfer_host::Transport;
use yeguo_resource_update_core::{CostumeRecord, Headers, Outcome, RetryError, RunMode, TaskError};
use yeguo_resource_update_host::{Cancel, Request};
#[derive(Default)]
struct Trace {
    meta: BTreeMap<String, u32>,
    attempts: BTreeMap<String, u32>,
    priority: Vec<String>,
    retry: Vec<(u8, u64, u64)>,
    active: usize,
    peak: usize,
}
struct Fixture {
    root: PathBuf,
    trace: Arc<Mutex<Trace>>,
}
fn ioerr(_: io::Error) -> TaskError {
    RetryError::LocalIo.into()
}
fn safe(root: &Path, rel: &str) -> Outcome<PathBuf> {
    let p = Path::new(rel);
    if p.components()
        .any(|c| !matches!(c, std::path::Component::Normal(_)))
    {
        return Err(RetryError::InvalidData.into());
    }
    Ok(root.join(p))
}
struct Asset {
    path: PathBuf,
    status: u16,
    stream: Option<fs::File>,
    trace: Arc<Mutex<Trace>>,
    opened: bool,
}
impl Transport for Asset {
    fn open(&mut self, _: &CostumeRecord, _: u64, cancel: &dyn Fn() -> bool) -> Outcome<Headers> {
        if cancel() {
            return Err(TaskError::Cancelled);
        }
        {
            let mut t = self.trace.lock().unwrap();
            t.active += 1;
            t.peak = t.peak.max(t.active);
            self.opened = true;
        }
        std::thread::sleep(std::time::Duration::from_millis(90));
        if cancel() {
            return Err(TaskError::Cancelled);
        }
        if self.status != 200 {
            return Ok(Headers {
                status: self.status,
                content_length: Some(0),
                retry_after_ms: None,
            });
        }
        let f = fs::File::open(&self.path).map_err(ioerr)?;
        let len = f.metadata().map_err(ioerr)?.len();
        self.stream = Some(f);
        Ok(Headers {
            status: 200,
            content_length: Some(len),
            retry_after_ms: None,
        })
    }
    fn read(&mut self, b: &mut [u8], cancel: &dyn Fn() -> bool) -> Outcome<usize> {
        if cancel() {
            return Err(TaskError::Cancelled);
        }
        self.stream.as_mut().unwrap().read(b).map_err(ioerr)
    }
    fn close(&mut self) {
        self.stream = None;
        if self.opened {
            self.opened = false;
            self.trace.lock().unwrap().active -= 1;
        }
    }
}
impl Source for Fixture {
    type Asset = Asset;
    fn text(&self, path: &str, cancel: &dyn Fn() -> bool) -> Outcome<String> {
        if cancel() {
            return Err(TaskError::Cancelled);
        }
        *self
            .trace
            .lock()
            .unwrap()
            .meta
            .entry(path.into())
            .or_default() += 1;
        fs::read_to_string(safe(&self.root, path)?).map_err(ioerr)
    }
    fn asset(&self, r: &CostumeRecord, priority: bool) -> Outcome<Asset> {
        let mut trace = self.trace.lock().unwrap();
        let n = trace.attempts.entry(r.code.clone()).or_default();
        *n += 1;
        let current = *n;
        if priority {
            trace.priority.push(r.code.clone())
        }
        let path = r
            .url
            .strip_prefix("https://web.picatown.com/")
            .ok_or(RetryError::InvalidData)?;
        let status = if r.code == "m_hair002" && current == 1 {
            500
        } else if r.code == "m_hair006" {
            404
        } else {
            200
        };
        Ok(Asset {
            path: safe(&self.root, path)?,
            status,
            stream: None,
            trace: self.trace.clone(),
            opened: false,
        })
    }
    fn now_ticks(&self) -> i64 {
        638_000_000_000_000_000
    }
    fn retry_wait(&self, round: u8, min: u64, max: u64, cancel: &dyn Fn() -> bool) -> Outcome<()> {
        if cancel() {
            return Err(TaskError::Cancelled);
        }
        self.trace.lock().unwrap().retry.push((round, min, max));
        Ok(())
    }
}
fn q(n: i32, require_archive: bool) -> CostumeRequest {
    CostumeRequest {
        sex: 1,
        part: "hair".into(),
        serial: n,
        require_archive,
    }
}
fn req(download: bool, full_audit: bool) -> Request {
    Request {
        mode: RunMode {
            download,
            full_audit,
        },
        automatic: false,
        observe_only: false,
    }
}
fn main() -> io::Result<()> {
    let a = env::args().skip(1).collect::<Vec<_>>();
    let source = PathBuf::from(&a[0]);
    let user = PathBuf::from(&a[1]);
    let trace = Arc::new(Mutex::new(Trace::default()));
    let paths = ResourcePaths::new(
        user.join("Resources"),
        user.clone(),
        source.clone(),
        user.join("Application"),
    );
    let svc = Service::new(
        paths,
        Fixture {
            root: source.clone(),
            trace: trace.clone(),
        },
        vec![],
    )?;
    let cancel = Cancel::default();
    let audit = svc
        .refresh(req(false, true), &cancel, |_| {})
        .unwrap()
        .unwrap();
    let RunResult::Audited(audit) = audit else {
        panic!("unexpected initial audit")
    };
    assert_eq!(audit.missing, 5);
    assert_eq!(audit.unavailable, 1);
    assert_eq!(audit.failed, 0);
    let snapshot = svc.snapshot(&cancel).unwrap();
    assert_eq!(snapshot.count(), 6);
    let first = svc.ensure(&q(1, false), &cancel).unwrap();
    assert_eq!(first, EnsureStatus::OfficialRestored);
    let local = svc.ensure(&q(1, false), &cancel).unwrap();
    assert_eq!(local, EnsureStatus::Local);
    let record = snapshot.get("m_hair001").unwrap();
    assert!(
        svc.packs()
            .remove_entry(&record.code, "asset.zip", Some(&record.hash))?
    );
    let pruned = svc.ensure(&q(1, false), &cancel).unwrap();
    assert_eq!(pruned, EnsureStatus::Local);
    let required = svc.ensure(&q(1, true), &cancel).unwrap();
    assert_eq!(required, EnsureStatus::OfficialRestored);
    assert!(svc.packs().contains_entry(&record.code, "asset.zip"));
    let r = snapshot.get("m_hair003").unwrap();
    let folder = svc.paths().costume_cache().join(&r.code);
    fs::create_dir_all(&folder)?;
    let path = safe(
        &source,
        r.url.strip_prefix("https://web.picatown.com/").unwrap(),
    )
    .unwrap();
    fs::copy(path, folder.join("asset.zip"))?;
    let repaired = svc.ensure(&q(3, false), &cancel).unwrap();
    assert_eq!(repaired, EnsureStatus::PreviewRepaired);
    let folder = svc.paths().costume_cache().join("m_hair004");
    fs::create_dir_all(&folder)?;
    fs::write(folder.join("player_override.flag"), "fixture")?;
    let overridden = svc.ensure(&q(4, true), &cancel).unwrap();
    assert_eq!(overridden, EnsureStatus::PlayerOverride);
    let unavailable = svc.ensure(&q(5, true), &cancel).unwrap();
    assert_eq!(unavailable, EnsureStatus::NoOfficialResource);
    let result = svc
        .refresh(req(true, true), &cancel, |_| {})
        .unwrap()
        .unwrap();
    let RunResult::Updated(result) = result else {
        panic!("not bulk update")
    };
    assert_eq!(result.counts.downloaded, 1);
    assert_eq!(result.counts.skipped, 3);
    assert_eq!(result.counts.unavailable, 1);
    assert_eq!(result.counts.failed, 1);
    assert_eq!(result.counts.retry_attempts, 1);
    assert_eq!(result.counts.recovered, 1);
    assert_eq!(result.failures.len(), 1);
    assert_eq!(result.failures[0].code, "m_hair006");
    assert_eq!(result.failures[0].failure.status, Some(404));
    assert!(svc.packs().override_exists("m_hair004"));
    assert!(svc.packs().is_packed("m_hair002"));
    for code in ["m_hair001", "m_hair002", "m_hair003"] {
        let r = snapshot.get(code).unwrap();
        let file = safe(
            &source,
            r.url.strip_prefix("https://web.picatown.com/").unwrap(),
        )
        .unwrap();
        assert_eq!(
            svc.packs().read_entry(code, "asset.zip")?.unwrap(),
            fs::read(file)?
        );
    }
    let state =
        serde_json::from_str::<serde_json::Value>(&fs::read_to_string(svc.paths().state_file())?)?;
    assert_eq!(state["retryAttempts"], 1);
    assert_eq!(state["recovered"], 1);
    assert_eq!(state["failed"], 1);
    let failed = serde_json::from_str::<serde_json::Value>(&fs::read_to_string(
        svc.paths().root.join("resource_failures.json"),
    )?)?;
    assert_eq!(failed["failures"][0]["code"], "m_hair006");
    assert_eq!(
        svc.refresh(req(false, false), &cancel, |_| {}).unwrap(),
        Some(RunResult::Confirmed(6))
    );
    let index = serde_json::from_str::<serde_json::Value>(&fs::read_to_string(
        svc.paths().data().join("h5_costume_index.json"),
    )?)?;
    assert_eq!(index["items"][0]["name"], "Fixture hair 1");
    let t = trace.lock().unwrap();
    assert_eq!(t.meta["Main_123.js"], 1);
    assert_eq!(t.priority, ["m_hair001", "m_hair001"]);
    assert_eq!(t.attempts["m_hair002"], 2);
    assert_eq!(t.attempts["m_hair006"], 1);
    assert_eq!(t.active, 0);
    assert!(t.peak >= 2);
    let retry = t.retry[0];
    assert_eq!(retry, (1, 10000, 20000));
    assert_eq!(original_worker_limits(20), (24, 16, 40, 2, 3));
    println!(
        "{}",
        json!({"snapshot":snapshot.count(),"audit_missing":audit.missing,"audit_unavailable":audit.unavailable,"ensure":["official","local","pruned-local","required-redownload","local-repair","override","unavailable"],"bulk":{"downloaded":result.counts.downloaded,"skipped":result.counts.skipped,"unavailable":result.counts.unavailable,"failed":result.counts.failed,"recovered":result.counts.recovered,"retry":result.counts.retry_attempts},"attempts":t.attempts,"priority":t.priority,"retry_delay":t.retry,"metadata_reads":t.meta,"worker_limits":original_worker_limits(20),"packed_archives_verified":3,"state_persisted":true,"actual_peak_network_overlap":t.peak})
    );
    Ok(())
}
