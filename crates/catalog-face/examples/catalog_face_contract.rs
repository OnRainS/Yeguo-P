use serde_json::{Value, json};
use std::{
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_catalog_face::{
    catalog::{self, DirectoryAssets},
    export, face,
    pixels::{Canvas, Rect},
};
use yeguo_h5_package::{RgbaImage, decode_image, encode_png};
fn decode(p: &Path) -> io::Result<RgbaImage> {
    decode_image(&fs::read(p)?)
}
fn write(p: &Path, img: &RgbaImage) -> io::Result<()> {
    fs::write(p, encode_png(img)?)
}
fn run(root: &Path, target: &Path, v: &Value) -> io::Result<Value> {
    fs::create_dir_all(target)?;
    let s = |k: &str| v[k].as_str().unwrap();
    let p = |k: &str| root.join(s(k));
    let n = |k: &str| v[k].as_i64().unwrap() as i32;
    let b = |k: &str| v[k].as_bool().unwrap_or(false);
    let result = match s("op") {
        "white" => {
            let img = decode(&p("source"))?;
            let dst = decode(&p("target"))?;
            let mut canvas = Canvas::from_image(&dst);
            let rect = v["rect"]
                .as_array()
                .unwrap()
                .iter()
                .map(|x| x.as_f64().unwrap() as f32)
                .collect::<Vec<_>>();
            canvas.draw_rect(
                &img,
                Rect {
                    left: rect[0],
                    top: rect[1],
                    right: rect[2],
                    bottom: rect[3],
                },
                b("mask"),
            );
            write(&target.join("image.png"), &canvas.finish())?;
            json!(true)
        }
        "thumbnail" => {
            let actor = p("actor");
            let (catalog, dynamic) = if let Some(uri) = v["uri"].as_str() {
                let (code, file) = uri
                    .strip_prefix("ygcostume://")
                    .unwrap()
                    .split_once('/')
                    .unwrap();
                (
                    root.join("uri").join(code).join(file),
                    actor
                        .parent()
                        .map(|p| p.join("Dynamic").join(code).join("00.png")),
                )
            } else {
                (p("catalog"), None)
            };
            let assets = DirectoryAssets {
                catalog: &catalog,
                actor_base: &actor,
                dynamic_frame: dynamic.as_deref(),
            };
            let img = catalog::build(
                &assets,
                s("part"),
                n("sex"),
                n("w") as u32,
                n("h") as u32,
                b("mask"),
            )?;
            write(&target.join("image.png"), &img)?;
            json!(true)
        }
        "export" => {
            let png = export::create(
                s("part"),
                |file| decode(&p("layers").join(file)).ok(),
                b("mask"),
            )?;
            fs::write(target.join("image.png"), png)?;
            json!(true)
        }
        "face" => {
            let store = target.join("store");
            let entry = face::import(&p("source"), &store, &p("actor"))?;
            let names = face::list(&store, |a, b| {
                a.to_ascii_lowercase().cmp(&b.to_ascii_lowercase())
            })?;
            for f in fs::read_dir(face::directory_for(&store, entry.id))? {
                let f = f?;
                fs::copy(f.path(), target.join(f.file_name()))?;
            }
            let staging = fs::read_dir(&store)?.any(|x| {
                x.ok()
                    .is_some_and(|f| f.file_name().to_string_lossy().starts_with(".import-"))
            });
            json!({"Name":entry.name,"ValidId":face::is_custom(entry.id),"Names":names.iter().map(|e|e.name.as_str()).collect::<Vec<_>>(),"Staging":staging})
        }
        "list" => {
            let rows = face::list(&p("root"), |a, b| {
                a.to_ascii_lowercase().cmp(&b.to_ascii_lowercase())
            })?;
            json!(
                rows.iter()
                    .map(|e| json!({"Id":e.id,"Name":e.name}))
                    .collect::<Vec<_>>()
            )
        }
        _ => unreachable!(),
    };
    Ok(result)
}
fn main() {
    let args = std::env::args_os()
        .skip(1)
        .map(PathBuf::from)
        .collect::<Vec<_>>();
    for (i, line) in io::stdin().lock().lines().enumerate() {
        let line = line.unwrap();
        let v = serde_json::from_str(&line).unwrap();
        println!(
            "{}",
            run(&args[0], &args[1].join(i.to_string()), &v)
                .unwrap_or_else(|_| json!({"error":true}))
        );
    }
}
