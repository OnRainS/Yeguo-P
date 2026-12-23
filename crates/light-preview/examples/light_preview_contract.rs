use std::{
    io::{self, BufRead, Seek, SeekFrom, Write},
    path::PathBuf,
    sync::Arc,
};
use yeguo_light_preview::{NativeIndex, cache, resource_key, safe_relative};
fn hex(b: &[u8]) -> String {
    b.iter().map(|x| format!("{x:02x}")).collect()
}
fn decoded(s: &str) -> String {
    String::from_utf8(
        s.as_bytes()
            .as_chunks::<2>()
            .0
            .iter()
            .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
            .collect(),
    )
    .unwrap()
}
fn strhex(s: Option<&str>) -> String {
    s.map_or("-".into(), |s| hex(s.as_bytes()))
}
fn bytehex(b: Option<Vec<u8>>) -> String {
    b.map_or("-".into(), |b| hex(&b))
}
fn bit(v: bool) -> &'static str {
    if v { "1" } else { "0" }
}
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let a = line.split('|').collect::<Vec<_>>();
        if a[0] == "K" {
            println!("{}", strhex(resource_key(&decoded(a[1])).as_deref()));
            continue;
        }
        if a[0] == "P" {
            let p = safe_relative(&decoded(a[2])).map(|s| {
                PathBuf::from(decoded(a[1]))
                    .join(s)
                    .to_string_lossy()
                    .replace('/', "\\")
            });
            println!("{}", strhex(p.as_deref()));
            continue;
        }
        let root = PathBuf::from(decoded(a[1]));
        let key = decoded(a[2]);
        let n = Arc::new(NativeIndex::open(root.clone()));
        if a[0] == "M" {
            let mut f = std::fs::OpenOptions::new()
                .write(true)
                .open(root.join("data_1"))
                .unwrap();
            f.seek(SeekFrom::Start(a[3].parse().unwrap())).unwrap();
            f.write_all(&[0xff]).unwrap();
        }
        if a[0] == "N" || a[0] == "M" {
            let before = n.identity(&key);
            let bytes = n.read(&key);
            println!(
                "{}|{}|{}|{}|{}",
                strhex(Some(&n.resolve_key(&key))),
                strhex(before.as_deref()),
                bytehex(bytes),
                strhex(n.identity(&key).as_deref()),
                bit(n.has_invalid_entries())
            );
            continue;
        }
        let base = PathBuf::from(decoded(a[3]));
        let resource = decoded(a[4]);
        let root = base.join("GameAssets");
        if a[0] == "S" {
            if let Some(s) = cache::open_source(&root, n, &resource, Some(&key)) {
                println!(
                    "{}|{}|{}|{}|{}",
                    bit(s.is_native()),
                    bit(s.is_available()),
                    strhex(Some(&s.identity())),
                    strhex(Some(&s.local_path.to_string_lossy().replace('/', "\\"))),
                    bytehex(s.bytes().unwrap())
                );
            } else {
                println!("-")
            }
            continue;
        }
        if a[0] == "R" {
            if let Some(p) = cache::resolve(&root, &n, &resource, Some(&key)) {
                println!(
                    "{}|{}",
                    p.strip_prefix(&base)
                        .unwrap()
                        .to_string_lossy()
                        .replace('\\', "/"),
                    bytehex(std::fs::read(&p).ok())
                );
            } else {
                println!("-")
            }
            continue;
        }
    }
}
