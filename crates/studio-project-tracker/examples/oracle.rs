use serde_json::Value;
use std::{
    collections::BTreeMap,
    fs,
    io::{self, Read},
    path::PathBuf,
};
use yeguo_studio_project_tracker::Tracker;
use yeguo_text_icu::IcuText;
fn main() {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    fs::create_dir_all(&root).unwrap();
    let mut tracker = Tracker::default();
    let comp = IcuText::new("en-US").unwrap();
    let mut input = String::new();
    io::stdin().read_to_string(&mut input).unwrap();
    for line in input.lines() {
        let q: Value = serde_json::from_str(line).unwrap();
        let p = root.join(q["file"].as_str().unwrap());
        match q["mode"].as_str().unwrap() {
            "file" => {
                fs::write(&p, "fixture").unwrap();
                if let Some(m) = q["meta"].as_str() {
                    fs::write(p.with_extension("yeguo.json"), m).unwrap()
                }
            }
            "sync" => {
                let _ = tracker.sync(
                    q["bridge"].as_u64().unwrap(),
                    q["doc"].as_i64().unwrap() as i32,
                    &p,
                    q["dirty"].as_bool().unwrap(),
                    &comp,
                );
            }
            _ => unreachable!(),
        }
        let m = fs::read_dir(&root)
            .unwrap()
            .filter_map(Result::ok)
            .map(|x| x.path())
            .filter(|p| {
                p.file_name()
                    .unwrap()
                    .to_string_lossy()
                    .ends_with(".yeguo.json")
            })
            .map(|p| {
                (
                    p.file_name().unwrap().to_string_lossy().into_owned(),
                    fs::read_to_string(p).unwrap(),
                )
            })
            .collect::<BTreeMap<_, _>>();
        println!("{}", serde_json::to_string(&m).unwrap());
    }
}
