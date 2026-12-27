use serde_json::{Value, json};
use std::{
    cell::RefCell,
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_resource_index_core::*;
use yeguo_resource_index_json::*;
fn b(v: &Value, k: &str) -> bool {
    v[k].as_bool().unwrap_or(false)
}
fn s<'a>(v: &'a Value, k: &str) -> &'a str {
    v[k].as_str().unwrap_or("")
}
fn fail(v: &Value, at: &str) -> Outcome<()> {
    if s(v, "errorAt") == at {
        Err(error(s(v, "error")).into())
    } else {
        Ok(())
    }
}
fn error(e: &str) -> RetryError {
    match e {
        "t" | "timeout" => RetryError::Timeout,
        "l" => RetryError::LocalIo,
        "h" => RetryError::Http(None, TransportError::General),
        "d" | "json" => RetryError::InvalidData,
        _ => RetryError::Other,
    }
}
struct EnsureFixture<'a> {
    v: &'a Value,
    trace: Vec<String>,
    local: usize,
}
impl EnsureFixture<'_> {
    fn event(&mut self, at: &str) -> Outcome<()> {
        self.trace.push(at.into());
        fail(self.v, at)
    }
}
impl ItemPort for EnsureFixture<'_> {
    fn cancelled(&self) -> bool {
        false
    }
    fn folder_exists(&mut self, _: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.v, "folder"))
    }
    fn try_restore_legacy(&mut self, _: &CostumeRecord) -> Outcome<()> {
        self.event("restore")
    }
    fn is_packed(&mut self, _: &CostumeRecord) -> Outcome<bool> {
        self.event("packed")?;
        Ok(b(self.v, "packed"))
    }
    fn find_archive(&mut self, _: &CostumeRecord) -> Outcome<bool> {
        self.event("find")?;
        Ok(b(self.v, "archive"))
    }
    fn inspect(&mut self, _: &CostumeRecord, _: bool, require: bool) -> Outcome<CacheStatus> {
        self.trace.push(format!("inspect:{require}"));
        fail(self.v, "inspect")?;
        Ok(match s(self.v, "status") {
            "Complete" => CacheStatus::Complete,
            "MissingArchive" => CacheStatus::MissingArchive,
            "OutdatedArchive" => CacheStatus::OutdatedArchive,
            "MissingPreview" => CacheStatus::MissingPreview,
            "NoOnlineResource" => CacheStatus::NoOnlineResource,
            "PlayerOverride" => CacheStatus::PlayerOverride,
            _ => unreachable!(),
        })
    }
    fn repair_preview(&mut self, _: &CostumeRecord, _: bool) -> Outcome<bool> {
        self.event("repair")?;
        Ok(b(self.v, "repair"))
    }
    fn has_catalog(&mut self, _: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.v, "catalog"))
    }
    fn commit_repaired(&mut self, _: &CostumeRecord) -> Outcome<()> {
        self.event("pack")
    }
    fn download(&mut self, _: &CostumeRecord, priority: bool) -> Outcome<()> {
        self.trace.push(format!("download:{priority}"));
        fail(self.v, "download")
    }
    fn wait_retry(&mut self, _: u8, _: u64, _: u64) -> Outcome<()> {
        unreachable!()
    }
}
impl EnsurePort for EnsureFixture<'_> {
    fn wait_pack_migration(&mut self) -> Outcome<()> {
        self.event("wait_migration")
    }
    fn ensure_paths(&mut self) -> Outcome<()> {
        self.event("ensure_paths")
    }
    fn local_catalog_exists(&mut self, _: &str) -> Outcome<bool> {
        self.event("local")?;
        let a = self.v["local"].as_array().unwrap();
        let result = a[self.local.min(a.len() - 1)].as_bool().unwrap();
        self.local += 1;
        Ok(result)
    }
    fn local_archive_entry(&mut self, _: &str) -> Outcome<bool> {
        self.event("archive_entry")?;
        Ok(b(self.v, "archiveEntry"))
    }
    fn verified_record(&mut self, code: &str) -> Outcome<Option<CostumeRecord>> {
        self.event("verify")?;
        Ok(b(self.v, "record").then(|| CostumeRecord {
            code: code.into(),
            part: s(self.v, "part").into(),
            url: if b(self.v, "downloadable") {
                "fixture".into()
            } else {
                String::new()
            },
            hash: if b(self.v, "downloadable") {
                "a".repeat(32)
            } else {
                String::new()
            },
            use_mask: false,
        }))
    }
    fn enter_costume(&mut self, code: &str) -> Outcome<()> {
        self.event(&format!("{code}:enter"))
    }
    fn exit_costume(&mut self, code: &str) {
        self.trace.push(format!("{code}:exit"))
    }
}
fn ensure_op(v: &Value) -> Value {
    let req = CostumeRequest {
        sex: v["sex"].as_i64().unwrap() as i32,
        part: s(v, "part").into(),
        serial: v["serial"].as_i64().unwrap() as i32,
        require_archive: b(v, "require"),
    };
    let mut p = EnsureFixture {
        v,
        trace: vec![],
        local: 0,
    };
    let r = ensure(&mut p, &req).unwrap();
    let tag = match r {
        EnsureStatus::OfflineVerification(_) => "OfflineVerification".into(),
        EnsureStatus::DownloadFailed(_) => "DownloadFailed".into(),
        _ => format!("{r:?}"),
    };
    json!([tag, r.succeeded(), p.trace])
}
struct MigrationFixture<'a> {
    v: &'a Value,
    trace: Vec<String>,
    marker: bool,
}
impl MigrationFixture<'_> {
    fn item(&self, r: &CostumeRecord) -> &Value {
        self.v["records"]
            .as_array()
            .unwrap()
            .iter()
            .find(|v| s(v, "code") == r.code)
            .unwrap()
    }
}
impl MigrationPort for MigrationFixture<'_> {
    fn cancelled(&self) -> bool {
        false
    }
    fn migration_marker_exists(&mut self) -> Outcome<bool> {
        Ok(self.marker)
    }
    fn enter_migration(&mut self) -> Outcome<()> {
        self.trace.push("migration:enter".into());
        if b(self.v, "markerAfterGate") {
            self.marker = true
        }
        Ok(())
    }
    fn exit_migration(&mut self) {
        self.trace.push("migration:exit".into())
    }
    fn write_migration_marker(&mut self) -> Outcome<()> {
        self.marker = true;
        Ok(())
    }
    fn ensure_paths(&mut self) -> Outcome<()> {
        self.trace.push("ensure_paths".into());
        Ok(())
    }
    fn folder_exists(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.item(r), "folder"))
    }
    fn enter_costume(&mut self, r: &CostumeRecord) -> Outcome<()> {
        self.trace.push(format!("{}:enter", r.code));
        Ok(())
    }
    fn exit_costume(&mut self, r: &CostumeRecord) {
        self.trace.push(format!("{}:exit", r.code))
    }
    fn player_override(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.item(r), "override"))
    }
    fn zip_exists(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.item(r), "zip"))
    }
    fn needs_animation_repair(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.trace.push(format!("{}:needs", r.code));
        let q = self.item(r);
        if !s(q, "error").is_empty() {
            return Err(error(s(q, "error")).into());
        }
        Ok(b(q, "needs"))
    }
    fn repair(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        self.trace.push(format!("{}:repair", r.code));
        Ok(b(self.item(r), "repair"))
    }
    fn catalog_nonempty(&mut self, r: &CostumeRecord) -> Outcome<bool> {
        Ok(b(self.item(r), "catalog"))
    }
}
fn migration_op(v: &Value) -> Value {
    let records = v["records"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| CostumeRecord {
            code: s(v, "code").into(),
            part: "hair".into(),
            hash: "a".repeat(32),
            url: "fixture".into(),
            use_mask: false,
        })
        .collect::<Vec<_>>();
    let mut p = MigrationFixture {
        v,
        trace: vec![],
        marker: b(v, "marker"),
    };
    let r = migrate_previews(&mut p, b(v, "snapshot").then_some(records.as_slice())).unwrap();
    json!([r.repaired, p.marker, p.trace])
}

