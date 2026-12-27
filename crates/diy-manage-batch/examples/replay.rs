use serde_json::{Value, json};
use std::{
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_diy_files as files;
use yeguo_diy_manage_batch as batch;
fn s<'a>(v: &'a Value, k: &str) -> &'a str {
    v[k].as_str().unwrap_or("")
}
fn path(f: &Path, v: &Value, k: &str) -> PathBuf {
    f.join(s(v, k))
}
fn run(v: Value, fixture: &Path, root: &Path) -> io::Result<Value> {
    let data = root.join("data");
    let costume = root.join("costumes");
    let temp = root.join("tmp");
    let op = s(&v, "op");
    let id = v["id"].as_i64().unwrap_or(0) as i32;
    Ok(match op {
        "infer" => {
            let (a, b) = batch::infer(s(&v, "filename"));
            json!({"part":a,"sex":b,"name":batch::display_name(s(&v,"filename"))})
        }
        "format" => {
            let p = path(fixture, &v, "filename");
            let part = v["part"].as_str();
            json!({"format":batch::describe_format(&p,part),"valid":batch::valid_atlas(&p,part)})
        }
        "scan" => {
            let ps = v["files"]
                .as_array()
                .unwrap()
                .iter()
                .map(|n| fixture.join(n.as_str().unwrap()))
                .collect::<Vec<_>>();
            let cs = batch::scan(ps, &temp, |_, _| {
                Err(io::Error::other("unexpected package"))
            })?;
            json!(cs.into_iter().map(|c|json!({"name":c.name,"part":c.part,"sex":c.sex,"source":c.source.replace(fixture.to_str().unwrap(),""),"bytes":fs::read(c.path).unwrap().len()})).collect::<Vec<_>>())
        }
        "import" => {
            let cs = batch::scan(
                v["files"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|n| fixture.join(n.as_str().unwrap())),
                &temp,
                |_, _| Err(io::Error::other("unexpected package")),
            )?;
            let r = batch::import_loose_candidates(
                &cs,
                v["part"].as_str(),
                v["sex"].as_i64().map(|x| x as i32),
                &data,
                &costume,
                &[],
            );
            json!({"imported":r.imported,"skipped":r.skipped,"messages":r.messages})
        }
        "rename" => {
            let r = batch::rename(&data, &costume, id, s(&v, "name"));
            match r {
                Ok(Some(r)) => json!({"changed":true,"warning":r.manifest_warning.is_some()}),
                Ok(None) => json!({"changed":false,"warning":false}),
                Err(_) => json!({"error":true}),
            }
        }
        "delete" => {
            let r = batch::delete(&data, &costume, id, "20261223190000000");
            match r {
                Ok(Some(r)) => {
                    json!({"changed":true,"backed":r.backup.is_some(),"warning":r.manifest_warning.is_some()})
                }
                Ok(None) => json!({"changed":false,"warning":false}),
                Err(_) => json!({"error":true}),
            }
        }
        "block_index" => {
            let p = data.join("yg_workshop_resources.json");
            let _ = fs::remove_file(&p);
            fs::create_dir_all(p)?;
            json!(true)
        }
        "unblock_index" => {
            fs::remove_dir(data.join("yg_workshop_resources.json"))?;
            files::refresh(&data, &costume)?;
            json!(true)
        }
        "block_backup" => {
            fs::create_dir_all(data.join("diy_deleted_backups").join(s(&v, "name")))?;
            json!(true)
        }
        "unblock_backup" => {
            fs::remove_dir(data.join("diy_deleted_backups").join(s(&v, "name")))?;
            json!(true)
        }
        "status" => {
            let items = files::load(&data)?;
            let assets = files::workshop(&data, &costume)?;
            let names = |p: &Path| {
                let mut ns = fs::read_dir(p)
                    .ok()
                    .into_iter()
                    .flatten()
                    .filter_map(Result::ok)
                    .map(|i| i.file_name().to_string_lossy().into_owned())
                    .collect::<Vec<_>>();
                ns.sort();
                ns
            };
            json!({"items":items.iter().map(files::garment_json).collect::<Vec<_>>(),"assets":files::manifest_json(&assets),"directories":names(&costume),"backups":names(&data.join("diy_deleted_backups"))})
        }
        _ => json!(null),
    })
}
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let (f, root) = (Path::new(&args[1]), Path::new(&args[2]));
    for line in io::stdin().lock().lines().map_while(Result::ok) {
        let v: Value = serde_json::from_str(&line).unwrap();
        match run(v, f, root) {
            Ok(r) => println!("{r}"),
            Err(e) => {
                eprintln!("{e}");
                println!("{{\"error\":true}}")
            }
        }
    }
}
