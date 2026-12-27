use serde_json::{Value, json};
use std::{
    collections::HashMap,
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_h5_package::RgbaImage;
use yeguo_hair_rig_adapter::{
    actor::{ActorPose, ActorReferences, decode_reference_canvas, encode_reference_canvas},
    encode_skia_png,
};
fn image(p: &Path, w: u32, h: u32) -> Result<RgbaImage, Box<dyn std::error::Error>> {
    RgbaImage::from_raw(w, h, fs::read(p)?).ok_or_else(|| "image dimensions".into())
}
fn run(root: &Path, v: &Value) -> Result<Option<u8>, Box<dyn std::error::Error>> {
    let (result, mask) = if v["kind"] == "cel" {
        let body = fs::read(root.join("body.bin"))?;
        let canvas = decode_reference_canvas(&body)?;
        fs::write(
            root.join("output.cel"),
            encode_reference_canvas(&body, &canvas)?,
        )?;
        (canvas, None)
    } else {
        let atlas = image(&root.join("atlas.rgba"), 700, 840)?;
        let mut neutral = HashMap::new();
        for d in [3, 7] {
            for part in ["leg", "body", "head", "arm"] {
                neutral.insert(
                    (d, part.into()),
                    image(&root.join(format!("dir{d}_{part}.rgba")), 40, 60)?,
                );
            }
        }
        let actor = ActorReferences::new(atlas, neutral)?;
        let mut original = image(&root.join("input.rgba"), 240, 250)?;
        let d = v["direction"].as_i64().unwrap() as i32;
        let mask = actor.reference_mask(&original, 181, 86, d)?;
        let pose = ActorPose {
            component: v["component"].as_str().unwrap().into(),
            x: v["x"].as_u64().unwrap() as u32,
            front_row: 120,
            back_row: 540,
        };
        actor.replace_reference(&mut original, mask, 181, 86, d, &pose)?;
        (original, Some(mask))
    };
    fs::write(root.join("output.rgba"), result.as_raw())?;
    fs::write(root.join("output.png"), encode_skia_png(&result)?)?;
    Ok(mask)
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
            json!({"id":id,"ok":r.is_ok(),"mask":r.as_ref().ok().and_then(|m|*m),"error":r.err().map(|e|e.to_string())})
        );
    }
}
