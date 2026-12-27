use serde_json::{Value, json};
use std::{
    collections::HashMap,
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_diy_atlas::{self as atlas, AlphaImage, Rect};
struct Img {
    dims: (u32, u32),
    pixels: HashMap<(u32, u32), [u8; 4]>,
    encoded: u64,
}
impl AlphaImage for Img {
    fn dimensions(&self) -> (u32, u32) {
        self.dims
    }
    fn alpha(&self, x: u32, y: u32) -> u8 {
        self.pixels.get(&(x, y)).map_or(0, |p| p[3])
    }
}
fn load(p: &Path) -> Result<Img, ()> {
    let bytes = fs::read(p).map_err(|_| ())?;
    let encoded = bytes.len() as u64;
    let d: Value = serde_json::from_slice(&bytes).map_err(|_| ())?;
    let dims = (
        d["w"].as_i64().ok_or(())? as u32,
        d["h"].as_i64().ok_or(())? as u32,
    );
    atlas::validate_source(encoded, dims.0, dims.1).map_err(|_| ())?;
    let pixels = d["pixels"]
        .as_array()
        .ok_or(())?
        .iter()
        .map(|r| {
            let n = r
                .as_array()
                .unwrap()
                .iter()
                .map(|v| v.as_i64().unwrap())
                .collect::<Vec<_>>();
            (
                (n[0] as u32, n[1] as u32),
                [n[2] as u8, n[3] as u8, n[4] as u8, n[5] as u8],
            )
        })
        .collect();
    Ok(Img {
        dims,
        pixels,
        encoded,
    })
}
fn bits(r: Rect) -> [u32; 4] {
    [
        r.left.to_bits(),
        r.top.to_bits(),
        r.right.to_bits(),
        r.bottom.to_bits(),
    ]
}
fn run(root: &Path, v: &Value) -> Result<Value, ()> {
    let s = |k: &str| v[k].as_str().unwrap();
    let p = |k: &str| root.join(s(k));
    let out = match s("op") {
        "cell" => {
            let c = atlas::cell(s("id")).map_err(|_| ())?;
            json!({"Id":c.id,"Label":c.label,"X":c.x,"Y":c.y,"Width":c.width,"Height":c.height})
        }
        "required" => json!(atlas::required_cells(s("part")).map_err(|_| ())?),
        "inspect" => {
            let img = load(&p("image"))?;
            let c = atlas::inspect(&img, s("part"), img.encoded).map_err(|_| ())?;
            json!({"CanWearInSimulator":c.can_wear_in_simulator,"Missing":c.missing,"ValidFormat":c.valid_format,"HasArt":c.has_art,"CanImportLocally":c.can_import_locally(),"Summary":c.summary()})
        }
        "place" => {
            let img = load(&p("image"))?;
            let draft = match v["draft"].as_str() {
                Some(x) if root.join(x).exists() => Some(load(&root.join(x))?.dims),
                _ => None,
            };
            let placed = atlas::placement(s("id"), img.dims, draft).map_err(|_| ())?;
            let clear = v["clear"].as_bool().unwrap();
            let art = img
                .pixels
                .values()
                .filter(|c| c[3] > 0 && (!clear || !atlas::clear_white(c[0], c[1], c[2])))
                .count();
            json!({"Clip":bits(placed.clip),"Destination":bits(placed.destination),"Art":art})
        }
        _ => unreachable!(),
    };
    Ok(out)
}
fn main() {
    let root = PathBuf::from(std::env::args_os().nth(1).unwrap());
    for line in io::stdin().lock().lines() {
        let v = serde_json::from_str(&line.unwrap()).unwrap();
        println!(
            "{}",
            run(&root, &v).unwrap_or_else(|()| json!({"error":true}))
        );
    }
}
