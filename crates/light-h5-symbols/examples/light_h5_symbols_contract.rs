use std::{
    fs::File,
    io::{self, BufRead},
};
use yeguo_light_h5_symbols::*;
fn hx(b: &[u8]) -> String {
    b.iter().map(|x| format!("{x:02x}")).collect()
}
fn dec(s: &str) -> String {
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
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let a = line.split('|').collect::<Vec<_>>();
        let f = File::open(dec(a[1])).ok().and_then(|f| {
            if a[0] == "S" {
                exact(f, &dec(a[2]), a[3] == "1").ok().flatten()
            } else {
                direction(f, &dec(a[2]), a[3].parse().unwrap())
                    .ok()
                    .flatten()
            }
        });
        println!(
            "{}",
            f.map_or("-".into(), |f| format!(
                "{}|{}|{}|{}",
                f.width,
                f.height,
                hx(f.symbol.as_bytes()),
                hx(&f.bgra)
            ))
        );
    }
}
