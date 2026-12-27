mod codec;
pub use yeguo_raster as pixels;
mod previews;
pub use codec::*;
pub use pixels::{
    RgbaImage, apply_alpha, crop, decode_image, encode_png, fit, flip, masked, nearest,
};
pub use previews::*;
use regex::Regex;
use serde_json::{Value, json};
use std::collections::{BTreeMap, HashSet};
use std::fs::{self, File};
use std::io::{self, Cursor, Read, Seek, Write};
use std::path::{Path, PathBuf};
use std::sync::OnceLock;
use uuid::Uuid;
use zip::{CompressionMethod, ZipArchive, ZipWriter, write::SimpleFileOptions};

fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
fn missing(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::NotFound, s)
}
const MAX_PACKAGE: u64 = 128 * 1024 * 1024;
const MAX_ENTRY: u64 = 64 * 1024 * 1024;
const MAX_TOTAL: u64 = 256 * 1024 * 1024;
fn safe_path(s: &str) -> bool {
    !s.trim().is_empty()
        && !s.contains(['\\', ':', '\0'])
        && s.split('/').all(|x| !x.is_empty() && x != "." && x != "..")
}
fn archive<R: Read + Seek>(mut reader: R) -> io::Result<ZipArchive<R>> {
    if reader.seek(io::SeekFrom::End(0))? > MAX_PACKAGE {
        return Err(invalid("package exceeds 128 MiB"));
    }
    reader.rewind()?;
    let mut z = ZipArchive::new(reader)?;
    if z.len() > 2048 {
        return Err(invalid("too many ZIP entries"));
    }
    let mut sum = 0u64;
    let mut names = HashSet::new();
    for i in 0..z.len() {
        let e = z.by_index(i)?;
        let n = e.name();
        if !safe_path(n.trim_end_matches('/')) || !names.insert(n.to_owned()) {
            return Err(invalid("unsafe or duplicate ZIP entry"));
        }
        sum = sum
            .checked_add(e.size())
            .ok_or_else(|| invalid("ZIP size overflow"))?;
        if e.size() > MAX_ENTRY || sum > MAX_TOTAL {
            return Err(invalid("ZIP extraction bound exceeded"));
        }
    }
    Ok(z)
}
fn entry<R: Read + Seek>(z: &mut ZipArchive<R>, name: &str) -> io::Result<Option<Vec<u8>>> {
    if !safe_path(name) {
        return Err(invalid("unsafe entry reference"));
    }
    match z.by_name(name) {
        Ok(mut e) => {
            let mut v = Vec::with_capacity(e.size() as usize);
            e.read_to_end(&mut v)?;
            Ok(Some(v))
        }
        Err(zip::result::ZipError::FileNotFound) => Ok(None),
        Err(e) => Err(e.into()),
    }
}
fn has<R: Read + Seek>(z: &mut ZipArchive<R>, name: &str) -> bool {
    safe_path(name) && z.by_name(name).is_ok()
}
fn read_json<R: Read + Seek>(z: &mut ZipArchive<R>, name: &str) -> io::Result<Value> {
    let bytes = entry(z, name)?.ok_or_else(|| missing(name))?;
    let text = decode_text(&bytes)?;
    let v: Value = serde_json::from_str(&text).map_err(io::Error::other)?;
    if !v.is_object() {
        return Err(invalid("expected JSON object"));
    }
    Ok(v)
}
fn decode_text(b: &[u8]) -> io::Result<String> {
    if let Some(s) = b.strip_prefix(&[0xef, 0xbb, 0xbf]) {
        return String::from_utf8(s.to_vec()).map_err(io::Error::other);
    }
    let decode16 = |b: &[u8], little: bool| -> io::Result<String> {
        if !b.len().is_multiple_of(2) {
            return Err(invalid("invalid UTF16"));
        }
        String::from_utf16(
            &b.as_chunks::<2>()
                .0
                .iter()
                .map(|x| {
                    if little {
                        u16::from_le_bytes([x[0], x[1]])
                    } else {
                        u16::from_be_bytes([x[0], x[1]])
                    }
                })
                .collect::<Vec<_>>(),
        )
        .map_err(io::Error::other)
    };
    if let Some(s) = b.strip_prefix(&[0xff, 0xfe]) {
        return decode16(s, true);
    }
    if let Some(s) = b.strip_prefix(&[0xfe, 0xff]) {
        return decode16(s, false);
    }
    String::from_utf8(b.to_vec()).map_err(io::Error::other)
}
fn strval(v: &Value) -> Option<String> {
    match v {
        Value::String(s) => Some(s.clone()),
        Value::Number(n) => Some(n.to_string()),
        Value::Bool(b) => Some(b.to_string()),
        _ => None,
    }
}
fn int(v: &Value) -> Option<i64> {
    v.as_i64().or_else(|| v.as_str()?.parse().ok())
}
fn objects(v: &Value) -> impl Iterator<Item = &Value> {
    v.as_array().into_iter().flatten().filter(|v| v.is_object())
}
fn nonblank(v: &Value) -> Option<String> {
    strval(v).filter(|s| !s.trim().is_empty())
}
fn code_regex() -> &'static Regex {
    static R: OnceLock<Regex> = OnceLock::new();
    R.get_or_init(|| {
        Regex::new(
            r"(?i)(?<code>[mfu]_(?<part>cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)\d+)",
        )
        .unwrap()
    })
}
fn write_bytes<W: Write + Seek>(z: &mut ZipWriter<W>, name: &str, bytes: &[u8]) -> io::Result<()> {
    if !safe_path(name) {
        return Err(invalid("unsafe output entry name"));
    }
    z.start_file(
        name,
        SimpleFileOptions::default().compression_method(CompressionMethod::Deflated),
    )?;
    z.write_all(bytes)
}
fn write_json<W: Write + Seek>(
    z: &mut ZipWriter<W>,
    name: &str,
    v: &Value,
    pretty: bool,
) -> io::Result<()> {
    let b = if pretty {
        serde_json::to_vec_pretty(v)
    } else {
        serde_json::to_vec(v)
    }
    .map_err(io::Error::other)?;
    write_bytes(z, name, &b)
}
fn atomic_output(path: &Path, f: impl FnOnce(File) -> io::Result<()>) -> io::Result<()> {
    if path.exists() {
        return Err(io::Error::new(
            io::ErrorKind::AlreadyExists,
            "destination exists",
        ));
    }
    let mut tmp = path.as_os_str().to_owned();
    tmp.push(format!(".{}.tmp", Uuid::new_v4().simple()));
    let tmp = PathBuf::from(tmp);
    let result = (|| {
        f(fs::OpenOptions::new()
            .read(true)
            .write(true)
            .create_new(true)
            .open(&tmp)?)?;
        if path.exists() {
            return Err(io::Error::new(
                io::ErrorKind::AlreadyExists,
                "destination exists",
            ));
        }
        fs::rename(&tmp, path)
    })();
    let _ = fs::remove_file(tmp);
    result
}
#[cfg(test)]
mod tests;
