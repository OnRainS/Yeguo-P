use serde::{Deserialize, Serialize};
use std::io;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Palette {
    pub id: String,
    pub name: String,
    pub colors: Vec<String>,
    pub source_path: String,
    pub is_built_in: bool,
}
pub fn parse_gpl(id: &str, path: &str, text: &str, built_in: bool) -> io::Result<Palette> {
    let mut lines = text.trim_start_matches('\u{feff}').split(['\r', '\n']);
    if lines.next().map(str::trim) != Some("GIMP Palette") {
        return Err(invalid("invalid GPL header"));
    }
    let mut p = Palette {
        id: id.into(),
        name: id.into(),
        colors: vec![],
        source_path: path.into(),
        is_built_in: built_in,
    };
    for line in lines {
        let t = line.trim();
        if t.is_empty() || t.starts_with('#') {
            continue;
        }
        if t.get(..5).is_some_and(|x| x.eq_ignore_ascii_case("Name:")) {
            p.name = t[5..].trim().into();
            continue;
        }
        if t.get(..8)
            .is_some_and(|x| x.eq_ignore_ascii_case("Columns:"))
        {
            continue;
        }
        let mut n = t
            .split_whitespace()
            .take(3)
            .map(|x| x.parse::<i32>().ok().and_then(|n| u8::try_from(n).ok()));
        match (n.next(), n.next(), n.next()) {
            (Some(Some(r)), Some(Some(g)), Some(Some(b))) => {
                p.colors.push(format!("#{r:02X}{g:02X}{b:02X}"))
            }
            _ => return Err(invalid("invalid GPL color")),
        }
    }
    if p.colors.is_empty() {
        return Err(invalid("empty GPL palette"));
    }
    Ok(p)
}
pub fn opaque_palette(id: &str, path: &str) -> Palette {
    Palette {
        id: id.into(),
        name: id.into(),
        colors: vec![],
        source_path: path.into(),
        is_built_in: false,
    }
}
