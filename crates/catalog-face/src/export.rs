use crate::{
    invalid,
    pixels::{is_cutout, uses_body_mask},
};
use image::Rgba;
use std::io;
use yeguo_diy_atlas::{self as atlas, AlphaImage, Cell};
use yeguo_h5_package::{RgbaImage, decode_image, encode_png};
fn layer_files(part: &str, cell: &str) -> &'static [&'static str] {
    match (part, cell) {
        (_, "preview-head") => &["head_front_masked.png", "head_front.png", "catalog.png"],
        (_, "preview-body") => &["body.png", "catalog.png"],
        (_, "preview-wing") => &["wing_mask.png"],
        (_, "dir-head-front") => &["dir3_head.png"],
        (_, "dir-head-back") => &["dir7_head.png"],
        ("wing", "dir-body-front") => &["dir3_wing.png"],
        ("wing", "dir-body-back") => &["dir7_wing.png"],
        (_, "dir-body-front") => &["dir3_body.png"],
        (_, "dir-body-back") => &["dir7_body.png"],
        (_, "dir-arm-front") => &["dir3_arm.png"],
        (_, "dir-arm-back") => &["dir7_arm.png"],
        (_, "dir-leg-front") => &["dir3_leg.png"],
        (_, "dir-leg-back") => &["dir7_leg.png"],
        _ => &[],
    }
}
fn copy(
    target: &mut RgbaImage,
    cell: Cell,
    candidates: &[&str],
    find: &mut impl FnMut(&str) -> Option<RgbaImage>,
    white_mask: bool,
) -> bool {
    for name in candidates {
        let Some(img) = find(name) else { continue };
        if img.dimensions() != (cell.width, cell.height) {
            continue;
        }
        for (x, y, p) in img.enumerate_pixels() {
            target.put_pixel(
                cell.x + x,
                cell.y + y,
                if white_mask && is_cutout(*p) {
                    Rgba([0; 4])
                } else {
                    *p
                },
            );
        }
        return true;
    }
    false
}
struct Alpha<'a>(&'a RgbaImage);
impl AlphaImage for Alpha<'_> {
    fn dimensions(&self) -> (u32, u32) {
        self.0.dimensions()
    }
    fn alpha(&self, x: u32, y: u32) -> u8 {
        self.0.get_pixel(x, y)[3]
    }
}
pub fn create(
    part: &str,
    mut find: impl FnMut(&str) -> Option<RgbaImage>,
    use_mask: bool,
) -> io::Result<Vec<u8>> {
    let required = atlas::required_cells(part)
        .map_err(|_| invalid(format!("不支持的自制部件类型：{part}")))?;
    let mut img = RgbaImage::new(atlas::DRAFT_SIZE.0, atlas::DRAFT_SIZE.1);
    for id in required {
        let cell = atlas::cell(id).map_err(|_| invalid("unknown required cell"))?;
        if !copy(
            &mut img,
            cell,
            layer_files(part, id),
            &mut find,
            uses_body_mask(part, use_mask),
        ) {
            return Err(invalid(format!(
                "缺少{}（{}×{}）。该素材没有完整的正背基础图，不能导出为可再导入图集。",
                cell.label, cell.width, cell.height
            )));
        }
    }
    if part == "hair" {
        copy(
            &mut img,
            atlas::cell("preview-back").map_err(|_| invalid("unknown rear cell"))?,
            &["head_back_masked.png", "head_back.png"],
            &mut find,
            false,
        );
    }
    crate::pixels::normalize_png(&mut img);
    let png = encode_png(&img)?;
    let decoded = decode_image(&png)?;
    let check = atlas::inspect(&Alpha(&decoded), part, png.len() as u64)
        .map_err(|e| invalid(format!("{e:?}")))?;
    if !check.can_wear_in_simulator {
        return Err(invalid(format!(
            "导出图集未通过自制素材导入检查：{}",
            check.summary()
        )));
    }
    Ok(png)
}
