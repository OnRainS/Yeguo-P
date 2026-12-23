use flate2::{Compression, write::ZlibEncoder};
use std::io::{self, Write};
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct BlankDocument {
    width: u16,
    height: u16,
    mode: ColorMode,
    background: Background,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum ColorMode {
    Rgba,
    GrayAlpha,
    Indexed,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Background {
    Transparent,
    White,
    Black,
}
impl BlankDocument {
    pub fn new(width: i32, height: i32, mode: i32, background: i32) -> Option<Self> {
        if !(1..=65535).contains(&width)
            || !(1..=65535).contains(&height)
            || i64::from(width) * i64::from(height) > 16_777_216
        {
            return None;
        }
        let mode = match mode {
            0 => ColorMode::Rgba,
            1 => ColorMode::GrayAlpha,
            2 => ColorMode::Indexed,
            _ => return None,
        };
        let background = match background {
            0 => Background::Transparent,
            1 => Background::White,
            2 => Background::Black,
            _ => return None,
        };
        Some(Self {
            width: width as u16,
            height: height as u16,
            mode,
            background,
        })
    }
    pub fn encode(self) -> io::Result<Vec<u8>> {
        let depth: u16 = match self.mode {
            ColorMode::Rgba => 32,
            ColorMode::GrayAlpha => 16,
            ColorMode::Indexed => 8,
        };
        let mut doc = Vec::with_capacity(1024);
        u32le(&mut doc, 0);
        u16le(&mut doc, 0xA5E0);
        u16le(&mut doc, 1);
        u16le(&mut doc, self.width);
        u16le(&mut doc, self.height);
        u16le(&mut doc, depth);
        u32le(&mut doc, 1);
        u16le(&mut doc, 100);
        u32le(&mut doc, 0);
        u32le(&mut doc, 0);
        u32le(&mut doc, 0);
        u16le(&mut doc, 256);
        doc.extend([1, 1]);
        doc.resize(128, 0);
        u32le(&mut doc, 0);
        u16le(&mut doc, 0xF1FA);
        u16le(&mut doc, 0);
        u16le(&mut doc, 100);
        u16le(&mut doc, 0);
        u32le(&mut doc, 0);
        chunk(&mut doc, 4, |buf| {
            u16le(buf, 1);
            buf.extend([0, 0]);
            for i in 0u16..=255 {
                let v = if i == 255 {
                    255
                } else {
                    i.saturating_sub(1) as u8
                };
                buf.extend([v; 3]);
            }
            Ok(())
        })?;
        chunk(&mut doc, 0x2004, |buf| {
            u16le(buf, 3);
            for _ in 0..5 {
                u16le(buf, 0)
            }
            buf.extend([255, 0, 0, 0]);
            u16le(buf, 7);
            buf.extend(b"Layer 1");
            Ok(())
        })?;
        let chunks: u16 = if self.background == Background::Transparent {
            2
        } else {
            chunk(&mut doc, 0x2005, |buf| {
                u16le(buf, 0);
                u16le(buf, 0);
                u16le(buf, 0);
                buf.push(255);
                u16le(buf, 2);
                buf.extend([0; 7]);
                u16le(buf, self.width);
                u16le(buf, self.height);
                let white = self.background == Background::White;
                let v = if white { 255 } else { 0 };
                let pixel: Vec<u8> = match self.mode {
                    ColorMode::Indexed => vec![if white { 255 } else { 1 }],
                    ColorMode::GrayAlpha => vec![v, 255],
                    ColorMode::Rgba => vec![v, v, v, 255],
                };
                let row = pixel.repeat(usize::from(self.width));
                let mut z = ZlibEncoder::new(buf, Compression::fast());
                for _ in 0..self.height {
                    z.write_all(&row)?;
                }
                z.finish()?;
                Ok(())
            })?;
            3
        };
        let size = doc.len() as u32;
        set_u32(&mut doc, 0, size);
        set_u32(&mut doc, 128, size - 128);
        doc[134..136].copy_from_slice(&chunks.to_le_bytes());
        set_u32(&mut doc, 140, u32::from(chunks));
        Ok(doc)
    }
}
fn u16le(buf: &mut Vec<u8>, value: u16) {
    buf.extend(value.to_le_bytes());
}
fn u32le(buf: &mut Vec<u8>, value: u32) {
    buf.extend(value.to_le_bytes());
}
fn set_u32(buf: &mut [u8], pos: usize, value: u32) {
    buf[pos..pos + 4].copy_from_slice(&value.to_le_bytes());
}
fn chunk(
    buf: &mut Vec<u8>,
    kind: u16,
    body: impl FnOnce(&mut Vec<u8>) -> io::Result<()>,
) -> io::Result<()> {
    let start = buf.len();
    u32le(buf, 0);
    u16le(buf, kind);
    body(buf)?;
    let length = (buf.len() - start) as u32;
    set_u32(buf, start, length);
    Ok(())
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn bounds() {
        for a in [
            (0, 1, 0, 0),
            (65536, 1, 0, 0),
            (4097, 4096, 0, 0),
            (65535, 65535, 0, 0),
            (1, 1, 3, 0),
            (1, 1, 0, -1),
        ] {
            assert!(BlankDocument::new(a.0, a.1, a.2, a.3).is_none())
        }
        assert!(BlankDocument::new(4096, 4096, 2, 2).is_some());
    }
    #[test]
    fn transparent_has_two_chunks() {
        let doc = BlankDocument::new(2, 3, 0, 0).unwrap().encode().unwrap();
        assert_eq!(&doc[134..136], &2u16.to_le_bytes());
    }
}
