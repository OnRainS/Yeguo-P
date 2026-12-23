use std::io;
use yeguo_h5_package::{RgbaImage, crop, decode_image, encode_png};
use yeguo_pica_export_plan::{Command, ExportPlan, Rect};
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
fn premul(p: [u8; 4]) -> [u8; 4] {
    let a = u32::from(p[3]);
    [
        (u32::from(p[0]) * a + 127).div_euclid(255) as u8,
        (u32::from(p[1]) * a + 127).div_euclid(255) as u8,
        (u32::from(p[2]) * a + 127).div_euclid(255) as u8,
        p[3],
    ]
}
fn unpremul(p: [u8; 4]) -> [u8; 4] {
    let a = u32::from(p[3]);
    if a == 0 {
        return [0; 4];
    }
    let scale = ((255u64 << 24) + u64::from(a / 2)) / u64::from(a);
    let f = |c: u8| ((u64::from(c) * scale + (1 << 23)) >> 24).min(255) as u8;
    [f(p[0]), f(p[1]), f(p[2]), p[3]]
}
fn over(dst: &mut [u8; 4], src: [u8; 4]) {
    let p = premul(src);
    let inv = 255 - u32::from(p[3]);
    for i in 0..4 {
        dst[i] = (u32::from(p[i]) + (u32::from(dst[i]) * inv).div_ceil(256)).min(255) as u8
    }
}
fn decode_b64(s: &str) -> io::Result<Vec<u8>> {
    let b = s
        .bytes()
        .filter(|b| !matches!(b, b' ' | b'\t' | b'\r' | b'\n'))
        .collect::<Vec<_>>();
    if !b.len().is_multiple_of(4) || b.len() > 180 * 1024 * 1024 {
        return Err(invalid("invalid or oversized base atlas"));
    }
    let val = |b: u8| match b {
        b'A'..=b'Z' => Some(b - b'A'),
        b'a'..=b'z' => Some(b - b'a' + 26),
        b'0'..=b'9' => Some(b - b'0' + 52),
        b'+' => Some(62),
        b'/' => Some(63),
        _ => None,
    };
    let mut out = Vec::with_capacity(b.len() / 4 * 3);
    for (i, c) in b.as_chunks::<4>().0.iter().enumerate() {
        let last = i == b.len() / 4 - 1;
        let a = val(c[0]).ok_or_else(|| invalid("invalid base64"))?;
        let d = val(c[1]).ok_or_else(|| invalid("invalid base64"))?;
        out.push((a << 2) | (d >> 4));
        if c[2] == b'=' {
            if !last || c[3] != b'=' {
                return Err(invalid("invalid base64 padding"));
            }
            continue;
        }
        let e = val(c[2]).ok_or_else(|| invalid("invalid base64"))?;
        out.push((d << 4) | (e >> 2));
        if c[3] == b'=' {
            if !last {
                return Err(invalid("invalid base64 padding"));
            }
            continue;
        }
        let f = val(c[3]).ok_or_else(|| invalid("invalid base64"))?;
        out.push((e << 6) | f)
    }
    Ok(out)
}
fn straight(img: &mut RgbaImage) {
    for p in img.pixels_mut() {
        p.0 = unpremul(p.0)
    }
}
fn premultiply(img: &mut RgbaImage) {
    for p in img.pixels_mut() {
        p.0 = premul(p.0)
    }
}
fn base_image(encoded: &str) -> io::Result<RgbaImage> {
    decode_image(&decode_b64(encoded)?)
}
pub fn snapshot_bgra(bytes: &[u8], w: u32, h: u32) -> io::Result<RgbaImage> {
    if bytes.len() as u64 != u64::from(w) * u64::from(h) * 4 {
        return Err(invalid("snapshot pixel dimensions mismatch"));
    }
    let mut raw = bytes.to_vec();
    for p in raw.as_chunks_mut::<4>().0 {
        p.swap(0, 2)
    }
    RgbaImage::from_raw(w, h, raw).ok_or_else(|| invalid("snapshot pixel dimensions mismatch"))
}
// plan supplies domain decisions. This adapter owns actual pixel operations and invokes
// generated-action implementation only through explicit caller callback (never silently skips it).
pub fn render(
    plan: &ExportPlan,
    snapshots: &[RgbaImage],
    mut mask_loader: impl FnMut(&str) -> io::Result<RgbaImage>,
    mut expand: impl FnMut(&mut RgbaImage, &str) -> io::Result<()>,
) -> io::Result<RgbaImage> {
    if snapshots.len() != plan.layer_names.len()
        || snapshots
            .iter()
            .any(|p| p.width() != plan.source_width || p.height() != plan.source_height)
    {
        return Err(invalid("paint snapshot dimensions mismatch"));
    }
    let mut output = if let Some(s) = &plan.base_atlas_png {
        let img = base_image(s)?;
        if img.width() != plan.output_width || img.height() != plan.output_height {
            return Err(invalid("base atlas dimensions mismatch"));
        }
        img
    } else {
        RgbaImage::new(plan.output_width, plan.output_height)
    };
    premultiply(&mut output);
    let mut is_premul = true;
    for c in &plan.commands {
        match c {
            Command::Clear(r) => {
                if !r.inside(plan.output_width, plan.output_height) || !is_premul {
                    return Err(invalid("invalid clear region/order"));
                }
                for y in 0..r.height {
                    for x in 0..r.width {
                        output.get_pixel_mut(r.x + x, r.y + y).0 = [0; 4]
                    }
                }
            }
            Command::Draw {
                layer,
                source,
                destination,
                mask,
            } => {
                if *layer >= snapshots.len()
                    || !source.inside(plan.source_width, plan.source_height)
                    || !destination.inside(plan.output_width, plan.output_height)
                    || source.width != destination.width
                    || source.height != destination.height
                    || !is_premul
                {
                    return Err(invalid("invalid draw region/order"));
                }
                if source.width == 0 || source.height == 0 {
                    continue;
                }
                let region = crop(
                    &snapshots[*layer],
                    source.x,
                    source.y,
                    source.width,
                    source.height,
                )?;
                let bitmap = mask
                    .as_ref()
                    .map(|m| mask_loader(&m.relative_path))
                    .transpose()?;
                if bitmap
                    .as_ref()
                    .is_some_and(|i| i.width() != source.width || i.height() != source.height)
                {
                    return Err(invalid("arm mask dimensions mismatch"));
                }
                for y in 0..source.height {
                    for x in 0..source.width {
                        if let (Some(spec), Some(b)) = (mask, &bitmap)
                            && ((b.get_pixel(x, y)[3] != 0) != spec.arm)
                        {
                            continue;
                        }
                        over(
                            &mut output.get_pixel_mut(destination.x + x, destination.y + y).0,
                            region.get_pixel(x, y).0,
                        );
                    }
                }
            }
            Command::Expand { part } => {
                if is_premul {
                    straight(&mut output);
                    is_premul = false
                }
                expand(&mut output, part)?;
            }
            Command::CopyPose {
                source,
                destination,
            } => {
                if is_premul {
                    straight(&mut output);
                    is_premul = false
                }
                if !source.inside(plan.output_width, plan.output_height)
                    || !destination.inside(plan.output_width, plan.output_height)
                    || source.width != destination.width
                    || source.height != destination.height
                {
                    return Err(invalid("invalid pose copy region"));
                }
                copy_pose(&mut output, *source, *destination)
            }
        }
    }
    if is_premul {
        straight(&mut output)
    }
    Ok(output)
}
fn copy_pose(img: &mut RgbaImage, s: Rect, d: Rect) {
    // Retain original sequential read/write order, including possible overlapping cells.
    for y in 0..s.height {
        for x in 0..s.width {
            let p = *img.get_pixel(s.x + x, s.y + y);
            img.put_pixel(d.x + x, d.y + y, p)
        }
    }
}
pub fn export_png(
    plan: &ExportPlan,
    snapshots: &[RgbaImage],
    mask_loader: impl FnMut(&str) -> io::Result<RgbaImage>,
    expand: impl FnMut(&mut RgbaImage, &str) -> io::Result<()>,
) -> io::Result<Vec<u8>> {
    encode_skia_png(&render(plan, snapshots, mask_loader, expand)?)
}
/// Legacy Skia PNG output uses a normalized float reciprocal (not the
/// fixed24 GetPixel unpremultiply table). Preserve that visible rounding.
pub fn encode_skia_png(image: &RgbaImage) -> io::Result<Vec<u8>> {
    let mut img = image.clone();
    for p in img.pixels_mut() {
        let pre = premul(p.0);
        if pre[3] == 0 {
            p.0 = [0; 4];
            continue;
        }
        let inv255 = 1.0f32 / 255.0;
        let inv_a = 1.0f32 / (f32::from(pre[3]) * inv255);
        for (out, &c) in p.0[..3].iter_mut().zip(&pre[..3]) {
            *out = (((f32::from(c) * inv255) * inv_a) * 255.0 + 0.5)
                .floor()
                .clamp(0.0, 255.0) as u8;
        }
    }
    encode_png(&img)
}
pub fn restore_original_small_directions(encoded: &str) -> io::Result<[(u32, RgbaImage); 2]> {
    let source = base_image(encoded)?;
    if source.width() != 160 || source.height() != 60 {
        return Err(invalid("small directions dimensions invalid"));
    }
    Ok([
        (1, crop(&source, 0, 0, 40, 60)?),
        (5, crop(&source, 80, 0, 40, 60)?),
    ])
}

pub mod action;
