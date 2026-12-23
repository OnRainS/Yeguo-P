use std::{
    io::{self, BufRead},
    path::PathBuf,
};
use yeguo_light_dress_flow::{DressFiles, Selection, preview_path};
fn main() {
    let root = PathBuf::from(std::env::args_os().nth(1).unwrap());
    let store = DressFiles {
        root: &root,
        actor: 123,
    };
    let mut select = Selection::default();
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let f: Vec<&str> = line.split('|').collect();
        let out = match f[0] {
            "save" => store.save_new(f[1], f[2]).map(|_| "ok".to_owned()),
            "rename" => store.rename(f[1], f[2]).map(|_| "ok".to_owned()),
            "remove" => store.remove(f[1]).map(|_| "ok".to_owned()),
            "restore" => {
                let v: Vec<i32> = f[1].split(',').filter_map(|x| x.parse().ok()).collect();
                select
                    .restore(Some(&v))
                    .map(|x| x.0)
                    .ok_or(std::io::ErrorKind::InvalidData.into())
            }
            "cache" => Ok(preview_path(&root, f[1])
                .file_name()
                .unwrap()
                .to_string_lossy()
                .into_owned()),
            _ => unreachable!(),
        };
        println!("{}", out.unwrap_or_else(|_| "error".into()));
    }
}
