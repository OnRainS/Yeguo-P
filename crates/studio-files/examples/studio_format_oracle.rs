use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::PathBuf,
};
use yeguo_studio_files as lib;
fn operation(dir: &std::path::Path, v: &Value) -> Option<Value> {
    let name = v["id"].as_str()?;
    match v["kind"].as_str()? {
        "blank" => {
            let [w, h, m, b] = ["width", "height", "mode", "background"]
                .map(|k| v[k].as_i64().and_then(|x| i32::try_from(x).ok()));
            let file = lib::create_blank(dir, w?, h?, m?, b?).ok()?;
            let filename = file.file_name()?.to_str()?;
            if filename.len() != 9 + 8 + 1 + 6 + 1 + 32 + 4
                || !filename.starts_with("Untitled_")
                || !filename.ends_with(".ase")
            {
                return None;
            }
            fs::rename(file, dir.join(format!("{name}.ase"))).ok()?;
            Some(json!(true))
        }
        "order" => Some(json!(lib::session::document_order(&v["state"])?)),
        "session" => {
            let s = &v["state"];
            let projects = s["Projects"]
                .as_array()
                .map(|a| {
                    a.iter()
                        .map(|s| s.as_str().unwrap_or_default().to_string())
                        .collect()
                })
                .unwrap_or_default();
            let active_project = s["ActiveProject"].as_str().map(str::to_owned);
            let res = lib::session_files::resolve_from_directory(
                &lib::session::SessionState {
                    projects,
                    active_project,
                },
                dir,
            );
            let rel = |p: &str| {
                PathBuf::from(p)
                    .strip_prefix(dir)
                    .ok()
                    .map(|s| s.to_string_lossy().into_owned())
            };
            let projects = res
                .projects
                .iter()
                .map(|p| rel(p))
                .collect::<Option<Vec<_>>>()?;
            let active = res.active_project.as_deref().and_then(rel);
            Some(json!({"Projects":projects,"ActiveProject":active}))
        }
        "layer" => {
            let path = dir.join(format!("{name}.json"));
            fs::write(&path, serde_json::to_vec(&v["root"]).ok()?).ok()?;
            let bindings = v["bindings"]
                .as_array()?
                .iter()
                .map(|b| {
                    Some(lib::layer_manifest::Binding {
                        index: usize::try_from(b[0].as_i64()?).ok()?,
                        name: b[1].as_str()?.to_owned(),
                    })
                })
                .collect::<Option<Vec<_>>>()?;
            let changed = lib::layer_manifest_files::update(&path, &bindings).ok()?;
            Some(
                json!({"Changed":changed,"Root":serde_json::from_slice::<Value>(&fs::read(path).ok()?).ok()?}),
            )
        }
        _ => None,
    }
}
fn main() {
    let dir = std::path::absolute(std::env::args_os().nth(1).unwrap()).unwrap();
    fs::create_dir_all(&dir).unwrap();
    let mut input = String::new();
    io::stdin().read_to_string(&mut input).unwrap();
    for row in input.lines() {
        let v: Value = serde_json::from_str(row).unwrap();
        let out = operation(&dir, &v).unwrap_or_else(|| json!("ERR"));
        println!("{}", json!({"id":v["id"],"output":out}));
    }
}
