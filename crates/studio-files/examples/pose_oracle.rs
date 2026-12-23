use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_studio_format::{pose::*, template::ImportedTemplate};
fn run(root: &Path, v: &Value) -> Option<Vec<Value>> {
    let target = root.join("output.ase");
    let manifest = target.with_extension("yeguo.json");
    let doc = ImportedTemplate {
        ase: fs::read(&target).ok()?,
        manifest: serde_json::from_slice(&fs::read(&manifest).ok()?).ok()?,
    };
    let doc = if v["kind"] == "append" {
        append_poses(doc, &fs::read(root.join("atlas.rgba")).ok()?).ok()?
    } else {
        share_portrait_cels(doc).ok()?
    };
    fs::write(target, &doc.ase).ok()?;
    fs::write(manifest, serde_json::to_vec_pretty(&doc.manifest).ok()?).ok()?;
    let count = u16::from_le_bytes(doc.ase.get(6..8)?.try_into().ok()?);
    Some((0..count).map(|i|match read_pose(&doc.manifest,i32::from(i)){
  Ok(Some(p))=>json!({"Component":p.component,"X":p.x,"FrontRow":p.front_row,"BackRow":p.back_row}),Ok(None)=>Value::Null,Err(_)=>json!("ERR")
 }).collect())
}
fn main() {
    let dir = std::env::args_os().nth(1).unwrap();
    let dir = Path::new(&dir);
    let mut text = String::new();
    io::stdin().read_to_string(&mut text).unwrap();
    for line in text.lines() {
        let v: Value = serde_json::from_str(line).unwrap();
        let id = v["id"].as_str().unwrap();
        let p = run(&dir.join(id), &v);
        println!(
            "{}",
            json!({"id":id,"ok":p.is_some(),"poses":p.unwrap_or_default()})
        );
    }
}
