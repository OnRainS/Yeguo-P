use flate2::{Compression, read::ZlibDecoder, write::ZlibEncoder};
use std::{
    collections::HashMap,
    io::{self, Read, Write},
};
const W: usize = 700;
const H: usize = 840;
const BYTES: usize = W * H * 4;
#[derive(Debug)]
pub enum Error {
    InvalidDocument,
    MissingLayer,
    Occupied,
    EmptySketch,
    Compression(io::Error),
}
impl From<io::Error> for Error {
    fn from(v: io::Error) -> Self {
        Self::Compression(v)
    }
}
fn u16(s: &[u8], i: usize) -> Option<u16> {
    Some(u16::from_le_bytes(s.get(i..i + 2)?.try_into().ok()?))
}
fn u32(s: &[u8], i: usize) -> Option<u32> {
    Some(u32::from_le_bytes(s.get(i..i + 4)?.try_into().ok()?))
}
struct Segment<'a> {
    kind: u16,
    body: &'a [u8],
    whole: &'a [u8],
}
/// Preserve every unselected chunk byte-for-byte rather than normalizing ASE.
pub fn split(input: &[u8]) -> Result<Vec<u8>, Error> {
    if input.len() < 144
        || u16(input, 4) != Some(0xa5e0)
        || u16(input, 6) != Some(1)
        || u16(input, 8) != Some(W as u16)
        || u16(input, 10) != Some(H as u16)
        || u16(input, 12) != Some(32)
        || u16(input, 132) != Some(0xf1fa)
        || u32(input, 128).is_none_or(|v| v < 16 || v as usize != input.len() - 128)
    {
        return Err(Error::InvalidDocument);
    }
    let count = u16(input, 134).ok_or(Error::InvalidDocument)? as usize;
    let mut pos = 144;
    let mut chunks = vec![];
    let mut names = vec![];
    for _ in 0..count {
        let size = u32(input, pos).ok_or(Error::InvalidDocument)? as usize;
        let kind = u16(input, pos + 4).ok_or(Error::InvalidDocument)?;
        if size < 6 || size > input.len() - pos {
            return Err(Error::InvalidDocument);
        }
        let body = &input[pos + 6..pos + size];
        if kind == 0x2004 {
            let len = u16(body, 16).ok_or(Error::InvalidDocument)? as usize;
            let name = body.get(18..18 + len).ok_or(Error::InvalidDocument)?;
            names.push(String::from_utf8_lossy(name).into_owned());
        }
        chunks.push(Segment {
            kind,
            body,
            whole: &input[pos..pos + size],
        });
        pos += size;
    }
    if pos != input.len() {
        return Err(Error::InvalidDocument);
    }
    let unique = |name: &str| -> Result<usize, Error> {
        let mut matches = names.iter().enumerate().filter(|(_, n)| n.as_str() == name);
        let i = matches.next().ok_or(Error::MissingLayer)?.0;
        if matches.next().is_some() {
            return Err(Error::MissingLayer);
        }
        Ok(i)
    };
    let sketch = unique("草稿_整体造型_不导出")?;
    let front = unique("绘制_头发前景层")?;
    let back = unique("绘制_头发背景层")?;
    let mut pixels = HashMap::new();
    let mut indexes = HashMap::new();
    // Validate all cels including unrelated layers, as the original does.
    for (i, c) in chunks.iter().enumerate() {
        if c.kind != 0x2005 {
            continue;
        }
        let b = c.body;
        if b.len() < 22
            || u16(b, 7) != Some(2)
            || u16(b, 16) != Some(W as u16)
            || u16(b, 18) != Some(H as u16)
            || u16(b, 2) != Some(0)
            || u16(b, 4) != Some(0)
        {
            return Err(Error::InvalidDocument);
        }
        let layer = u16(b, 0).ok_or(Error::InvalidDocument)? as usize;
        let mut raw = Vec::with_capacity(BYTES);
        ZlibDecoder::new(&b[20..])
            .take((BYTES + 1) as u64)
            .read_to_end(&mut raw)?;
        if raw.len() != BYTES {
            return Err(Error::InvalidDocument);
        }
        if [sketch, front, back].contains(&layer) {
            pixels.insert(layer, raw);
            indexes.insert(layer, i);
        }
    }
    let sketch = pixels.remove(&sketch).ok_or(Error::MissingLayer)?;
    let mut front_pixels = pixels.remove(&front).ok_or(Error::MissingLayer)?;
    let mut back_pixels = pixels.remove(&back).ok_or(Error::MissingLayer)?;
    let mut any = false;
    for y in 0..150 {
        for x in 0..100 {
            if sketch[((320 + y) * W + 315 + x) * 4 + 3] != 0 {
                any = true
            }
            if front_pixels[(y * W + 600 + x) * 4 + 3] != 0
                || back_pixels[((150 + y) * W + 600 + x) * 4 + 3] != 0
            {
                return Err(Error::Occupied);
            }
        }
    }
    if !any {
        return Err(Error::EmptySketch);
    }
    for (target, row) in [(&mut front_pixels, 0), (&mut back_pixels, 150)] {
        for y in 0..150 {
            let a = ((320 + y) * W + 315) * 4;
            let b = ((row + y) * W + 600) * 4;
            target[b..b + 400].copy_from_slice(&sketch[a..a + 400]);
        }
    }
    let mut replacements = HashMap::new();
    for (layer, pixels) in [(front, front_pixels), (back, back_pixels)] {
        let i = *indexes.get(&layer).ok_or(Error::MissingLayer)?;
        let mut z = ZlibEncoder::new(Vec::new(), Compression::default());
        z.write_all(&pixels)?;
        let mut body = chunks[i].body[..20].to_vec();
        body.extend(z.finish()?);
        replacements.insert(i, body);
    }
    let mut out = input[..144].to_vec();
    for (i, c) in chunks.into_iter().enumerate() {
        if let Some(body) = replacements.remove(&i) {
            let size = u32::try_from(body.len() + 6).map_err(|_| Error::InvalidDocument)?;
            out.extend(size.to_le_bytes());
            out.extend(c.kind.to_le_bytes());
            out.extend(body)
        } else {
            out.extend(c.whole)
        }
    }
    let len = u32::try_from(out.len()).map_err(|_| Error::InvalidDocument)?;
    out[..4].copy_from_slice(&len.to_le_bytes());
    out[128..132].copy_from_slice(&(len - 128).to_le_bytes());
    Ok(out)
}
