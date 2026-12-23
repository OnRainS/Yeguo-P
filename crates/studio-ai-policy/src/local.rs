use crate::{
    palette::{Palette, opaque_palette, parse_gpl},
    policy::{connection, template_context},
};
use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_h5_package::{RgbaImage, encode_png};
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
fn filename(p: &Path) -> io::Result<&str> {
    p.file_stem()
        .and_then(|x| x.to_str())
        .ok_or_else(|| invalid("invalid path"))
}
pub fn read_palette(p: &Path, built_in: bool) -> io::Result<Palette> {
    parse_gpl(filename(p)?, &p.to_string_lossy(), &read_text(p)?, built_in)
}
fn read_text(p: &Path) -> io::Result<String> {
    let b = fs::read(p)?;
    if b.starts_with(&[0xff, 0xfe, 0, 0]) || b.starts_with(&[0, 0, 0xfe, 0xff]) {
        let be = b[0] == 0;
        return Ok(b[4..]
            .as_chunks::<4>()
            .0
            .iter()
            .map(|x| {
                char::from_u32(if be {
                    u32::from_be_bytes(*x)
                } else {
                    u32::from_le_bytes(*x)
                })
                .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect());
    }
    if b.starts_with(&[0xff, 0xfe]) || b.starts_with(&[0xfe, 0xff]) {
        let be = b[0] == 0xfe;
        return Ok(String::from_utf16_lossy(
            &b[2..]
                .as_chunks::<2>()
                .0
                .iter()
                .map(|x| {
                    if be {
                        u16::from_be_bytes([x[0], x[1]])
                    } else {
                        u16::from_le_bytes([x[0], x[1]])
                    }
                })
                .collect::<Vec<_>>(),
        ));
    }
    Ok(String::from_utf8_lossy(&b).into_owned())
}
pub fn load_palettes(dir: &Path, user: bool, built_in: bool) -> io::Result<Vec<Palette>> {
    if !dir.is_dir() {
        return Ok(vec![]);
    }
    let mut result = vec![];
    for item in fs::read_dir(dir)? {
        let path = item?.path();
        if !path.is_file() {
            continue;
        }
        let ext = path
            .extension()
            .and_then(|s| s.to_str())
            .unwrap_or("")
            .to_ascii_lowercase();
        let id = filename(&path)?;
        if user && id.eq_ignore_ascii_case("default") {
            continue;
        }
        if ext == "gpl" {
            if let Ok(p) = read_palette(&path, !user && built_in) {
                result.push(p)
            }
        } else if user && matches!(ext.as_str(), "ase" | "pal" | "col") {
            result.push(opaque_palette(id, &path.to_string_lossy()))
        }
    }
    result.sort_by_key(|p| p.name.to_uppercase());
    Ok(result)
}
pub fn write_json(path: &Path, v: &Value) -> io::Result<()> {
    let tmp = PathBuf::from(format!("{}.tmp", path.display()));
    fs::write(&tmp, serde_json::to_vec(v).map_err(io::Error::other)?)?;
    fs::rename(tmp, path)
}
pub fn start_session(root: &Path, pid: u32) -> io::Result<PathBuf> {
    let base = root.join("Cache").join("PyxelAI");
    let folder = base.join(Uuid::new_v4().simple().to_string());
    fs::create_dir_all(&folder)?;
    write_json(
        &base.join("connection.json"),
        &connection(&folder.to_string_lossy(), pid),
    )?;
    Ok(folder)
}
pub fn stop_session(root: &Path, folder: &Path) -> io::Result<()> {
    let p = root.join("Cache").join("PyxelAI").join("connection.json");
    if let Ok(s) = fs::read(&p)
        && let Ok(v) = serde_json::from_slice::<Value>(&s)
        && v.get("directory").and_then(Value::as_str) == Some(folder.to_string_lossy().as_ref())
    {
        fs::remove_file(p)?
    }
    Ok(())
}
pub struct Claimed {
    pub id: String,
    pub processing: PathBuf,
    pub response: PathBuf,
}
pub fn claim_request(folder: &Path) -> io::Result<Option<Claimed>> {
    let mut candidates = vec![];
    for entry in fs::read_dir(folder)? {
        let p = entry?.path();
        if p.is_file()
            && p.file_name()
                .and_then(|x| x.to_str())
                .is_some_and(|x| x.ends_with(".request.json"))
        {
            candidates.push((p.metadata()?.created()?, p))
        }
    }
    candidates.sort_by_key(|x| x.0);
    let Some((_, p)) = candidates.first() else {
        return Ok(None);
    };
    let id = p
        .file_name()
        .unwrap()
        .to_string_lossy()
        .replace(".request.json", "");
    if id.len() != 32 || !id.bytes().all(|x| x.is_ascii_hexdigit()) {
        fs::rename(p, PathBuf::from(format!("{}.invalid", p.display())))?;
        return Ok(None);
    }
    let processing = PathBuf::from(format!("{}.processing", p.display()));
    if processing.exists() {
        return Err(invalid("Request already claimed"));
    }
    fs::rename(p, &processing)?;
    Ok(Some(Claimed {
        id: id.clone(),
        processing,
        response: folder.join(format!("{id}.response.json")),
    }))
}
pub fn read_request(c: &Claimed) -> io::Result<crate::policy::Request> {
    if c.processing.metadata()?.len() > 262144 {
        return Err(invalid("Request exceeds 256 KiB"));
    }
    crate::policy::parse_request(&fs::read(&c.processing)?)
}
pub fn context(state: &Value, parts: &[&str]) -> Option<Value> {
    let project = state.get("project")?.as_str()?;
    if project.trim().is_empty() {
        return None;
    }
    let p = Path::new(project);
    let ext = p.extension()?.to_str()?.to_ascii_lowercase();
    if !matches!(ext.as_str(), "ase" | "aseprite") {
        return None;
    }
    let m = p.with_extension("yeguo.json");
    if !m.is_file() {
        return None;
    }
    match read_text(&m)
        .and_then(|text| template_context(project, &m.to_string_lossy(), &text, parts))
    {
        Ok(v) => v,
        Err(e) => Some(
            json!({"available":false,"binding":"context-only","error":format!("Template manifest could not be read: {e}")}),
        ),
    }
}
pub fn contact_sheet(width: u32, height: u32, frames: u32, pixels: &[u8]) -> io::Result<Vec<u8>> {
    if !(1..=512).contains(&width)
        || !(1..=512).contains(&height)
        || !(1..=64).contains(&frames)
        || pixels.len() != width as usize * height as usize * frames as usize * 4
    {
        return Err(invalid("invalid frames"));
    }
    let cols = frames.min(8);
    let rows = frames.div_ceil(cols);
    let mut image = RgbaImage::new(width * cols, height * rows);
    let pitch = (width * 4) as usize;
    let dst_pitch = (width * cols * 4) as usize;
    for frame in 0..frames as usize {
        for y in 0..height as usize {
            let src = (frame * height as usize + y) * pitch;
            let dst = (frame / cols as usize * height as usize + y) * dst_pitch
                + frame % cols as usize * pitch;
            image.as_mut()[dst..dst + pitch].copy_from_slice(&pixels[src..src + pitch]);
        }
    }
    encode_png(&image)
}
