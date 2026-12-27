use crate::actor_direction;
use std::{collections::HashMap, io};
use yeguo_h5_package::{RgbaImage, crop};
use yeguo_hair_rig_core::actor_cel::{decode_reference_cel, encode_reference_cel};
const PARTS: [&str; 4] = ["leg", "body", "head", "arm"];
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ActorPose {
    pub component: String,
    pub x: u32,
    pub front_row: u32,
    pub back_row: u32,
}
pub struct ActorReferences {
    atlas: RgbaImage,
    neutral: HashMap<(i32, String), RgbaImage>,
}
impl ActorReferences {
    pub fn new(atlas: RgbaImage, neutral: HashMap<(i32, String), RgbaImage>) -> io::Result<Self> {
        if atlas.width() != 700 || atlas.height() != 840 {
            return Err(invalid("actor atlas dimensions"));
        }
        for d in [3, 7] {
            for p in PARTS {
                if neutral
                    .get(&(d, p.to_owned()))
                    .is_none_or(|p| p.width() != 40 || p.height() != 60)
                {
                    return Err(invalid("actor neutral component dimensions"));
                }
            }
        }
        Ok(Self { atlas, neutral })
    }
    pub fn part(&self, pose: &ActorPose, direction: i32) -> io::Result<RgbaImage> {
        actor_direction(
            &self.atlas,
            pose.x,
            pose.front_row,
            pose.back_row,
            direction,
        )
    }
    pub fn composite(
        &self,
        direction: i32,
        mask: u8,
        pose: Option<&ActorPose>,
    ) -> io::Result<RgbaImage> {
        let mut parts = vec![];
        for (i, part) in PARTS.iter().enumerate() {
            if mask & (1 << i) == 0 {
                continue;
            }
            let source = if let Some(p) = pose
                && p.component == *part
            {
                self.part(p, direction)?
            } else {
                self.neutral
                    .get(&(direction, (*part).to_owned()))
                    .ok_or_else(|| invalid("missing neutral part"))?
                    .clone()
            };
            parts.push(source);
        }
        let mut result = RgbaImage::new(40, 60);
        for source in &parts {
            draw_unscaled(&mut result, source, 0, 0);
        }
        straight(&mut result);
        Ok(result)
    }

    pub fn reference_mask(
        &self,
        original: &RgbaImage,
        x: u32,
        y: u32,
        direction: i32,
    ) -> io::Result<u8> {
        let source = crop(original, x, y, 40, 60)?;
        if !source.pixels().any(|p| p[3] != 0) {
            return Ok(0);
        }
        for mask in 1..16 {
            let c = self.composite(direction, mask, None)?;
            if source
                .pixels()
                .zip(c.pixels())
                .all(|(a, b)| a == b || (a[3] == 0 && b[3] == 0))
            {
                return Ok(mask);
            }
        }
        Err(invalid(
            "reference model changed or mismatched; refuse overwrite",
        ))
    }
    pub fn replace_reference(
        &self,
        original: &mut RgbaImage,
        mask: u8,
        x: u32,
        y: u32,
        direction: i32,
        pose: &ActorPose,
    ) -> io::Result<()> {
        if mask == 0 {
            return Ok(());
        }
        if x.checked_add(40).is_none_or(|v| v > original.width())
            || y.checked_add(60).is_none_or(|v| v > original.height())
        {
            return Err(invalid("reference cell outside image"));
        }
        let c = self.composite(direction, mask, Some(pose))?;
        for dy in 0..60 {
            for dx in 0..40 {
                original.put_pixel(x + dx, y + dy, *c.get_pixel(dx, dy))
            }
        }
        Ok(())
    }
}
pub fn decode_reference_canvas(body: &[u8]) -> io::Result<RgbaImage> {
    let cel = decode_reference_cel(body)?;
    let (w, h) = (u32::from(cel.width), u32::from(cel.height));
    let img = RgbaImage::from_raw(w, h, cel.rgba).ok_or_else(|| invalid("reference cel dims"))?;
    let mut canvas = RgbaImage::new(240, 250);
    draw_unscaled(&mut canvas, &img, u32::from(cel.x), u32::from(cel.y));
    straight(&mut canvas);
    Ok(canvas)
}
pub fn encode_reference_canvas(original: &[u8], pixels: &RgbaImage) -> io::Result<Vec<u8>> {
    let w = u16::try_from(pixels.width()).map_err(|_| invalid("width"))?;
    let h = u16::try_from(pixels.height()).map_err(|_| invalid("height"))?;
    encode_reference_cel(original, w, h, pixels.as_raw())
}

// Skia's unscaled DrawBitmap(bitmap,x,y) uses legacy 256-scale floor source-over.
// This is deliberately distinct from the rect-to-rect Pica draw path.
fn draw_unscaled(dst: &mut RgbaImage, src: &RgbaImage, x: u32, y: u32) {
    for sy in 0..src.height() {
        for sx in 0..src.width() {
            let p = src.get_pixel(sx, sy).0;
            let d = &mut dst.get_pixel_mut(x + sx, y + sy).0;
            let a = u32::from(p[3]);
            for i in 0..4 {
                let source = if i == 3 {
                    a
                } else {
                    (u32::from(p[i]) * a + 127) / 255
                };
                d[i] = (source + u32::from(d[i]) * (256 - a) / 256).min(255) as u8;
            }
        }
    }
}
fn straight(img: &mut RgbaImage) {
    for p in img.pixels_mut() {
        let a = u64::from(p[3]);
        if a == 0 {
            p.0 = [0; 4];
            continue;
        }
        let scale = ((255u64 << 24) + a / 2) / a;
        for c in &mut p.0[..3] {
            *c = ((u64::from(*c) * scale + (1 << 23)) >> 24).min(255) as u8;
        }
    }
}
