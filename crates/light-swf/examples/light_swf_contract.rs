use std::{
    fs,
    io::{self, BufRead},
};
use yeguo_light_swf::*;
fn hx(b: &[u8]) -> String {
    b.iter().map(|x| format!("{x:02x}")).collect()
}
fn unhex(s: &str) -> Vec<u8> {
    s.as_bytes()
        .as_chunks::<2>()
        .0
        .iter()
        .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
        .collect()
}
fn dec(s: &str) -> String {
    String::from_utf8(unhex(s)).unwrap()
}
fn row(a: &[&str]) -> Result<String> {
    let raw = if matches!(a[0], "D" | "A" | "O") {
        unhex(a[1])
    } else {
        fs::read(dec(a[1])).map_err(|_| Error::Truncated)?
    };
    if a[0] == "D" {
        return decompress(&raw).map(|x| hx(&x));
    }
    if a[0] == "A" {
        return Ok(serde_json::to_string(&abc::strings(&raw)?).unwrap());
    }
    if a[0] == "O" {
        return Ok(serde_json::to_string(&abc::objects(&raw)?).unwrap());
    }
    if a[0] == "T" {
        return Ok(serde_json::to_string(&text::extract(&raw)?).unwrap());
    }
    if a[0] == "Q" {
        return Ok(serde_json::to_string(&abc::swf_objects(&raw)?).unwrap());
    }
    let swf = decompress(&raw)?;
    let bm = bitmap_symbols(&swf);
    if a[0] == "M" {
        return Ok(bm
            .max_furniture_size()
            .map_or("-".into(), |(w, h)| format!("{w}|{h}")));
    }
    let code = dec(a[2]);
    let f = if a[0] == "S" {
        bm.symbol(&code, a[3] == "1")?
    } else if a[0] == "F" {
        bm.furniture(&code, a[3].parse().unwrap(), None, false, 1)?
    } else {
        bm.furniture(
            &code,
            a[3].parse().unwrap(),
            Some(a[4].parse().unwrap()),
            a[5] == "1",
            a[6].parse().unwrap(),
        )?
    };
    Ok(f.map_or("-".into(), |f| {
        format!(
            "{}|{}|{}|{}",
            f.width,
            f.height,
            hx(f.symbol.as_bytes()),
            hx(&f.bgra)
        )
    }))
}
fn main() {
    for l in io::stdin().lock().lines() {
        println!(
            "{}",
            row(&l.unwrap().split('|').collect::<Vec<_>>()).unwrap_or("-".into())
        )
    }
}
