pub use image::RgbaImage;
use image::{ColorType, ExtendedColorType, ImageEncoder, ImageFormat, ImageReader, Limits, Rgba};
use std::io::{self, Cursor};
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Clone, Copy, Debug)]
pub struct DecodeLimits {
    pub max_width: u32,
    pub max_height: u32,
    pub max_pixels: u64,
    pub max_input_bytes: usize,
    pub max_alloc_bytes: u64,
}
impl DecodeLimits {
    pub const RESOURCE: Self = Self {
        max_width: 8192,
        max_height: 8192,
        max_pixels: 16_000_000,
        max_input_bytes: 128 * 1024 * 1024,
        max_alloc_bytes: 256 * 1024 * 1024,
    };
    pub const STUDIO: Self = Self {
        max_width: 65535,
        max_height: 65535,
        max_pixels: 16_777_216,
        max_input_bytes: 128 * 1024 * 1024,
        max_alloc_bytes: 256 * 1024 * 1024,
    };
    fn reader(self, bytes: &[u8]) -> io::Result<ImageReader<Cursor<&[u8]>>> {
        if bytes.len() > self.max_input_bytes {
            return Err(invalid("image bytes exceed bounds"));
        }
        let mut r = ImageReader::new(Cursor::new(bytes)).with_guessed_format()?;
        if !matches!(
            r.format(),
            Some(
                ImageFormat::Png
                    | ImageFormat::Jpeg
                    | ImageFormat::Gif
                    | ImageFormat::Bmp
                    | ImageFormat::WebP
            )
        ) {
            return Err(invalid("unsupported image format"));
        }
        let mut l = Limits::default();
        l.max_image_width = Some(self.max_width);
        l.max_image_height = Some(self.max_height);
        l.max_alloc = Some(self.max_alloc_bytes);
        r.limits(l);
        Ok(r)
    }
}
/// Resource package decoder preserves validated legacy Skia output.
pub fn decode_image(bytes: &[u8]) -> io::Result<RgbaImage> {
    decode(bytes, DecodeLimits::RESOURCE, true)
}
/// Studio reference files use the existing larger single-axis bounds.
pub fn decode_studio(bytes: &[u8]) -> io::Result<RgbaImage> {
    decode(bytes, DecodeLimits::STUDIO, true)
}
/// The raw strategy is explicit and may be used for new non-legacy formats.
pub fn decode_raw(bytes: &[u8], limits: DecodeLimits) -> io::Result<RgbaImage> {
    decode(bytes, limits, false)
}
fn decode(bytes: &[u8], limits: DecodeLimits, legacy: bool) -> io::Result<RgbaImage> {
    let (w, h) = limits
        .reader(bytes)?
        .into_dimensions()
        .map_err(io::Error::other)?;
    if w == 0
        || h == 0
        || w > limits.max_width
        || h > limits.max_height
        || u64::from(w) * u64::from(h) > limits.max_pixels
    {
        return Err(invalid("image dimensions exceed bounds"));
    }
    let reader = limits.reader(bytes)?;
    let format = reader.format();
    let decoded = reader.decode().map_err(io::Error::other)?;
    if decoded.width() != w || decoded.height() != h {
        return Err(invalid("decoded size mismatch"));
    }
    let mut img = if legacy
        && matches!(
            decoded.color(),
            ColorType::L16 | ColorType::La16 | ColorType::Rgb16 | ColorType::Rgba16
        ) {
        let pixels = decoded
            .into_rgba16()
            .into_raw()
            .into_iter()
            .map(|v| (v >> 8) as u8)
            .collect();
        RgbaImage::from_raw(w, h, pixels).ok_or_else(|| invalid("decoded pixel count"))?
    } else {
        decoded.into_rgba8()
    };
    if legacy {
        for p in img.pixels_mut() {
            normalize_format(p, format == Some(ImageFormat::WebP));
        }
    }
    Ok(img)
}
// Actual frozen Skia byte oracle established format-specific premultiply and fixed-24 inverse.
fn normalize_format(p: &mut Rgba<u8>, webp: bool) {
    let a = u64::from(p[3]);
    if a == 0 {
        *p = Rgba([0; 4]);
        return;
    }
    if a == 255 {
        return;
    }
    let scale = ((255u64 << 24) + a / 2) / a;
    for c in &mut p.0[..3] {
        let product = u64::from(*c) * a;
        let pre = (product + if webp { 0 } else { 127 }) / 255;
        *c = ((pre * scale + (1 << 23)) >> 24).min(255) as u8;
    }
}
fn normalize(p: &mut Rgba<u8>) {
    normalize_format(p, false)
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
/// Skia PNG encoder uses skcms float32 inverse on premultiplied channel bytes.
pub fn skcms_unpremul(mut p: [u8; 4]) -> [u8; 4] {
    if p[3] == 0 {
        return [0; 4];
    }
    let unit = 1.0f32 / 255.0;
    let inv = 1.0f32 / (f32::from(p[3]) * unit);
    for c in &mut p[..3] {
        *c = (((f32::from(*c) * unit) * inv) * 255.0 + 0.5)
            .floor()
            .clamp(0.0, 255.0) as u8;
    }
    p
}
/// Restores the original premul bytes from GetPixel-normalized RGBA before Skia PNG inverse.
pub fn normalize_skia_png(img: &mut RgbaImage) {
    for p in img.pixels_mut() {
        let a = u32::from(p[3]);
        let mut pre = p.0;
        for c in &mut pre[..3] {
            *c = ((u32::from(*c) * a + 127) / 255) as u8;
        }
        p.0 = skcms_unpremul(pre);
    }
}
/// Only for legacy SKImage.Encode(Png) output; raw PNG encoder remains unchanged.
pub fn encode_skia_png(image: &RgbaImage) -> io::Result<Vec<u8>> {
    let mut image = image.clone();
    normalize_skia_png(&mut image);
    encode_png(&image)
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
