use std::{fs, path::Path};
fn main() {
    let args = std::env::args().collect::<Vec<_>>();
    let dir = Path::new(&args[1]);
    let out = Path::new(&args[2]);
    fs::create_dir_all(out).unwrap();
    for p in fs::read_dir(dir).unwrap() {
        let p = p.unwrap().path();
        if !p.is_file() {
            continue;
        }
        let n = p.file_name().unwrap().to_string_lossy();
        let dest = out.join(format!("{n}.rgba"));
        match yeguo_raster::decode_studio(&fs::read(&p).unwrap()) {
            Ok(img) => {
                fs::write(dest, img.as_raw()).unwrap();
                println!("{n}|{}|{}", img.width(), img.height());
            }
            Err(_) => println!("{n}|ERR"),
        }
    }
}
