use serde_json::{Value, json};
use std::{
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_atlas_files as atlas;
fn run(root: &Path, target: &Path, v: &Value) -> io::Result<Value> {
    fs::create_dir_all(target)?;
    let output = target.join("image.png");
    let s = |k: &str| v[k].as_str().unwrap();
    let p = |k: &str| root.join(s(k));
    let result = match s("op") {
        "empty" => {
            atlas::create_empty(&output)?;
            json!(true)
        }
        "place" => {
            let draft = v["draft"].as_str().map(|x| root.join(x));
            atlas::place(
                &p("image"),
                draft.as_deref(),
                &output,
                s("id"),
                v["clear"].as_bool().unwrap(),
            )?;
            json!(true)
        }
        "replace" => {
            fs::copy(p("draft"), &output)?;
            atlas::place(
                &p("image"),
                Some(&output),
                &output,
                s("id"),
                v["clear"].as_bool().unwrap(),
            )?;
            json!(true)
        }
        "inspect" => {
            let c = atlas::inspect(&p("image"), s("part"))?;
            json!({"CanWearInSimulator":c.can_wear_in_simulator,"Missing":c.missing,"ValidFormat":c.valid_format,"HasArt":c.has_art,"CanImportLocally":c.can_import_locally(),"Summary":c.summary()})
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
        let v = serde_json::from_str(&line.unwrap()).unwrap();
        println!(
            "{}",
            run(&args[0], &args[1].join(i.to_string()), &v)
                .unwrap_or_else(|_| json!({"error":true}))
        );
    }
}
