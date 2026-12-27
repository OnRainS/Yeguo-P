use flate2::{Compression, read::ZlibDecoder, write::ZlibEncoder};
use std::io::{self, Read, Write};
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ReferenceCel {
    pub x: u16,
    pub y: u16,
    pub width: u16,
    pub height: u16,
    pub rgba: Vec<u8>,
}
fn invalid() -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, "invalid reference cel")
}
fn num(b: &[u8], i: usize) -> io::Result<u16> {
    Ok(u16::from_le_bytes(
        b.get(i..i + 2)
            .ok_or_else(invalid)?
            .try_into()
            .map_err(|_| invalid())?,
    ))
}
pub fn decode_reference_cel(body: &[u8]) -> io::Result<ReferenceCel> {
    if num(body, 7)? != 2 {
        return Err(invalid());
    }
    let x = num(body, 2)?;
    let y = num(body, 4)?;
    let width = num(body, 16)?;
    let height = num(body, 18)?;
    if width == 0
        || height == 0
        || u32::from(x) + u32::from(width) > 240
        || u32::from(y) + u32::from(height) > 250
    {
        return Err(invalid());
    }
    let expected = usize::from(width) * usize::from(height) * 4;
    let mut rgba = Vec::with_capacity(expected);
    ZlibDecoder::new(body.get(20..).ok_or_else(invalid)?)
        .take((expected + 1) as u64)
        .read_to_end(&mut rgba)?;
    if rgba.len() != expected {
        return Err(invalid());
    }
    Ok(ReferenceCel {
        x,
        y,
        width,
        height,
        rgba,
    })
}
pub fn encode_reference_cel(
    original: &[u8],
    width: u16,
    height: u16,
    rgba: &[u8],
) -> io::Result<Vec<u8>> {
    if width == 0 || height == 0 || usize::from(width) * usize::from(height) * 4 != rgba.len() {
        return Err(invalid());
    }
    let mut header = original.get(..20).ok_or_else(invalid)?.to_vec();
    header[2..6].fill(0);
    header[16..18].copy_from_slice(&width.to_le_bytes());
    header[18..20].copy_from_slice(&height.to_le_bytes());
    let mut z = ZlibEncoder::new(header, Compression::fast());
    z.write_all(rgba)?;
    z.finish()
}
