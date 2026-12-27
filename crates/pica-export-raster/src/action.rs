use std::io;
use yeguo_h5_package::{RgbaImage, crop};
const W: u32 = 40;
const H: u32 = 60;
#[derive(Clone, Copy)]
struct Bounds {
    x: i32,
    y: i32,
    w: i32,
    h: i32,
}
fn invalid() -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, "invalid action atlas")
}
fn has_paint(i: &RgbaImage, x: u32, y: u32) -> bool {
    (0..H).any(|dy| (0..W).any(|dx| i.get_pixel(x + dx, y + dy)[3] > 0))
}
fn visible_bounds(i: &RgbaImage, x: u32, y: u32) -> Option<Bounds> {
    let (mut min_x, mut min_y, mut max_x, mut max_y) = (W, H, 0, 0);
    let mut any = false;
    for dy in 0..H {
        for dx in 0..W {
            if i.get_pixel(x + dx, y + dy)[3] != 0 {
                any = true;
                min_x = min_x.min(dx);
                min_y = min_y.min(dy);
                max_x = max_x.max(dx);
                max_y = max_y.max(dy);
            }
        }
    }
    any.then(|| Bounds {
        x: min_x as i32,
        y: min_y as i32,
        w: (max_x - min_x + 1) as i32,
        h: (max_y - min_y + 1) as i32,
    })
}
fn fill_strip(
    destination: &mut RgbaImage,
    actor: &RgbaImage,
    source_row: u32,
    target_row: u32,
    n: u32,
    include_first: bool,
) -> io::Result<u32> {
    let sy = source_row * H;
    let dy = target_row * H;
    let Some(baseline) = visible_bounds(actor, 0, sy) else {
        return Ok(0);
    };
    if !has_paint(destination, 0, sy) {
        return Ok(0);
    }
    let painted = crop(destination, 0, sy, W, H)?;
    let mut generated = 0;
    for frame in if include_first { 0 } else { 1 }..n {
        let tx = frame * W;
        if has_paint(destination, tx, dy) {
            continue;
        }
        let Some(target) = visible_bounds(actor, tx, dy) else {
            continue;
        };
        let mut emitted = false;
        for y in 0..H {
            for x in 0..W {
                let ox = baseline.x
                    + ((2 * (x as i32 - target.x) + 1) * baseline.w).div_euclid(2 * target.w);
                let oy = baseline.y
                    + ((2 * (y as i32 - target.y) + 1) * baseline.h).div_euclid(2 * target.h);
                if !(0..W as i32).contains(&ox) || !(0..H as i32).contains(&oy) {
                    continue;
                }
                let pixel = *painted.get_pixel(ox as u32, oy as u32);
                if pixel[3] == 0 {
                    continue;
                }
                destination.put_pixel(tx + x, dy + y, pixel);
                emitted = true;
            }
        }
        if emitted {
            generated += 1
        }
    }
    Ok(generated)
}
pub fn expand_action_poses(
    atlas: &mut RgbaImage,
    part: &str,
    actor: &RgbaImage,
) -> io::Result<u32> {
    if atlas.width() != 700 || atlas.height() != 840 {
        return Err(invalid());
    }
    if !yeguo_pica_export_plan::requires_action_reference(part) {
        return Ok(0);
    }
    if actor.width() != 700 || actor.height() != 840 {
        return Err(invalid());
    }
    let mut count = 0;
    if matches!(part, "cset" | "clot" | "coat") {
        count += fill_strip(atlas, actor, 2, 2, 15, false)?;
        count += fill_strip(atlas, actor, 2, 3, 9, true)?;
        count += fill_strip(atlas, actor, 9, 9, 15, false)?;
        count += fill_strip(atlas, actor, 9, 10, 9, true)?;
    }
    if matches!(part, "cset" | "pant")
        || matches!(part, "clot" | "coat") && has_paint(atlas, 0, 5 * H)
    {
        count += fill_strip(atlas, actor, 5, 5, 12, false)?;
    }
    if matches!(part, "cset" | "pant")
        || matches!(part, "clot" | "coat") && has_paint(atlas, 0, 12 * H)
    {
        count += fill_strip(atlas, actor, 12, 12, 12, false)?;
    }
    Ok(count)
}
