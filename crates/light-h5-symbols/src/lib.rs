use image::{ImageFormat, ImageReader, Limits, RgbaImage};
use serde_json::Value;
use std::io::{Cursor, Read, Seek};
const MAX: u64 = 32 * 1024 * 1024;
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Frame {
    pub width: u32,
    pub height: u32,
    pub bgra: Vec<u8>,
    pub symbol: String,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Error {
    Archive,
    MissingData,
    MissingSymbols,
    InvalidJson,
    InvalidImage,
    Limit,
}
type Result<T> = std::result::Result<T, Error>;
fn read<R: Read + Seek>(z: &mut zip::ZipArchive<R>, name: &str) -> Result<Option<Vec<u8>>> {
    let f = match z.by_name(name) {
        Ok(v) => v,
        Err(zip::result::ZipError::FileNotFound) => return Ok(None),
        Err(_) => return Err(Error::Archive),
    };
    if f.size() > MAX {
        return Err(Error::Limit);
    }
    let mut b = vec![];
    f.take(MAX + 1)
        .read_to_end(&mut b)
        .map_err(|_| Error::Archive)?;
    if b.len() as u64 > MAX {
        return Err(Error::Limit);
    }
    Ok(Some(b))
}
fn text_data(b: &[u8]) -> String {
    if let Some(b) = b.strip_prefix(&[0xff, 0xfe]) {
        let (c, _) = b.as_chunks::<2>();
        return String::from_utf16_lossy(
            &c.iter().map(|&x| u16::from_le_bytes(x)).collect::<Vec<_>>(),
        );
    }
    if let Some(b) = b.strip_prefix(&[0xfe, 0xff]) {
        let (c, _) = b.as_chunks::<2>();
        return String::from_utf16_lossy(
            &c.iter().map(|&x| u16::from_be_bytes(x)).collect::<Vec<_>>(),
        );
    }
    String::from_utf8_lossy(b.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(b)).into_owned()
}
fn value(b: &[u8]) -> Result<Value> {
    serde_json::from_str(&text_data(b)).map_err(|_| Error::InvalidJson)
}
fn image(b: &[u8]) -> Result<RgbaImage> {
    let mut r = ImageReader::with_format(Cursor::new(b), ImageFormat::Png);
    let mut limits = Limits::default();
    limits.max_image_width = Some(8192);
    limits.max_image_height = Some(8192);
    limits.max_alloc = Some(128 * 1024 * 1024);
    r.limits(limits);
    r.decode()
        .map(|x| x.to_rgba8())
        .map_err(|_| Error::InvalidImage)
}
#[derive(Clone, Debug)]
struct Symbol {
    name: String,
    path: String,
}
fn read_metadata<R: Read + Seek>(
    z: &mut zip::ZipArchive<R>,
) -> Result<(Vec<Symbol>, Option<Value>)> {
    let data = value(&read(z, "data.json")?.ok_or(Error::MissingData)?)?;
    let syms = data
        .get("symbols")
        .and_then(Value::as_array)
        .ok_or(Error::MissingSymbols)?
        .iter()
        .filter_map(|s| {
            let name = s.get("className")?.as_str()?;
            let path = s.get("path")?.as_str()?;
            (!name.trim().is_empty() && !path.trim().is_empty()).then(|| Symbol {
                name: name.into(),
                path: path.into(),
            })
        })
        .collect();
    let atlas = read(z, "atlas_map.json")?.map(|b| value(&b)).transpose()?;
    Ok((syms, atlas))
}
fn int(v: &Value, k: &str) -> Option<i64> {
    v.get(k).and_then(|v| v.as_i64()).or(Some(0))
}
fn frame<R: Read + Seek>(
    z: &mut zip::ZipArchive<R>,
    symbol: &Symbol,
    atlas: Option<&Value>,
    flip_x: bool,
) -> Result<Option<Frame>> {
    let (name, x, y, w, h) = if let Some(atlas) = atlas {
        let Some(info) = atlas.get(&symbol.path).and_then(Value::as_object) else {
            return Ok(None);
        };
        let obj = Value::Object(info.clone());
        (
            info.get("atlas")
                .and_then(Value::as_str)
                .unwrap_or("atlas_0.png"),
            int(&obj, "x").unwrap_or(0),
            int(&obj, "y").unwrap_or(0),
            int(&obj, "w").unwrap_or(0),
            int(&obj, "h").unwrap_or(0),
        )
    } else {
        (symbol.path.as_str(), 0, 0, 0, 0)
    };
    let Some(b) = read(z, name)? else {
        return Ok(None);
    };
    let img = image(&b)?;
    let (w, h) = if atlas.is_some() {
        (w, h)
    } else {
        (img.width() as i64, img.height() as i64)
    };
    if x < 0
        || y < 0
        || w <= 0
        || h <= 0
        || x.saturating_add(w) > img.width() as i64
        || y.saturating_add(h) > img.height() as i64
        || w.saturating_mul(h) > MAX as i64 / 4
    {
        return Ok(None);
    }
    let mut bgra = Vec::with_capacity((w * h * 4) as usize);
    for yy in 0..h {
        for xx in 0..w {
            let x = (x + if flip_x { w - 1 - xx } else { xx }) as u32;
            let y = (y + yy) as u32;
            let p = img.get_pixel(x, y).0;
            bgra.extend([p[2], p[1], p[0], p[3]]);
        }
    }
    Ok(Some(Frame {
        width: w as u32,
        height: h as u32,
        bgra,
        symbol: symbol.name.clone(),
    }))
}
pub fn exact<R: Read + Seek>(reader: R, name: &str, flip_x: bool) -> Result<Option<Frame>> {
    if name.trim().is_empty() {
        return Ok(None);
    }
    let mut z = zip::ZipArchive::new(reader).map_err(|_| Error::Archive)?;
    let (syms, atlas) = read_metadata(&mut z)?;
    let Some(s) = syms.iter().find(|s| s.name.eq_ignore_ascii_case(name)) else {
        return Ok(None);
    };
    frame(&mut z, s, atlas.as_ref(), flip_x)
}
fn ends_num(name: &str) -> bool {
    name.rsplit_once('_')
        .is_some_and(|(_, n)| !n.is_empty() && n.bytes().all(|b| b.is_ascii_digit()))
}
pub fn direction<R: Read + Seek>(reader: R, code: &str, dir: i32) -> Result<Option<Frame>> {
    let mut z = zip::ZipArchive::new(reader).map_err(|_| Error::Archive)?;
    let (syms, atlas) = read_metadata(&mut z)?;
    let prefix =
        format!("{}_{}_", code, if matches!(dir, 1 | 7) { 7 } else { 3 }).to_ascii_lowercase();
    let mut cand = syms
        .iter()
        .filter(|s| s.name.to_ascii_lowercase().starts_with(&prefix) && ends_num(&s.name))
        .collect::<Vec<_>>();
    if cand.is_empty() {
        let code = code.to_ascii_lowercase();
        cand = syms
            .iter()
            .filter(|s| code.trim().is_empty() || s.name.to_ascii_lowercase().starts_with(&code))
            .collect()
    }
    cand.sort_by_key(|s| s.name.to_ascii_lowercase());
    for s in cand {
        if let Some(f) = frame(&mut z, s, atlas.as_ref(), matches!(dir, 1 | 5))? {
            return Ok(Some(f));
        }
    }
    Ok(None)
}
