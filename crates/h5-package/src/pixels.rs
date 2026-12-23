use super::*;
pub use image::RgbaImage;
use image::{ExtendedColorType, ImageEncoder, ImageReader, Rgba};
pub fn decode_image(bytes: &[u8]) -> io::Result<RgbaImage> {
    let make = || ImageReader::new(Cursor::new(bytes)).with_guessed_format();
    let (w, h) = make()?.into_dimensions().map_err(io::Error::other)?;
    if w == 0 || h == 0 || w > 8192 || h > 8192 || u64::from(w) * u64::from(h) > 16_000_000 {
        return Err(invalid("image dimensions exceed bounds"));
    }
    let mut img = make()?.decode().map_err(io::Error::other)?.into_rgba8();
    for p in img.pixels_mut() {
        normalize(p)
    }
    Ok(img)
}
fn normalize(p: &mut Rgba<u8>) {
    let a = p[3] as u32;
    if a == 0 {
        *p = Rgba([0, 0, 0, 0]);
        return;
    }
    if a == 255 {
        return;
    }
    for c in &mut p.0[..3] {
        let pre = (u32::from(*c) * a + 127) / 255;
        *c = ((pre * 255 + a / 2) / a).min(255) as u8;
    }
}
pub fn encode_png(img: &RgbaImage) -> io::Result<Vec<u8>> {
    let mut v = Vec::new();
    image::codecs::png::PngEncoder::new(&mut v)
        .write_image(
            img.as_raw(),
            img.width(),
            img.height(),
            ExtendedColorType::Rgba8,
        )
        .map_err(io::Error::other)?;
    Ok(v)
}
pub fn crop(img: &RgbaImage, x: u32, y: u32, w: u32, h: u32) -> io::Result<RgbaImage> {
    if w == 0
        || h == 0
        || x.checked_add(w).is_none_or(|v| v > img.width())
        || y.checked_add(h).is_none_or(|v| v > img.height())
    {
        return Err(invalid("atlas crop outside image"));
    }
    Ok(image::imageops::crop_imm(img, x, y, w, h).to_image())
}
pub fn flip(img: &RgbaImage) -> RgbaImage {
    image::imageops::flip_horizontal(img)
}
pub fn nearest(img: &RgbaImage, w: u32, h: u32) -> RgbaImage {
    RgbaImage::from_fn(w, h, |x, y| {
        // Skia nearest chooses the lower coordinate on exact pixel-boundary ties.
        let sx = ((u64::from(2 * x + 1) * u64::from(img.width()) - 1) / (2 * u64::from(w))) as u32;
        let sy = ((u64::from(2 * y + 1) * u64::from(img.height()) - 1) / (2 * u64::from(h))) as u32;
        *img.get_pixel(sx, sy)
    })
}
pub fn fit(img: &RgbaImage) -> RgbaImage {
    let scale = (160.0 / f64::from(img.width()))
        .min(160.0 / f64::from(img.height()))
        .min(1.0);
    let w = (f64::from(img.width()) * scale).round_ties_even().max(1.0) as u32;
    let h = (f64::from(img.height()) * scale).round_ties_even().max(1.0) as u32;
    nearest(img, w, h)
}
pub fn apply_alpha(img: &mut RgbaImage, alpha: &RgbaImage) {
    for y in 0..img.height().min(alpha.height()) {
        for x in 0..img.width().min(alpha.width()) {
            let p = img.get_pixel_mut(x, y);
            p[3] = alpha.get_pixel(x, y)[0];
            normalize(p)
        }
    }
}
pub fn masked(mut img: RgbaImage) -> RgbaImage {
    for p in img.pixels_mut() {
        if p.0 == [255, 255, 255, 255] {
            *p = Rgba([0, 0, 0, 0])
        }
    }
    img
}