fn write_json(path: &Path, v: &Value) {
    if !v.is_null() {
        fs::write(path, v.to_string()).unwrap()
    }
}
fn read_json(path: &Path) -> Value {
    fs::read_to_string(path)
        .ok()
        .map(|v| serde_json::from_str::<Value>(&v).unwrap())
        .unwrap_or(Value::Null)
}
fn build_op(v: &Value, dir: &Path) -> Value {
    let index = dir.join("index.json");
    let bundled = dir.join("bundled.json");
    let user = dir.join("names.json");
    let render = dir.join("render.json");
    if !v["prior"].is_null() {
        write_json(&index, &json!({"items":v["prior"]}))
    }
    write_json(&bundled, &v["bundled"]);
    write_json(&user, &v["user"]);
    let files = IndexFiles {
        index: index.clone(),
        render: render.clone(),
        remote_names: user.clone(),
        bundled_names: bundled,
        user_names: user.clone(),
    };
    let catalog = build_catalog(
        v["config"].as_array().unwrap(),
        &Manifest::parse(s(v, "manifestText")),
    )
    .unwrap();
    let remote: Names = serde_json::from_value(v["remote"].clone()).unwrap();
    files
        .refresh(catalog, s(v, "manifestName"), &remote)
        .unwrap();
    json!([read_json(&index), read_json(&render), read_json(&user)])
}
fn response(r: &Value) -> Outcome<String> {
    if !s(r, "error").is_empty() {
        Err(error(s(r, "error")).into())
    } else {
        Ok(s(r, "body").trim_start_matches('\u{feff}').into())
    }
}
fn names_op(v: &Value, dir: &Path) -> Value {
    let path = dir.join("official_name_cache.json");
    write_json(&path, &v["cache"]);
    let trace = RefCell::new(vec![]);
    let mut p = NameFiles::new(
        path.clone(),
        |source: NameSource, _hash: &str| {
            let name = if source == NameSource::Prop {
                "prop"
            } else {
                "item"
            };
            trace.borrow_mut().push(name.to_owned());
            response(&v["responses"][name])
        },
        || false,
    );
    let n = load_names(&mut p, &Manifest::parse(s(v, "manifestText"))).unwrap();
    json!([n, read_json(&path), trace.into_inner()])
}
fn config_op(v: &Value, dir: &Path) -> Value {
    let cp = dir.join("official_costume_config.json");
    let hp = dir.join("official_costume_config_hash.txt");
    for (path, key) in [(&cp, "oldConfig"), (&hp, "oldHash")] {
        if let Some(text) = v[key].as_str() {
            fs::write(path, text).unwrap()
        }
    }
    let trace = RefCell::new(vec![]);
    let mut p = ConfigFiles {
        config: cp.clone(),
        hash: hp.clone(),
        fetch: |_hash: &str| {
            trace.borrow_mut().push("config");
            response(&v["response"])
        },
        cancelled: || false,
    };
    let result = load_config(&mut p, s(v, "hash"));
    let (e, text) = match result {
        Ok(text) => (None, Some(text)),
        Err(TaskError::Failed(e)) => (
            Some(match e {
                RetryError::InvalidData => "invalid_data",
                RetryError::Http(..) => "transport",
                RetryError::Timeout => "timeout",
                RetryError::LocalIo => "local_io",
                _ => "other",
            }),
            None,
        ),
        Err(TaskError::Cancelled) => (Some("cancelled"), None),
    };
    json!([
        e,
        text,
        fs::read_to_string(cp).ok(),
        fs::read_to_string(hp).ok(),
        trace.into_inner()
    ])
}
fn main() {
    let base = PathBuf::from(std::env::args().nth(1).unwrap());
    fs::create_dir_all(&base).unwrap();
    for (i, l) in io::stdin().lock().lines().enumerate() {
        let v: Value = serde_json::from_str(&l.unwrap()).unwrap();
        let dir = base.join((i + 1).to_string());
        fs::create_dir_all(&dir).unwrap();
        let r = match s(&v, "op") {
            "ensure" => ensure_op(&v),
            "migration" => migration_op(&v),
            "build" => build_op(&v, &dir),
            "names" => names_op(&v, &dir),
            "config" => config_op(&v, &dir),
            "parse" => json!(parse_official_names(v["data"].as_array().unwrap())),
            _ => unreachable!(),
        };
        println!("{r}");
    }
}
