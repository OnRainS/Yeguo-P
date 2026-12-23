use serde_json::{Value, json};
use std::{
    fs,
    io::{self, BufRead, Read},
    path::{Path, PathBuf},
};
use yeguo_resource_manifest_core::*;
use yeguo_resource_manifest_json::*;
struct FixturePack(PathBuf);
impl PackLookup for FixturePack {
    fn is_packed(&self, _: &str) -> io::Result<bool> {
        Ok(self.0.is_dir())
    }
    fn contains(&self, _: &str, name: &str) -> io::Result<bool> {
        Ok(self.0.join(name).is_file())
    }
    fn open(&self, _: &str, name: &str) -> io::Result<Option<Box<dyn Read>>> {
        let p = self.0.join(name);
        if p.is_file() {
            Ok(Some(Box::new(fs::File::open(p)?)))
        } else {
            Ok(None)
        }
    }
}
fn rec(r: &CostumeRecord) -> Value {
    json!([r.code, r.part, r.url, r.hash, r.use_mask, r.downloadable()])
}
fn snap(s: Option<Snapshot>, q: &Value) -> Value {
    if let Some(s) = s {
        json!([
            s.manifest_name,
            s.verified_ticks,
            s.records().iter().map(rec).collect::<Vec<_>>(),
            s.can_download(q["query"].as_str().unwrap_or("M_HAIR001")),
            s.is_fresh(q["now"].as_i64().unwrap_or(s.verified_ticks))
        ])
    } else {
        Value::Null
    }
}
fn files(q: &Value, p: &Path) {
    if let Some(map) = q.as_object() {
        fs::create_dir_all(p).unwrap();
        for (k, v) in map {
            fs::write(p.join(k), v.as_str().unwrap()).unwrap();
        }
    }
}
fn run(q: &Value, dir: &Path) -> Value {
    let path = dir.join("cache.json");
    match q["op"].as_str().unwrap() {
        "manifest" => json!(
            Manifest::parse(q["text"].as_str().unwrap())
                .entries()
                .collect::<Vec<_>>()
        ),
        "live" => snap(
            from_live_json(
                q["name"].as_str().unwrap(),
                &q["items"].to_string(),
                &q["render"].to_string(),
                &Manifest::parse(q["manifest"].as_str().unwrap()),
                q["ticks"].as_i64().unwrap(),
            ),
            q,
        ),
        "cache" => {
            fs::write(&path, q["data"].to_string()).unwrap();
            let s = try_load_cache(&path);
            if let Some(s) = s {
                save_cache(&path, &s).unwrap();
                snap(try_load_cache(&path), q)
            } else {
                Value::Null
            }
        }
        "plan" => {
            let Some(p) = load_cache_json(&q["previous"].to_string()) else {
                return Value::Null;
            };
            let Some(n) = load_cache_json(&q["current"].to_string()) else {
                return Value::Null;
            };
            let s = audit_state_json(&q["state"].to_string()).unwrap();
            let now = q["now"].as_i64().unwrap();
            let download = q["download"].as_bool().unwrap();
            json!([
                can_reuse_full_audit(&p, &s, download, now),
                incremental_audit(&p, &n, &s, download, now, FULL_AUDIT_INTERVAL_TICKS)
                    .map(|v| v.into_iter().map(rec).collect::<Vec<_>>())
            ])
        }
        "inspect" => {
            let r = &q["record"];
            let r = CostumeRecord {
                code: r["Code"].as_str().unwrap().into(),
                part: r["Part"].as_str().unwrap().into(),
                url: r["Url"].as_str().unwrap().into(),
                hash: r["Hash"].as_str().unwrap().into(),
                use_mask: r["UseMask"].as_bool().unwrap(),
            };
            let portable = dir.join("portable");
            let loose = dir.join("loose");
            fs::create_dir_all(&portable).unwrap();
            fs::create_dir_all(&loose).unwrap();
            let packed = dir.join("packed");
            files(&q["packed"], &packed);
            files(&q["portable"], &portable);
            files(&q["loose"], &loose);
            let pack = FixturePack(packed);
            let archive = loose.join("asset.zip");
            let mut p = FileCache {
                code: &r.code,
                portable_folder: &portable,
                archive: q["hasArchive"]
                    .as_bool()
                    .unwrap()
                    .then_some(archive.as_path()),
                pack: &pack,
            };
            let result = inspect(&r, &mut p, q["require"].as_bool().unwrap()).unwrap();
            json!([
                format!("{result:?}"),
                fs::read_to_string(loose.join("source_hash.txt")).ok()
            ])
        }
        _ => unreachable!(),
    }
}
fn main() {
    let base = PathBuf::from(std::env::args().nth(1).unwrap());
    fs::create_dir_all(&base).unwrap();
    for (i, line) in io::stdin().lock().lines().enumerate() {
        let line = line.unwrap();
        let dir = base.join((i + 1).to_string());
        fs::create_dir_all(&dir).unwrap();
        let q: Value = serde_json::from_str(&line).unwrap();
        println!("{}", run(&q, &dir));
    }
}
