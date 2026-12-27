use std::{
    io::{self, BufRead},
    path::PathBuf,
    sync::Arc,
};
use yeguo_light_preview::NativeIndex;
use yeguo_light_preview_bridge::*;
fn main() {
    let a = std::env::args().collect::<Vec<_>>();
    let base = PathBuf::from(&a[1]);
    let data = PathBuf::from(&a[2]);
    let out = PathBuf::from(&a[3]);
    let root = data.join("Cache/Light");
    let index = Arc::new(NativeIndex::open(root.join("CefCache/Cache")));
    let paths = PreviewPaths {
        base,
        resource_root: data.join("Resources"),
        preview_cache: root.join("PreviewAssets"),
        game_assets: root.join("GameAssets"),
    };
    for (i, l) in io::stdin().lock().lines().enumerate() {
        let l = l.unwrap();
        let a = l.split('|').collect::<Vec<_>>();
        let arr = |s: &str| -> [i32; 10] {
            s.split(',')
                .map(|x| x.parse().unwrap())
                .collect::<Vec<_>>()
                .try_into()
                .unwrap()
        };
        let r = prepare(
            &paths,
            index.clone(),
            arr(a[0]),
            if a[1] == "-" { None } else { Some(arr(a[1])) },
        )
        .unwrap();
        if let Some(png) = r.png {
            png.save(out.join(format!("{i}.png"))).unwrap();
            println!("1")
        } else {
            println!("0")
        }
    }
}
