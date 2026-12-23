use std::io::Read;
const MAX_BYTES: usize = 64 * 1024 * 1024;
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Error {
    TooShort,
    UnsupportedZws,
    Signature,
    Zlib,
    Length,
    Limit,
    Truncated,
    UnsupportedAbc,
}
pub type Result<T> = std::result::Result<T, Error>;
fn inflate_zlib(raw: &[u8], limit: usize) -> Result<Vec<u8>> {
    if raw.len() < 6
        || raw[0] & 15 != 8
        || !((raw[0] as u16 * 256 + raw[1] as u16).is_multiple_of(31))
    {
        return Err(Error::Zlib);
    }
    let mut out = Vec::new();
    flate2::read::DeflateDecoder::new(&raw[2..raw.len() - 4])
        .take(limit as u64 + 1)
        .read_to_end(&mut out)
        .map_err(|_| Error::Zlib)?;
    if out.len() > limit {
        return Err(Error::Limit);
    }
    Ok(out)
}
pub fn decompress(raw: &[u8]) -> Result<Vec<u8>> {
    if raw.len() < 8 {
        return Err(Error::TooShort);
    }
    if raw.len() > MAX_BYTES {
        return Err(Error::Limit);
    }
    match &raw[..3] {
        b"FWS" => Ok(raw.to_vec()),
        b"ZWS" => Err(Error::UnsupportedZws),
        b"CWS" => {
            let declared = u32::from_le_bytes(raw[4..8].try_into().unwrap()) as usize;
            let data = inflate_zlib(&raw[8..], MAX_BYTES - 8)?;
            let mut out = raw[..8].to_vec();
            out[0] = b'F';
            out.extend(data);
            if declared >= 8 && out.len() != declared {
                return Err(Error::Length);
            }
            Ok(out)
        }
        _ => Err(Error::Signature),
    }
}
#[derive(Debug, Clone, Copy)]
pub struct Tag<'a> {
    pub code: u16,
    pub data: &'a [u8],
}
pub fn tags(swf: &[u8]) -> Vec<Tag<'_>> {
    let mut out = vec![];
    if swf.len() < 12 {
        return out;
    }
    let nbits = (swf[8] >> 3) as usize & 31;
    let mut p = 8 + (5 + nbits * 4).div_ceil(8) + 4;
    while p + 2 <= swf.len() {
        let h = u16::from_le_bytes(swf[p..p + 2].try_into().unwrap());
        p += 2;
        let code = h >> 6;
        let mut len = (h & 63) as usize;
        if len == 63 {
            if p + 4 > swf.len() {
                break;
            }
            len = u32::from_le_bytes(swf[p..p + 4].try_into().unwrap()) as usize;
            p += 4
        }
        if len > i32::MAX as usize || len > swf.len() - p {
            break;
        }
        out.push(Tag {
            code,
            data: &swf[p..p + len],
        });
        p += len;
        if code == 0 {
            break;
        }
    }
    out
}
fn u16at(b: &[u8], i: usize) -> u16 {
    u16::from_le_bytes(b[i..i + 2].try_into().unwrap())
}
fn ends_num(name: &str) -> bool {
    let Some((_, n)) = name.rsplit_once('_') else {
        return false;
    };
    !n.is_empty() && n.bytes().all(|b| b.is_ascii_digit())
}
fn furniture_name(name: &str) -> bool {
    let mut parts = name.rsplit('_');
    let n = parts.next().unwrap_or("");
    let dir = parts.next().unwrap_or("");
    parts.next().is_some()
        && !n.is_empty()
        && n.bytes().all(|b| b.is_ascii_digit())
        && matches!(dir, "1" | "3" | "5" | "7")
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Frame {
    pub width: u16,
    pub height: u16,
    pub bgra: Vec<u8>,
    pub symbol: String,
}
#[derive(Debug)]
pub struct Bitmaps<'a> {
    images: Vec<(u16, Tag<'a>)>,
    symbols: Vec<(u16, String)>,
}
fn upsert<T>(items: &mut Vec<(u16, T)>, id: u16, v: T) {
    if let Some(x) = items.iter_mut().find(|x| x.0 == id) {
        x.1 = v
    } else {
        items.push((id, v))
    }
}
pub fn bitmap_symbols(swf: &[u8]) -> Bitmaps<'_> {
    let mut images = vec![];
    let mut symbols = vec![];
    for t in tags(swf) {
        if matches!(t.code, 20 | 36) && t.data.len() >= 7 {
            let id = u16at(t.data, 0);
            if id > 0 {
                upsert(&mut images, id, t)
            }
        } else if t.code == 76 && t.data.len() >= 2 {
            let count = u16at(t.data, 0);
            let mut p = 2;
            for _ in 0..count {
                if p + 2 > t.data.len() {
                    break;
                }
                let id = u16at(t.data, p);
                p += 2;
                let n = t.data[p..]
                    .iter()
                    .position(|b| *b == 0)
                    .unwrap_or(t.data.len() - p);
                let name = String::from_utf8_lossy(&t.data[p..p + n]).into_owned();
                p += (n + 1).min(t.data.len() - p);
                if id > 0 {
                    upsert(&mut symbols, id, name)
                }
            }
        }
    }
    Bitmaps { images, symbols }
}
pub fn decode_bitmap(t: Tag<'_>, symbol: String) -> Result<Option<Frame>> {
    if !matches!(t.code, 20 | 36) || t.data.len() < 8 || t.data[2] != 5 {
        return Ok(None);
    }
    let w = u16at(t.data, 3);
    let h = u16at(t.data, 5);
    if w == 0 || h == 0 {
        return Ok(None);
    }
    let need = w as usize * h as usize * 4;
    if need > MAX_BYTES {
        return Err(Error::Limit);
    }
    let raw = inflate_zlib(&t.data[7..], MAX_BYTES)?;
    if raw.len() < need {
        return Ok(None);
    }
    let mut bgra = Vec::with_capacity(need);
    for s in raw[..need].as_chunks::<4>().0 {
        bgra.extend([s[3], s[2], s[1], if t.code == 36 { s[0] } else { 255 }])
    }
    Ok(Some(Frame {
        width: w,
        height: h,
        bgra,
        symbol,
    }))
}
pub fn flip(frame: &mut Frame) {
    let w = frame.width as usize;
    for row in frame.bgra.chunks_exact_mut(w * 4) {
        for x in 0..w / 2 {
            for k in 0..4 {
                row.swap(x * 4 + k, (w - 1 - x) * 4 + k)
            }
        }
    }
}
impl Bitmaps<'_> {
    pub fn max_furniture_size(&self) -> Option<(u16, u16)> {
        let bm = self
            .images
            .iter()
            .filter_map(|(id, t)| {
                let w = u16at(t.data, 3);
                let h = u16at(t.data, 5);
                (w > 0 && h > 0).then_some((*id, w, h))
            })
            .collect::<Vec<_>>();
        let syms = self
            .symbols
            .iter()
            .filter(|(_, n)| furniture_name(n))
            .map(|(id, _)| *id)
            .collect::<Vec<_>>();
        let mut selected = bm
            .iter()
            .filter(|(id, _, _)| syms.is_empty() || syms.contains(id))
            .collect::<Vec<_>>();
        if selected.is_empty() && bm.len() == 1 {
            selected.push(&bm[0])
        }
        if selected.is_empty() {
            None
        } else {
            Some((
                selected.iter().map(|x| x.1).max()?,
                selected.iter().map(|x| x.2).max()?,
            ))
        }
    }
    fn select(
        &self,
        candidates: impl IntoIterator<Item = (u16, String)>,
        flip_x: bool,
    ) -> Result<Option<Frame>> {
        for (id, name) in candidates {
            if let Some((_, tag)) = self.images.iter().find(|x| x.0 == id)
                && let Some(mut f) = decode_bitmap(*tag, name)?
            {
                if flip_x {
                    flip(&mut f)
                }
                return Ok(Some(f));
            }
        }
        Ok(None)
    }
    pub fn symbol(&self, name: &str, flip_x: bool) -> Result<Option<Frame>> {
        if name.trim().is_empty() {
            return Ok(None);
        }
        self.select(self.symbols.iter().filter(|x| x.1 == name).cloned(), flip_x)
    }
    pub fn furniture(
        &self,
        code: &str,
        dir: i32,
        mode: Option<i32>,
        symmetric: bool,
        step: i32,
    ) -> Result<Option<Frame>> {
        if let Some(mode) = mode {
            let dir = if matches!(dir, 1 | 3 | 5 | 7) { dir } else { 3 };
            if dir != 3 && mode != 4 && !(dir == 5 && matches!(mode, 1 | 2)) {
                return Ok(None);
            }
            let flip = (dir == 5 && (mode == 1 || symmetric)) || (dir == 1 && symmetric);
            let requested = if flip {
                if dir == 1 { 7 } else { 3 }
            } else {
                dir
            };
            let prefix = format!("{code}_{requested}_");
            let exact = format!("{prefix}{:02}", step.max(1));
            let mut cand = self
                .symbols
                .iter()
                .filter(|x| x.1 == exact)
                .cloned()
                .collect::<Vec<_>>();
            if cand.is_empty() && step > 1 && matches!(requested, 3 | 7) {
                let fallback = format!("{prefix}01");
                cand = self
                    .symbols
                    .iter()
                    .filter(|x| x.1 == fallback)
                    .cloned()
                    .collect()
            }
            return self.select(cand, flip);
        }
        let prefix =
            format!("{}_{}_", code, if matches!(dir, 1 | 7) { 7 } else { 3 }).to_ascii_lowercase();
        let mut cand = self
            .symbols
            .iter()
            .filter(|x| x.1.to_ascii_lowercase().starts_with(&prefix) && ends_num(&x.1))
            .cloned()
            .collect::<Vec<_>>();
        if cand.is_empty() {
            cand = self
                .symbols
                .iter()
                .filter(|x| furniture_name(&x.1))
                .cloned()
                .collect()
        }
        cand.sort_by_key(|x| x.1.to_ascii_lowercase());
        self.select(cand, matches!(dir, 1 | 5))
    }
}
pub fn abc_data(t: Tag<'_>) -> Option<&[u8]> {
    if t.code != 82 || t.data.len() <= 5 {
        return None;
    };
    let n = t.data[4..].iter().position(|b| *b == 0)?;
    Some(&t.data[5 + n..])
}
pub mod abc;

pub mod text;
