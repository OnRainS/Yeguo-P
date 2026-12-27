use serde_json::{Value, json};
use std::{
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_diy_core::{self as diy, CostumeKey, RenderSettings};
use yeguo_diy_files as files;
use yeguo_diy_h5_bridge as bridge;
use yeguo_h5_package as h5;
fn s<'a>(v: &'a Value, k: &str) -> &'a str {
    v[k].as_str().unwrap()
}
fn n(v: &Value, k: &str) -> i32 {
    v[k].as_i64().unwrap() as i32
}
fn run(fixture: &Path, root: &Path, v: &Value) -> io::Result<Value> {
    let p = |k: &str| fixture.join(s(v, k));
    let data = root.join("data");
    let costumes = root.join("costumes");
    let out = match s(v, "op") {
        "import" => {
            let png = p("png");
            let package = v["package"].as_str().map(|x| fixture.join(x));
            let official = v["official"]
                .as_array()
                .unwrap()
                .iter()
                .map(|x| CostumeKey {
                    id: n(x, "Id"),
                    serial: n(x, "Serial"),
                    part: s(x, "Part").into(),
                    sex: n(x, "Sex"),
                })
                .collect::<Vec<_>>();
            let render = v["render"].as_object().map(|x| RenderSettings {
                cover_head: x["CoverHead"].as_bool().unwrap(),
                display_template: x["DisplayTemplate"].as_bool().unwrap(),
                use_mask: x["UseMask"].as_bool().unwrap(),
                motion_name: x["MotionName"].as_str().map(str::to_owned),
            });
            let item = bridge::import_h5(files::import::Request {
                png: &png,
                name: s(v, "name"),
                part: s(v, "part"),
                sex: n(v, "sex"),
                data: &data,
                costumes: &costumes,
                official: &official,
                source_package: package.as_deref(),
                source_symbol: v["symbol"].as_str(),
                source_yg: v["yg"].as_str(),
                render,
                auto_generated_action_poses: v["poses"].as_bool().unwrap_or(false),
            })?;
            let code = diy::code(&item);
            let asset = costumes.join(&code).join("asset.zip");
            let info = h5::read_package_path(&asset)?;
            let layout = h5::validate_official_layout(fs::File::open(asset)?).is_ok();
            json!({"Item":files::garment_json(&item),"Code":code,"PackageCode":info.code,"Layout":layout,"YgValid":diy::valid_yg_code(&item.yg_code,&item.part)})
        }
        "fill" => {
            let changed = bridge::fill_missing_official_names_h5(&data, &costumes, &p("index"))?;
            json!({"Changed":changed,"Items":files::load(&data)?.iter().map(files::garment_json).collect::<Vec<_>>()})
        }
        "bundle" => {
            bridge::export_bundle(&files::load(&data)?, &costumes, &root.join("bundle.zip"))?;
            json!(true)
        }
        "status" => {
            let mut dirs = vec![];
            for entry in fs::read_dir(&costumes)? {
                let entry = entry?;
                if entry.path().is_dir() {
                    dirs.push(entry.file_name().to_string_lossy().into_owned())
                }
            }
            dirs.sort();
            json!({"Items":files::load(&data)?.iter().map(files::garment_json).collect::<Vec<_>>(),"Dirs":dirs})
        }
        "workshop" => files::manifest_json(&files::workshop(&data, &costumes)?),
        _ => unreachable!(),
    };
    Ok(out)
}
fn main() {
    let args = std::env::args_os()
        .skip(1)
        .map(PathBuf::from)
        .collect::<Vec<_>>();
    for line in io::stdin().lock().lines() {
        let v = serde_json::from_str(&line.unwrap()).unwrap();
        println!(
            "{}",
            run(&args[0], &args[1], &v).unwrap_or_else(|_| json!({"error":true}))
        );
    }
}
