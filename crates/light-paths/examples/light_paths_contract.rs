use std::{
    io::{self, BufRead},
    path::Path,
};
use yeguo_light_paths::*;
fn hex(b: &[u8]) -> String {
    b.iter().map(|x| format!("{x:02x}")).collect()
}
fn decode(s: &str) -> String {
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
fn err(e: io::Error) -> &'static str {
    if e.kind() == io::ErrorKind::NotFound {
        "MISSING"
    } else {
        "ERROR"
    }
}
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let a = line.split('|').collect::<Vec<_>>();
        match a[0] {
            "R" => match resolve_data_root(Path::new(&decode(a[1]))) {
                Ok(v) => println!("{}", hex(v.to_string_lossy().as_bytes())),
                Err(e) => println!("{}", err(e)),
            },
            "I" => {
                match import_personal(Path::new(&decode(a[1])), Path::new(&decode(a[2])), a[3]) {
                    Ok(_) => println!("OK"),
                    Err(e) => println!("{}", err(e)),
                }
            }
            "Z" => match initialize(Path::new(&decode(a[1])), Path::new(&decode(a[2]))) {
                Ok(d) => println!(
                    "{}|{}",
                    hex(d.personal.to_string_lossy().as_bytes()),
                    hex(d.runtime_temp.to_string_lossy().as_bytes())
                ),
                Err(e) => println!("{}", err(e)),
            },
            _ => unreachable!(),
        }
    }
}
