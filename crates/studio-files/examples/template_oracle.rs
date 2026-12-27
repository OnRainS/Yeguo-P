use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_studio_format::template::*;
fn run(root: &Path, v: &Value) -> Option<(Vec<u8>, Value)> {
    let part = v["part"].as_str()?;
    let stem = format!("yeguo_{part}_f_compact");
    let original = fs::read(root.join(format!("Tools/PicaTemplate/output/{stem}.ase"))).ok()?;
    let meta: Value = serde_json::from_slice(
        &fs::read(root.join(format!("Tools/PicaTemplate/output/{stem}.yeguo.json"))).ok()?,
    )
    .ok()?;
    if v["kind"] == "static" {
        let png = fs::read(root.join("input.png")).ok()?;
        let rgba = fs::read(root.join("input.rgba")).ok()?;
        let imported = import_template(&original, meta, part, 700, 840, &rgba, &png).ok()?;
        Some((imported.ase, imported.manifest))
    } else {
        // Input is the actual C# decoded/rendered atlas sequence, preparing a future image adapter.
        let source = root.join("AnimationSource");
        let mut files = fs::read_dir(source)
            .ok()?
            .filter_map(Result::ok)
            .map(|e| e.path())
            .filter(|p| p.extension().is_some_and(|s| s == "rgba"))
            .collect::<Vec<_>>();
        files.sort();
        let mut frames = vec![];
        let mut final_meta = None;
        let mut originals = vec![];
        for r in files {
            let rgba = fs::read(&r).ok()?;
            let png = fs::read(r.with_extension("png")).ok()?;
            let imported =
                import_template(&original, meta.clone(), part, 700, 840, &rgba, &png).ok()?;
            originals.push(imported.manifest["baseAtlasPng"].clone());
            final_meta.get_or_insert(imported.manifest);
            frames.push(imported.ase)
        }
        let durations = v["durations"]
            .as_array()?
            .iter()
            .map(|x| u16::try_from(x.as_u64()?).ok())
            .collect::<Option<Vec<_>>>()?;
        if durations.len() != frames.len() {
            return None;
        }
        let refs = frames
            .iter()
            .zip(&durations)
            .map(|(f, d)| (f.as_slice(), *d))
            .collect::<Vec<_>>();
        let ase = combine_animation(&refs).ok()?;
        let mut final_meta = final_meta?;
        final_meta["smallCharacterSource"] = json!("static-original");
        final_meta["baseAtlasFramesPng"] = json!(originals);
        final_meta["animationMotion"] = v["motion"].clone();
        final_meta["animationSourceFrames"] = v["source_frames"].clone();
        final_meta["animationDurations"] = json!(durations);
        Some((ase, final_meta))
    }
}
fn main() {
    let dir = std::env::args_os().nth(1).unwrap();
    let dir = Path::new(&dir);
    let mut text = String::new();
    io::stdin().read_to_string(&mut text).unwrap();
    for line in text.lines() {
        let v: Value = serde_json::from_str(line).unwrap();
        let id = v["id"].as_str().unwrap();
        let root = dir.join(id);
        let ok = if let Some((ase, manifest)) = run(&root, &v) {
            fs::write(root.join("output.ase"), ase).unwrap();
            fs::write(
                root.join("output.yeguo.json"),
                serde_json::to_vec_pretty(&manifest).unwrap(),
            )
            .unwrap();
            true
        } else {
            false
        };
        println!("{}", json!({"id":id,"ok":ok}));
    }
}
