use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_resource_update_core::*;
use yeguo_resource_update_io::*;
fn b(v: &Value, k: &str) -> bool {
    v[k].as_bool().unwrap_or(false)
}
fn error(e: &str) -> RetryError {
    match e {
        "t" => RetryError::Timeout,
        "i" => RetryError::Integrity,
        "l" => RetryError::LocalIo,
        "d" => RetryError::InvalidData,
        "h" => RetryError::Http(None, TransportError::General),
        "o" => RetryError::Other,
        _ => RetryError::Http(Some(e[1..].parse().unwrap()), TransportError::General),
    }
}
fn fail(v: &Value, at: &str) -> Outcome<()> {
    if v["errorAt"].as_str() == Some(at) {
        Err(error(v["error"].as_str().unwrap()).into())
    } else {
        Ok(())
    }
}
fn label(e: RetryError) -> String {
    let f = classify(e);
    format!(
        "{}:{}",
        f.kind,
        f.status.map_or("-".into(), |s| s.to_string())
    )
}
fn record(code: String, downloadable: bool) -> CostumeRecord {
    CostumeRecord {
        code,
        part: "hair".into(),
        hash: if downloadable {
            "a".repeat(32)
        } else {
            String::new()
        },
        url: if downloadable {
            "fixture".into()
        } else {
            String::new()
        },
        use_mask: false,
    }
}
struct Fixture {
    plans: BTreeMap<String, Vec<Value>>,
    index: BTreeMap<String, usize>,
    trace: BTreeMap<String, Vec<String>>,
    waits: Vec<u8>,
}
impl Fixture {
    fn start(&mut self, r: &CostumeRecord) {
        let n = self.index.entry(r.code.clone()).or_default();
        *n += 1;
    }
    fn a(&self, r: &CostumeRecord) -> &Value {
        let a = &self.plans[&r.code];
        &a[(self.index[&r.code] - 1).min(a.len() - 1)]
    }
    fn event(&mut self, r: &CostumeRecord, at: &str) -> Outcome<()> {
        self.trace
            .entry(r.code.clone())
            .or_default()
            .push(format!("{}:{at}", r.code));
        fail(self.a(r), at)
    }
}
impl ItemPort for Fixture {
    fn cancelled(&self) -> bool {
        false
    }
    fn folder_exists(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.start(r);
        Ok(b(self.a(r), "folder"))
    }
    fn try_restore_legacy(&mut self, r: &CostumeRecord) -> Outcome<()> {
        self.event(r, "restore")
    }
    fn is_packed(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        if !r.downloadable() {
            self.start(r)
        }
        self.event(r, "packed")?;
        Ok(b(self.a(r), "packed"))
    }
    fn find_archive(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.event(r, "find")?;
        Ok(b(self.a(r), "archive"))
    }
    fn inspect(&mut self, r: &CostumeRecord, _: bool, _: bool) -> Outcome<CacheStatus> {
        self.event(r, "inspect")?;
        Ok(match self.a(r)["status"].as_str().unwrap() {
            "Complete" => CacheStatus::Complete,
            "MissingArchive" => CacheStatus::MissingArchive,
            "OutdatedArchive" => CacheStatus::OutdatedArchive,
            "MissingPreview" => CacheStatus::MissingPreview,
            "NoOnlineResource" => CacheStatus::NoOnlineResource,
            "PlayerOverride" => CacheStatus::PlayerOverride,
            _ => unreachable!(),
        })
    }
    fn repair_preview(&mut self, r: &CostumeRecord, _: bool) -> Outcome<bool> {
        self.event(r, "repair")?;
        Ok(b(self.a(r), "repair"))
    }
    fn has_catalog(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.a(r), "catalog"))
    }
    fn commit_repaired(&mut self, r: &CostumeRecord) -> Outcome<()> {
        self.event(r, "pack")
    }
    fn download(&mut self, r: &CostumeRecord, _: bool) -> Outcome<()> {
        self.event(r, "download")
    }
    fn wait_retry(&mut self, round: u8, _: u64, _: u64) -> Outcome<()> {
        self.waits.push(round);
        Ok(())
    }
}
fn bulk(q: &Value) -> Value {
    let input = q["items"].as_array().unwrap();
    let records = input
        .iter()
        .map(|v| record(v["code"].as_str().unwrap().into(), b(v, "downloadable")))
        .collect::<Vec<_>>();
    let mut f = Fixture {
        plans: input
            .iter()
            .map(|v| {
                (
                    v["code"].as_str().unwrap().into(),
                    v["attempts"].as_array().unwrap().clone(),
                )
            })
            .collect(),
        index: BTreeMap::new(),
        trace: BTreeMap::new(),
        waits: vec![],
    };
    let result = run_bulk(&mut f, &records).unwrap();
    let c = result.counts;
    json!([
        [
            c.downloaded,
            c.updated,
            c.skipped,
            c.unavailable,
            c.repaired,
            c.failed,
            c.retry_attempts,
            c.recovered
        ],
        result
            .failures
            .iter()
            .map(|f| json!([
                f.code,
                f.failure.kind,
                f.failure.status,
                f.failure.retryable,
                f.attempts
            ]))
            .collect::<Vec<_>>(),
        f.trace,
        f.waits
    ])
}
struct TransferFixture<'a> {
    v: &'a Value,
    remaining: u64,
    spool: Spool,
    events: Vec<String>,
}
impl TransferFixture<'_> {
    fn event(&mut self, s: &str) {
        self.events.push(s.into())
    }
}
impl TransferPort for TransferFixture<'_> {
    fn cancelled(&self) -> bool {
        false
    }
    fn admit_network(&mut self, priority: bool) -> Outcome<()> {
        self.event(&format!("admit:{priority}"));
        Ok(())
    }
    fn begin_response(&mut self, _: &CostumeRecord, deadline: u64) -> Outcome<Headers> {
        assert_eq!(deadline, 90000);
        self.event("begin");
        fail(self.v, "begin")?;
        Ok(Headers {
            status: self.v["http"].as_u64().unwrap() as u16,
            content_length: self.v["length"].as_u64(),
            retry_after_ms: self.v["retryAfter"].as_u64(),
        })
    }
    fn read_response(&mut self, buffer: &mut [u8]) -> Outcome<usize> {
        fail(self.v, "read")?;
        if self.v["errorAt"].as_str() == Some("timeout") {
            return Err(TaskError::Cancelled);
        }
        let n = self.remaining.min(buffer.len() as u64) as usize;
        buffer[..n].fill(b'x');
        self.remaining -= n as u64;
        Ok(n)
    }
    fn spill(&mut self) -> Outcome<()> {
        self.spool.spill().map_err(|_| RetryError::LocalIo.into())
    }
    fn append(&mut self, d: &[u8]) -> Outcome<()> {
        self.spool.append(d).map_err(|_| RetryError::LocalIo.into())
    }
    fn flush(&mut self) -> Outcome<()> {
        self.spool.flush().map_err(|_| RetryError::LocalIo.into())
    }
    fn release_network(&mut self) {
        self.event("release_network")
    }
    fn report_throttle(&mut self, wait: u64) {
        self.event(&format!("throttle:{wait}"))
    }
    fn report_network_failure(&mut self, e: RetryError) {
        self.event(&format!("network_failure:{}", label(e)))
    }
    fn report_network_success(&mut self) {
        self.event("network_success")
    }
    fn md5(&mut self) -> Outcome<String> {
        self.spool.md5().map_err(|_| RetryError::LocalIo.into())
    }
    fn admit_local(&mut self) -> Outcome<()> {
        self.event("admit_local");
        Ok(())
    }
    fn preview(&mut self, _: &CostumeRecord) -> Outcome<Preview> {
        self.event("preview");
        fail(self.v, "preview")?;
        Ok(Preview {
            success: b(self.v, "preview"),
            catalog: b(self.v, "catalog"),
        })
    }
    fn commit(&mut self, _: &CostumeRecord) -> Outcome<()> {
        self.event("commit");
        fail(self.v, "commit")
    }
    fn release_local(&mut self) {
        self.event("release_local")
    }
    fn cleanup(&mut self) {
        self.spool.cleanup()
    }
}
fn download(q: &Value, dir: &Path) -> Value {
    let mut r = record("m_hair001".into(), true);
    r.hash = q["hash"].as_str().unwrap().into();
    let mut f = TransferFixture {
        v: q,
        remaining: q["size"].as_u64().unwrap(),
        spool: Spool::new(dir),
        events: vec![],
    };
    let err = transfer(&mut f, &r, b(q, "priority"))
        .err()
        .map(|e| match e {
            TaskError::Failed(e) => label(e),
            TaskError::Cancelled => "cancelled".into(),
        });
    let files = fs::read_dir(dir).unwrap().count();
    json!([err, f.events, files])
}
fn main() {
    let base = PathBuf::from(std::env::args().nth(1).unwrap());
    fs::create_dir_all(&base).unwrap();
    for (i, l) in io::stdin().lock().lines().enumerate() {
        let q: Value = serde_json::from_str(&l.unwrap()).unwrap();
        let dir = base.join((i + 1).to_string());
        fs::create_dir_all(&dir).unwrap();
        let result = if q["op"] == "bulk" {
            bulk(&q)
        } else {
            download(&q, &dir)
        };
        println!("{result}");
    }
}
