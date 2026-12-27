use crate::{
    invalid,
    pixels::{Canvas, fit_rect, uses_body_mask, visible_bounds},
};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_h5_package::{RgbaImage, crop, decode_image, masked};
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Asset<'a> {
    Catalog,
    Sibling(&'a str),
    Actor(&'a str),
    Dynamic00,
}
/// Host implements this for local loose files or packed-resource URIs; existence
/// is separate from successful decoding because original fallback order uses existence.
pub trait Assets {
    fn exists(&self, asset: Asset<'_>) -> bool;
    fn decode(&self, asset: Asset<'_>) -> Option<RgbaImage>;
}
pub struct DirectoryAssets<'a> {
    pub catalog: &'a Path,
    pub actor_base: &'a Path,
    pub dynamic_frame: Option<&'a Path>,
}
impl DirectoryAssets<'_> {
    fn path(&self, key: Asset<'_>) -> Option<PathBuf> {
        match key {
            Asset::Catalog => Some(self.catalog.to_owned()),
            Asset::Sibling(file) => Some(self.catalog.parent()?.join(file)),
            Asset::Actor(file) => Some(self.actor_base.join(file)),
            Asset::Dynamic00 => self.dynamic_frame.map(Path::to_owned),
        }
    }
}
impl Assets for DirectoryAssets<'_> {
    fn exists(&self, key: Asset<'_>) -> bool {
        self.path(key).is_some_and(|p| p.is_file())
    }
    fn decode(&self, key: Asset<'_>) -> Option<RgbaImage> {
        fs::read(self.path(key)?)
            .ok()
            .and_then(|b| decode_image(&b).ok())
    }
}
fn is_head(part: &str) -> bool {
    ["hair", "hats", "glas", "mask", "bear"]
        .iter()
        .any(|p| p.eq_ignore_ascii_case(part))
}
fn draw_layer(canvas: &mut Canvas, assets: &impl Assets, key: Asset<'_>) {
    if !assets.exists(key) {
        return;
    }
    if let Some(img) = assets.decode(key) {
        match img.dimensions() {
            (100, 150) => canvas.draw(&img, 0, 0, false),
            (40, 60) => canvas.draw_nearest(&img, 0, 0, 100, 150, false),
            _ => {}
        }
    }
}
fn composite_head(
    original: &RgbaImage,
    part: &str,
    sex: i32,
    assets: &impl Assets,
) -> io::Result<Option<RgbaImage>> {
    let back = Asset::Sibling("head_back.png");
    let body = Asset::Sibling("body.png");
    let front = Asset::Sibling("head_front.png");
    let back_dir = Asset::Sibling("dir7_head.png");
    let front_dir = Asset::Sibling("dir3_head.png");
    let has_back = assets.exists(back) || assets.exists(back_dir);
    let has_front = assets.exists(front) || assets.exists(front_dir);
    let has_layers = has_back || assets.exists(body) || has_front;
    let gender = if sex == 1 { "m" } else { "f" };
    let head_name = format!("model_{gender}head.png");
    let face_name = format!("face_default_{gender}.png");
    let head = Asset::Actor(&head_name);
    let face = Asset::Actor(&face_name);
    if !assets.exists(head) {
        return Ok(None);
    }
    let portrait = Asset::Sibling("00.png");
    let static_frame = if assets.exists(Asset::Dynamic00) {
        Asset::Dynamic00
    } else {
        portrait
    };
    let has_static = assets.exists(static_frame);
    let usable = original.dimensions() == (100, 150);
    let directional = assets.exists(front_dir);
    if !has_layers && !has_static && !usable && !directional {
        return Ok(None);
    }
    let eye = part.eq_ignore_ascii_case("glas");
    let mut canvas = Canvas::new(100, 150);
    if part.eq_ignore_ascii_case("hair") {
        draw_layer(
            &mut canvas,
            assets,
            if assets.exists(back) { back } else { back_dir },
        );
    }
    draw_layer(&mut canvas, assets, head);
    draw_layer(&mut canvas, assets, face);
    if assets.exists(portrait) {
        draw_layer(&mut canvas, assets, portrait);
    } else if has_layers && !eye {
        draw_layer(&mut canvas, assets, body);
        draw_layer(
            &mut canvas,
            assets,
            if assets.exists(front) {
                front
            } else {
                front_dir
            },
        );
    } else if eye && assets.exists(front) {
        draw_layer(&mut canvas, assets, front);
    } else if has_static {
        draw_layer(&mut canvas, assets, static_frame);
    } else if usable {
        draw_layer(&mut canvas, assets, Asset::Catalog);
    } else if directional {
        draw_layer(&mut canvas, assets, front_dir);
    }
    Ok(Some(crop(&canvas.finish(), 16, 0, 68, 68)?))
}
pub fn trim(img: &RgbaImage) -> io::Result<RgbaImage> {
    let Some((l, t, r, b)) = visible_bounds(img, 8) else {
        return Ok(img.clone());
    };
    let margin = 2.max(7.min((r - l - 1).min(b - t - 1) / 8));
    let left = l.saturating_sub(margin);
    let top = t.saturating_sub(margin);
    let right = (r + margin).min(img.width());
    let bottom = (b + margin).min(img.height());
    crop(img, left, top, right - left, bottom - top)
}
pub fn build(
    assets: &impl Assets,
    part: &str,
    sex: i32,
    max_width: u32,
    max_height: u32,
    use_mask: bool,
) -> io::Result<RgbaImage> {
    if max_width == 0
        || max_height == 0
        || max_width > 8192
        || max_height > 8192
        || u64::from(max_width) * u64::from(max_height) > 16_000_000
    {
        return Err(invalid("thumbnail dimensions invalid"));
    }
    let original = assets
        .decode(Asset::Catalog)
        .ok_or_else(|| invalid("Missing costume PNG"))?;
    let img = if let Some(h) = if is_head(part) {
        composite_head(&original, part, sex, assets)?
    } else {
        None
    } {
        h
    } else if uses_body_mask(part, use_mask) {
        masked(original)
    } else {
        original
    };
    let trimmed = trim(&img)?;
    let mut canvas = Canvas::new(max_width, max_height);
    canvas.draw_rect(
        &trimmed,
        fit_rect(trimmed.dimensions(), (max_width, max_height)),
        false,
    );
    Ok(canvas.finish())
}
