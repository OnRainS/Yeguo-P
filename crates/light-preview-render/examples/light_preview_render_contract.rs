use std::{
    collections::HashMap,
    fs,
    io::{self, BufRead},
    path::PathBuf,
};
use yeguo_light_preview_render::{compose, local::*, plan};
struct NoNative;
impl NativePreview for NoNative {
    fn flash_available(&self, _: &str) -> bool {
        false
    }
    fn frame(&mut self, _: &str, _: &str) -> Option<image::RgbaImage> {
        None
    }
}
fn main() {
    let args = std::env::args().collect::<Vec<_>>();
    let base = PathBuf::from(&args[1]);
    let data = PathBuf::from(&args[2]);
    let target = PathBuf::from(&args[3]);
    let resources = data.join("Resources");
    let cache = data.join("Cache/Light/PreviewAssets");
    let mut native = NoNative;
    let codes = load_catalog(
        &fs::read_to_string(resources.join("data/official_costume_config.json")).unwrap(),
    )
    .unwrap();
    let flags =
        load_flags(&fs::read_to_string(resources.join("data/costume_render_meta.json")).unwrap())
            .unwrap();
    let mut port = LocalPreview {
        base: &base,
        resources: &resources,
        preview_cache: &cache,
        codes,
        render_flags: flags,
        archives: HashMap::new(),
        native: &mut native,
    };
    for (i, line) in io::stdin().lock().lines().enumerate() {
        let line = line.unwrap();
        let a = line.split('|').collect::<Vec<_>>();
        let arr = |s: &str| -> [i32; 10] {
            s.split(',')
                .map(|x| x.parse().unwrap())
                .collect::<Vec<_>>()
                .try_into()
                .unwrap()
        };
        let p = plan(
            &port,
            arr(a[0]),
            if a[1] == "-" { None } else { Some(arr(a[1])) },
        );
        if let Some(img) = compose(&p, &mut port) {
            img.save(target.join(format!("{i}.png"))).unwrap();
            println!("1")
        } else {
            println!("0")
        }
    }
}
