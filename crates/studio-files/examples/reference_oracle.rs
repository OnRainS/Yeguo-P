use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_studio_files::reference_files;
use yeguo_studio_format::reference;
fn main() {
    let dir = std::env::args_os().nth(1).unwrap();
    let dir = Path::new(&dir);
    let mut text = String::new();
    io::stdin().read_to_string(&mut text).unwrap();
    for line in text.lines() {
        let v: Value = serde_json::from_str(line).unwrap();
        let id = v["id"].as_str().unwrap();
        let name = v["name"].as_str().unwrap();
        let supports = reference::supports(name);
        let is_ref = reference::supports_reference(name);
        let result = if v["create"] == true && is_ref {
            let root = dir.join(id);
            let stem = name.rsplit_once('.').unwrap().0;
            let r = reference_files::prepare_reference_from_rgba(
                &root,
                stem,
                v["sex"].as_i64().unwrap() as i32,
                v["w"].as_i64().unwrap() as i32,
                v["h"].as_i64().unwrap() as i32,
                &fs::read(root.join("rgba.bin")).unwrap(),
            )
            .unwrap();
            let result = json!({"name":r.name,"sex":r.sex,"template":false,"file":r.path.file_name().unwrap().to_str().unwrap()});
            fs::rename(r.path, root.join("output.ase")).unwrap();
            result
        } else {
            Value::Null
        };
        println!(
            "{}",
            json!({"id":id,"supports":supports,"reference":is_ref,"result":result})
        );
    }
}
