use image::Rgba;
use yeguo_h5_package::{RgbaImage, nearest};
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Rect {
    pub left: f32,
    pub top: f32,
    pub right: f32,
    pub bottom: f32,
}
pub fn is_cutout(pixel: Rgba<u8>) -> bool {
    pixel.0 == [255, 255, 255, 255]
}
pub fn uses_body_mask(part: &str, use_mask: bool) -> bool {
    use_mask && matches!(part, "clot" | "coat" | "cset")
}
fn pre(p: Rgba<u8>) -> [u8; 4] {
    let a = u32::from(p[3]);
    let mut out = p.0;
    for c in &mut out[..3] {
        *c = ((u32::from(*c) * a + 127) / 255) as u8;
    }
    out
}
fn unpre(p: [u8; 4]) -> Rgba<u8> {
    if p[3] == 0 {
        return Rgba([0; 4]);
    }
    // Match Skia's skcms PNG encoder: normalize bytes with a float32 factor,
    // multiply by the alpha reciprocal, then scale and round back to bytes.
    // Unlike GetPixel's integer helper, these operations have float32 rounding.
    let unit = 1.0f32 / 255.0;
    let inverse = 1.0 / (f32::from(p[3]) * unit);
    let mut out = p;
    for c in &mut out[..3] {
        *c = (((f32::from(*c) * unit) * inverse) * 255.0 + 0.5) as u8;
    }
    Rgba(out)
}
pub fn normalize_png(img: &mut RgbaImage) {
    for pixel in img.pixels_mut() {
        *pixel = unpre(pre(*pixel));
    }
}
fn over(dst: &mut [u8; 4], src: [u8; 4]) {
    let inverse = 256 - u32::from(src[3]);
    for (d, s) in dst.iter_mut().zip(src) {
        *d = (u32::from(s) + ((u32::from(*d) * inverse) >> 8)).min(255) as u8;
    }
}
/// Premultiplied canvas; compositing multiple layers never round-trips alpha between draws.
pub struct Canvas {
    width: u32,
    height: u32,
    pixels: Vec<[u8; 4]>,
}
impl Canvas {
    pub fn new(w: u32, h: u32) -> Self {
        Self {
            width: w,
            height: h,
            pixels: vec![[0; 4]; w as usize * h as usize],
        }
    }
    pub fn from_image(img: &RgbaImage) -> Self {
        Self {
            width: img.width(),
            height: img.height(),
            pixels: img.pixels().map(|p| pre(*p)).collect(),
        }
    }
    pub fn finish(self) -> RgbaImage {
        RgbaImage::from_fn(self.width, self.height, |x, y| {
            unpre(self.pixels[(y * self.width + x) as usize])
        })
    }
    fn paint(&mut self, x: u32, y: u32, p: Rgba<u8>, white_mask: bool) {
        let dst = &mut self.pixels[(y * self.width + x) as usize];
        if white_mask && is_cutout(p) {
            *dst = [0; 4]
        } else {
            over(dst, pre(p))
        }
    }
    pub fn draw(&mut self, img: &RgbaImage, left: i32, top: i32, white_mask: bool) {
        for (x, y, p) in img.enumerate_pixels() {
            let dx = i64::from(left) + i64::from(x);
            let dy = i64::from(top) + i64::from(y);
            if dx >= 0 && dy >= 0 && dx < i64::from(self.width) && dy < i64::from(self.height) {
                self.paint(dx as u32, dy as u32, *p, white_mask)
            }
        }
    }
    pub fn draw_nearest(
        &mut self,
        img: &RgbaImage,
        left: i32,
        top: i32,
        w: u32,
        h: u32,
        white_mask: bool,
    ) {
        if w > 0 && h > 0 && img.width() > 0 && img.height() > 0 {
            self.draw(&nearest(img, w, h), left, top, white_mask)
        }
    }
    /// SKCanvas nearest-neighbor centered fractional destination. Source coordinates tied
    /// exactly at integer edges select the lower pixel, as on the original Skia path.
    pub fn draw_rect(&mut self, img: &RgbaImage, d: Rect, white_mask: bool) {
        let w = d.right - d.left;
        let h = d.bottom - d.top;
        if w <= 0.0 || h <= 0.0 || img.width() == 0 || img.height() == 0 {
            return;
        }
        let left = (d.left + 0.5).floor().max(0.0) as u32;
        let top = (d.top + 0.5).floor().max(0.0) as u32;
        let right = (d.right + 0.5).floor().max(0.0).min(self.width as f32) as u32;
        let bottom = (d.bottom + 0.5).floor().max(0.0).min(self.height as f32) as u32;
        // Pixel-center mapping shares Skia's 16.16 nearest-neighbor bias.
        // Step the source x coordinate in fixed point, not by repeated float ratios;
        // otherwise exact integer boundaries in fractional thumbnail fits shift a whole row/column.
        let sx_ratio = img.width() as f32 / w;
        let sy_ratio = img.height() as f32 / h;
        let tx = -d.left * sx_ratio;
        let ty = -d.top * sy_ratio;
        let center_x = (left as f32 + 0.5) * sx_ratio + tx;
        let x_phase = (f64::from(center_x) * 65536.0).floor() as i64 - 1;
        let x_step = (f64::from(sx_ratio) * 65536.0).floor() as i64;
        for y in top..bottom {
            let center_y = (y as f32 + 0.5) * sy_ratio + ty;
            let sy = ((f64::from(center_y) * 65536.0).floor() as i64 - 1) >> 16;
            let sy = sy.clamp(0, i64::from(img.height() - 1)) as u32;
            for x in left..right {
                let sx = (x_phase + i64::from(x - left) * x_step) >> 16;
                let sx = sx.clamp(0, i64::from(img.width() - 1)) as u32;
                self.paint(x, y, *img.get_pixel(sx, sy), white_mask);
            }
        }
    }
}
pub fn visible_bounds(img: &RgbaImage, threshold: u8) -> Option<(u32, u32, u32, u32)> {
    let (mut l, mut t, mut r, mut b) = (img.width(), img.height(), 0, 0);
    for (x, y, p) in img.enumerate_pixels() {
        if p[3] > threshold {
            l = l.min(x);
            t = t.min(y);
            r = r.max(x + 1);
            b = b.max(y + 1);
        }
    }
    (r > l && b > t).then_some((l, t, r, b))
}
pub fn fit_rect(source: (u32, u32), target: (u32, u32)) -> Rect {
    let scale = ((target.0 as f32) / (source.0 as f32))
        .min((target.1 as f32) / (source.1 as f32))
        .min(3.0);
    let w = source.0 as f32 * scale;
    let h = source.1 as f32 * scale;
    Rect {
        left: (target.0 as f32 - w) / 2.0,
        top: (target.1 as f32 - h) / 2.0,
        right: (target.0 as f32 + w) / 2.0,
        bottom: (target.1 as f32 + h) / 2.0,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn mask_erases_only_exact_white_and_later_layers_can_fill() {
        let mut canvas = Canvas::from_image(&RgbaImage::from_pixel(2, 1, Rgba([0, 0, 255, 255])));
        let img = RgbaImage::from_fn(2, 1, |x, _| {
            if x == 0 {
                Rgba([255; 4])
            } else {
                Rgba([254, 255, 255, 255])
            }
        });
        canvas.draw(&img, 0, 0, true);
        canvas.draw(
            &RgbaImage::from_pixel(1, 1, Rgba([255, 0, 0, 255])),
            0,
            0,
            false,
        );
        let out = canvas.finish();
        assert_eq!(out.get_pixel(0, 0).0, [255, 0, 0, 255]);
        assert_eq!(out.get_pixel(1, 0).0, [254, 255, 255, 255]);
        assert!(uses_body_mask("clot", true));
        assert!(!uses_body_mask("Clot", true));
        assert!(!uses_body_mask("hair", true));
    }
    #[test]
    fn skia_png_alpha_rounding_is_not_integer_half_up() {
        assert_eq!(unpre([22, 10, 18, 68]).0, [82, 37, 67, 68]);
    }
}
