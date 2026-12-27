use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_h5_package::RgbaImage;
use yeguo_hair_rig_adapter::{actor_direction, encode_skia_png, generate_atlas, split_file};
use yeguo_hair_rig_core::rig::{self, RigChain};
fn save(root: &Path, img: &RgbaImage) -> Result<(), Box<dyn std::error::Error>> {
    fs::write(root.join("output.rgba"), img.as_raw())?;
    fs::write(root.join("output.png"), encode_skia_png(img)?)?;
    Ok(())
}
fn run(root: &Path, v: &Value) -> Result<Option<u32>, Box<dyn std::error::Error>> {
    let kind = v["kind"].as_str().ok_or("kind")?;
    let preset = || -> Result<rig::ClothingRig, Box<dyn std::error::Error>> {
        rig::read_rig(&fs::read_to_string(
            root.join("Assets/ActionPoseReference/clothes-rig-v1.json"),
        )?)
        .map_err(|e| format!("{e:?}").into())
    };
    match kind {
        "hair" => {
            split_file(&root.join("source.ase"))?;
            Ok(None)
        }
        "read" => {
            preset()?;
            Ok(None)
        }
        "warp" => {
            let (w, h) = (v["w"].as_u64().unwrap(), v["h"].as_u64().unwrap());
            if w != 40 || h != 60 {
                return Err("invalid cell dims".into());
            }
            let from = serde_json::from_value::<Vec<RigChain>>(v["from"].clone())?;
            let to = serde_json::from_value::<Vec<RigChain>>(v["to"].clone())?;
            let raw = fs::read(root.join("input.rgba"))?;
            let out = rig::warp(&raw, &from, &to).map_err(|e| format!("{e:?}"))?;
            save(
                root,
                &RgbaImage::from_raw(40, 60, out).ok_or("invalid pixels")?,
            )?;
            Ok(None)
        }
        "generate" => {
            let (w, h) = (
                v["w"].as_u64().unwrap() as u32,
                v["h"].as_u64().unwrap() as u32,
            );
            let img = RgbaImage::from_raw(w, h, fs::read(root.join("input.rgba"))?)
                .ok_or("invalid pixels")?;
            let (out, count) = generate_atlas(&img, v["part"].as_str().ok_or("part")?, &preset()?)?;
            save(root, &out)?;
            Ok(Some(count))
        }
        "direction" => {
            let n = |k: &str| v[k].as_u64().unwrap() as u32;
            let img = RgbaImage::from_raw(700, 840, fs::read(root.join("input.rgba"))?)
                .ok_or("invalid pixels")?;
            let part = actor_direction(
                &img,
                n("x"),
                n("front"),
                n("back"),
                v["direction"].as_i64().unwrap() as i32,
            )?;
            save(root, &part)?;
            Ok(None)
        }
        _ => Err("unknown".into()),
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
        let r = run(&dir.join(id), &v);
        println!(
            "{}",
            json!({"id":id,"ok":r.is_ok(),"count":r.as_ref().ok().and_then(|o|*o),"error":r.err().map(|e|e.to_string())})
        );
    }
}
