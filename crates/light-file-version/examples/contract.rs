use std::{
    io::{self, BufRead},
    path::Path,
};
use yeguo_light_file_version::file_version;
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        println!(
            "{}",
            match file_version(Path::new(&line)) {
                Ok(Some(s)) => format!("v:{s}"),
                Ok(None) => "null".into(),
                Err(_) => "error".into(),
            }
        );
    }
}
