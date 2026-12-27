use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_h5_package::decode_image;
use yeguo_pica_export_plan::plan;
use yeguo_pica_export_raster::{
    action::expand_action_poses, export_png, restore_original_small_directions, snapshot_bgra,
};
fn execute(root: &Path, v: &Value) -> Result<(), Box<dyn std::error::Error>> {
    let meta: Value = serde_json::from_slice(&fs::read(root.join("manifest.json"))?)?;
    if v["kind"] == "restore" {
        if let Some(encoded) = meta["originalCompactDirectionsPng"].as_str() {
            for (d, image) in restore_original_small_directions(encoded)? {
                fs::write(
                    root.join(format!("dir{d}_head.png")),
                    yeguo_pica_export_raster::encode_skia_png(&image)?,
                )?;
            }
        }
        return Ok(());
    }
    let mut frame = v["frame"].as_i64().ok_or("frame")? as i32;
    if frame < 0 {
        return Err("frame".into());
    }
    let snap = root.join("snapshot");
    if snap.join("frame.txt").is_file() {
        frame = fs::read_to_string(snap.join("frame.txt"))?.trim().parse()?
    }
    let p = plan(&meta, frame, v["preview"].as_bool().unwrap_or(false))
        .map_err(|e| format!("{e:?}"))?;
    let snapshots = (0..p.layer_names.len())
        .map(|i| {
            snapshot_bgra(
                &fs::read(snap.join(format!("{i}.bgra")))?,
                p.source_width,
                p.source_height,
            )
        })
        .collect::<Result<Vec<_>, _>>()?;
    let bytes = export_png(
        &p,
        &snapshots,
        |name| decode_image(&fs::read(root.join(name))?),
        |image, part| {
            let actor = decode_image(&fs::read(
                root.join("Assets/ActionPoseReference/actor8_atlas.png"),
            )?)?;
            expand_action_poses(image, part, &actor)?;
            Ok(())
        },
    )?;
    fs::write(root.join("output.png"), bytes)?;
    Ok(())
}
fn main() {
    let args = std::env::args_os().collect::<Vec<_>>();
    let dir = Path::new(&args[1]);
    let mut text = String::new();
    io::stdin().read_to_string(&mut text).unwrap();
    for line in text.lines() {
        let v: Value = serde_json::from_str(line).unwrap();
        let id = v["id"].as_str().unwrap();
        let result = execute(&dir.join(id), &v);
        println!(
            "{}",
            json!({"id":id,"ok":result.is_ok(),"error":result.err().map(|e|e.to_string())})
        );
    }
}
