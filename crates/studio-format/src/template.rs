use flate2::{Compression, write::ZlibEncoder};
use serde_json::{Value, json};
use std::{
    collections::{HashMap, HashSet},
    io::{self, Write},
};
const WIDTH: usize = 240;
const HEIGHT: usize = 250;
const ATLAS_WIDTH: usize = 700;
const ATLAS_HEIGHT: usize = 840;
#[derive(Clone, Debug)]
pub(crate) struct Chunk {
    pub(crate) kind: u16,
    pub(crate) body: Vec<u8>,
}
#[derive(Debug)]
pub enum ImportError {
    InvalidTemplate,
    InvalidMetadata,
    InvalidAtlas,
    InvalidRegion,
    MissingLayer,
    Io(io::Error),
}
impl From<io::Error> for ImportError {
    fn from(value: io::Error) -> Self {
        Self::Io(value)
    }
}
#[derive(Debug)]
pub struct ImportedTemplate {
    pub ase: Vec<u8>,
    pub manifest: Value,
}
pub(crate) fn u16_at(s: &[u8], i: usize) -> Option<u16> {
    Some(u16::from_le_bytes(s.get(i..i + 2)?.try_into().ok()?))
}
pub(crate) fn u32_at(s: &[u8], i: usize) -> Option<u32> {
    Some(u32::from_le_bytes(s.get(i..i + 4)?.try_into().ok()?))
}
pub(crate) fn u16_push(v: &mut Vec<u8>, n: u16) {
    v.extend(n.to_le_bytes())
}
pub(crate) fn u32_push(v: &mut Vec<u8>, n: u32) {
    v.extend(n.to_le_bytes())
}
fn layer_body(name: &str) -> Result<Vec<u8>, ImportError> {
    let n = u16::try_from(name.len()).map_err(|_| ImportError::InvalidMetadata)?;
    let mut body = vec![];
    u16_push(&mut body, 3);
    body.extend([0; 10]);
    body.push(255);
    body.extend([0; 3]);
    u16_push(&mut body, n);
    body.extend(name.as_bytes());
    Ok(body)
}
pub fn rgba_cel(index: u16, width: u16, height: u16, rgba: &[u8]) -> Result<Vec<u8>, ImportError> {
    if rgba.len() != usize::from(width) * usize::from(height) * 4 {
        return Err(ImportError::InvalidAtlas);
    }
    let mut b = vec![];
    u16_push(&mut b, index);
    b.extend([0; 4]);
    b.push(255);
    u16_push(&mut b, 2);
    b.extend([0; 7]);
    u16_push(&mut b, width);
    u16_push(&mut b, height);
    let mut z = ZlibEncoder::new(b, Compression::fast());
    z.write_all(rgba)?;
    Ok(z.finish()?)
}
fn read_chunks(original: &[u8]) -> Result<Vec<Chunk>, ImportError> {
    if original.len() < 144 || u16_at(original, 4) != Some(0xa5e0) || u16_at(original, 6) != Some(1)
    {
        return Err(ImportError::InvalidTemplate);
    }
    let mut at = 144;
    let mut chunks = vec![];
    while at < original.len() {
        let size = u32_at(original, at).ok_or(ImportError::InvalidTemplate)? as usize;
        if size < 6 || size > original.len() - at {
            return Err(ImportError::InvalidTemplate);
        }
        let kind = u16_at(original, at + 4).ok_or(ImportError::InvalidTemplate)?;
        chunks.push(Chunk {
            kind,
            body: original[at + 6..at + size].to_vec(),
        });
        at += size;
    }
    Ok(chunks)
}
pub(crate) fn write_chunks(buf: &mut Vec<u8>, chunks: &[Chunk]) -> Result<(), ImportError> {
    for c in chunks {
        let size = u32::try_from(c.body.len() + 6).map_err(|_| ImportError::InvalidTemplate)?;
        u32_push(buf, size);
        u16_push(buf, c.kind);
        buf.extend(&c.body)
    }
    Ok(())
}
fn name(v: &Value) -> Result<&str, ImportError> {
    v.get("name")
        .and_then(Value::as_str)
        .ok_or(ImportError::InvalidMetadata)
}
fn numbers(v: &Value) -> Result<Vec<i64>, ImportError> {
    v.as_array()
        .ok_or(ImportError::InvalidRegion)?
        .iter()
        .map(|x| x.as_i64().ok_or(ImportError::InvalidRegion))
        .collect()
}
pub fn import_template(
    original: &[u8],
    mut meta: Value,
    part: &str,
    atlas_width: usize,
    atlas_height: usize,
    atlas_rgba: &[u8],
    atlas_png: &[u8],
) -> Result<ImportedTemplate, ImportError> {
    if meta.get("part").and_then(Value::as_str) != Some(part)
        || meta
            .get("layout")
            .and_then(Value::as_str)
            .ok_or(ImportError::InvalidMetadata)?
            == "compact-reference"
    {
        return Err(ImportError::InvalidMetadata);
    }
    if atlas_width != ATLAS_WIDTH
        || atlas_height != ATLAS_HEIGHT
        || atlas_rgba.len() != ATLAS_WIDTH * ATLAS_HEIGHT * 4
    {
        return Err(ImportError::InvalidAtlas);
    }
    if u16_at(original, 8) != Some(WIDTH as u16)
        || u16_at(original, 10) != Some(HEIGHT as u16)
        || u16_at(original, 12) != Some(32)
    {
        return Err(ImportError::InvalidTemplate);
    }
    let mut chunks = read_chunks(original)?;
    let mut layer_names = vec![];
    for c in &chunks {
        if c.kind == 0x2004 {
            let len = u16_at(&c.body, 16).ok_or(ImportError::InvalidTemplate)? as usize;
            let n = String::from_utf8_lossy(
                c.body
                    .get(18..18 + len)
                    .ok_or(ImportError::InvalidTemplate)?,
            )
            .to_string();
            layer_names.push(n)
        }
    }
    // Preserve separately imported wide sleeves, bypassing export-time arm silhouette mask.
    let mut added_layers = vec![];
    for region in meta
        .get_mut("regions")
        .and_then(Value::as_array_mut)
        .ok_or(ImportError::InvalidMetadata)?
        .iter_mut()
        .filter(|v| v.is_object())
    {
        if region.get("split").and_then(Value::as_str) == Some("arm") {
            let n = format!("{}_手臂", name(region)?);
            let obj = region.as_object_mut().unwrap();
            obj.insert("name".into(), json!(n));
            obj.remove("split");
            obj.remove("mask");
            if !layer_names.contains(&n) {
                layer_names.push(n.clone());
                added_layers.push(json!({"name":n,"export":true}));
                chunks.push(Chunk {
                    kind: 0x2004,
                    body: layer_body(&n)?,
                })
            }
        }
    }
    let layers = meta
        .get_mut("layers")
        .and_then(Value::as_array_mut)
        .ok_or(ImportError::InvalidMetadata)?;
    layers.extend(added_layers);
    let mut pixels: Vec<(String, Vec<u8>)> = vec![];
    let mut lookup = HashMap::new();
    for l in layers.iter().filter(|v| v.is_object()) {
        if l.get("export")
            .and_then(Value::as_bool)
            .ok_or(ImportError::InvalidMetadata)?
        {
            let n = name(l)?.to_string();
            if lookup.insert(n.clone(), pixels.len()).is_some() {
                return Err(ImportError::InvalidMetadata);
            }
            pixels.push((n, vec![0; WIDTH * HEIGHT * 4]));
        }
    }
    let mut targets = HashSet::new();
    for region in meta["regions"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|v| v.is_object())
    {
        let src = numbers(&region["source"])?;
        let dst = numbers(&region["target"])?;
        if src.len() < 4 || dst.len() < 2 {
            return Err(ImportError::InvalidRegion);
        }
        let [x, y, w, h] = [src[0], src[1], src[2], src[3]];
        let [dx, dy] = [dst[0], dst[1]];
        if !targets.insert((dst, w, h)) {
            continue;
        }
        if [x, y, w, h, dx, dy].iter().any(|&v| v < 0)
            || x.saturating_add(w) > WIDTH as i64
            || y.saturating_add(h) > HEIGHT as i64
            || dx.saturating_add(w) > ATLAS_WIDTH as i64
            || dy.saturating_add(h) > ATLAS_HEIGHT as i64
        {
            return Err(ImportError::InvalidRegion);
        }
        let layer = &mut pixels[*lookup.get(name(region)?).ok_or(ImportError::MissingLayer)?].1;
        let [x, y, w, h, dx, dy] = [x, y, w, h, dx, dy].map(|v| v as usize);
        for row in 0..h {
            let a = ((dy + row) * ATLAS_WIDTH + dx) * 4;
            let b = ((y + row) * WIDTH + x) * 4;
            layer[b..b + w * 4].copy_from_slice(&atlas_rgba[a..a + w * 4])
        }
    }
    let mut paint = vec![];
    let mut ids = HashSet::new();
    for (n, p) in pixels {
        let index = layer_names
            .iter()
            .position(|x| x == &n)
            .ok_or(ImportError::MissingLayer)?;
        let index = u16::try_from(index).map_err(|_| ImportError::InvalidTemplate)?;
        ids.insert(index);
        paint.push((index, p))
    }
    chunks.retain(|c| c.kind != 0x2005 || !u16_at(&c.body, 0).is_some_and(|id| ids.contains(&id)));
    for (index, p) in paint {
        chunks.push(Chunk {
            kind: 0x2005,
            body: rgba_cel(index, WIDTH as u16, HEIGHT as u16, &p)?,
        })
    }
    let mut ase = original[..144].to_vec();
    write_chunks(&mut ase, &chunks)?;
    let len = u32::try_from(ase.len()).map_err(|_| ImportError::InvalidTemplate)?;
    let count = u16::try_from(chunks.len()).map_err(|_| ImportError::InvalidTemplate)?;
    ase[..4].copy_from_slice(&len.to_le_bytes());
    ase[128..132].copy_from_slice(&(len - 128).to_le_bytes());
    ase[134..136].copy_from_slice(&count.to_le_bytes());
    ase[140..144].copy_from_slice(&u32::from(count).to_le_bytes());
    let m = meta.as_object_mut().ok_or(ImportError::InvalidMetadata)?;
    m.remove("motionExpansion");
    m.insert("baseAtlasPng".into(), json!(base64(atlas_png)));
    m.insert("importMode".into(), json!("classified-atlas-v1"));
    Ok(ImportedTemplate {
        ase,
        manifest: meta,
    })
}
fn base64(bytes: &[u8]) -> String {
    const TABLE: &[u8] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity(bytes.len().div_ceil(3) * 4);
    for b in bytes.chunks(3) {
        let n = (u32::from(b[0]) << 16)
            | (u32::from(*b.get(1).unwrap_or(&0)) << 8)
            | u32::from(*b.get(2).unwrap_or(&0));
        out.push(TABLE[((n >> 18) & 63) as usize] as char);
        out.push(TABLE[((n >> 12) & 63) as usize] as char);
        out.push(if b.len() > 1 {
            TABLE[((n >> 6) & 63) as usize] as char
        } else {
            '='
        });
        out.push(if b.len() > 2 {
            TABLE[(n & 63) as usize] as char
        } else {
            '='
        });
    }
    out
}
// StudioAnimationImporter combines generated single-frame ASE imports. Keep all
// chunks of frame 0; later frames carry only cels. No compression re-encoding.
pub fn combine_animation(frames: &[(&[u8], u16)]) -> Result<Vec<u8>, ImportError> {
    if frames.is_empty() || frames.len() > 256 || frames.iter().any(|(_, d)| *d < 10) {
        return Err(ImportError::InvalidTemplate);
    }
    let mut ase = frames[0]
        .0
        .get(..128)
        .ok_or(ImportError::InvalidTemplate)?
        .to_vec();
    for (i, (input, duration)) in frames.iter().enumerate() {
        let mut chunks = read_chunks(input)?;
        if i != 0 {
            chunks.retain(|c| c.kind == 0x2005)
        }
        let size = chunks
            .iter()
            .try_fold(16usize, |n, c| n.checked_add(c.body.len() + 6))
            .and_then(|n| u32::try_from(n).ok())
            .ok_or(ImportError::InvalidTemplate)?;
        let len = u16::try_from(chunks.len()).map_err(|_| ImportError::InvalidTemplate)?;
        u32_push(&mut ase, size);
        u16_push(&mut ase, 0xf1fa);
        u16_push(&mut ase, len);
        u16_push(&mut ase, *duration);
        u16_push(&mut ase, 0);
        u32_push(&mut ase, u32::from(len));
        write_chunks(&mut ase, &chunks)?;
    }
    let len = u32::try_from(ase.len()).map_err(|_| ImportError::InvalidTemplate)?;
    ase[..4].copy_from_slice(&len.to_le_bytes());
    ase[6..8].copy_from_slice(&(frames.len() as u16).to_le_bytes());
    ase[16..18].copy_from_slice(&frames[0].1.to_le_bytes());
    Ok(ase)
}
