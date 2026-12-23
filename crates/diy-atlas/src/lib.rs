#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Cell {
    pub id: &'static str,
    pub label: &'static str,
    pub x: u32,
    pub y: u32,
    pub width: u32,
    pub height: u32,
}
pub const CELLS: [Cell; 12] = [
    Cell {
        id: "preview-head",
        label: "正面头部预览",
        x: 600,
        y: 0,
        width: 100,
        height: 150,
    },
    Cell {
        id: "preview-back",
        label: "背面头部预览",
        x: 600,
        y: 150,
        width: 100,
        height: 150,
    },
    Cell {
        id: "preview-body",
        label: "大人物上衣",
        x: 600,
        y: 300,
        width: 100,
        height: 150,
    },
    Cell {
        id: "preview-wing",
        label: "背部装饰预览",
        x: 600,
        y: 450,
        width: 100,
        height: 150,
    },
    Cell {
        id: "dir-head-front",
        label: "正面头部素材",
        x: 0,
        y: 0,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-head-back",
        label: "背面头部素材",
        x: 0,
        y: 420,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-body-front",
        label: "正面身体素材",
        x: 0,
        y: 60,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-body-back",
        label: "背面身体素材",
        x: 0,
        y: 480,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-arm-front",
        label: "正面手臂素材",
        x: 0,
        y: 120,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-arm-back",
        label: "背面手臂素材",
        x: 0,
        y: 540,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-leg-front",
        label: "正面裤腿素材",
        x: 0,
        y: 300,
        width: 40,
        height: 60,
    },
    Cell {
        id: "dir-leg-back",
        label: "背面裤腿素材",
        x: 0,
        y: 720,
        width: 40,
        height: 60,
    },
];
pub const DRAFT_SIZE: (u32, u32) = (700, 840);
pub const MAX_BYTES: u64 = 16 * 1024 * 1024;
pub const MAX_AXIS: u32 = 8192;
pub const MAX_PIXELS: u64 = 16_000_000;
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Error {
    UnknownCell,
    UnknownPart,
    FileTooLarge,
    InvalidDimensions,
    InvalidDraftDimensions,
}
pub fn cell(id: &str) -> Result<Cell, Error> {
    CELLS
        .iter()
        .find(|c| c.id == id)
        .copied()
        .ok_or(Error::UnknownCell)
}
pub fn required_cells(part: &str) -> Result<&'static [&'static str], Error> {
    match part {
        "hair" | "hats" | "bear" | "glas" | "mask" => {
            Ok(&["preview-head", "dir-head-front", "dir-head-back"])
        }
        "clot" | "coat" => Ok(&[
            "preview-body",
            "dir-body-front",
            "dir-body-back",
            "dir-arm-front",
            "dir-arm-back",
        ]),
        "pant" => Ok(&["preview-body", "dir-leg-front", "dir-leg-back"]),
        "wing" => Ok(&["preview-wing", "dir-body-front", "dir-body-back"]),
        "cset" => Ok(&[
            "preview-body",
            "dir-body-front",
            "dir-body-back",
            "dir-arm-front",
            "dir-arm-back",
            "dir-leg-front",
            "dir-leg-back",
        ]),
        _ => Err(Error::UnknownPart),
    }
}
pub fn validate_source(bytes: u64, width: u32, height: u32) -> Result<(), Error> {
    if bytes > MAX_BYTES {
        return Err(Error::FileTooLarge);
    }
    if width == 0
        || height == 0
        || width > MAX_AXIS
        || height > MAX_AXIS
        || u64::from(width) * u64::from(height) > MAX_PIXELS
    {
        return Err(Error::InvalidDimensions);
    }
    Ok(())
}
pub trait AlphaImage {
    fn dimensions(&self) -> (u32, u32);
    fn alpha(&self, x: u32, y: u32) -> u8;
}
fn has_pixels(img: &impl AlphaImage, x: u32, y: u32, w: u32, h: u32) -> bool {
    let mut count = 0;
    for j in y..y + h {
        for i in x..x + w {
            if img.alpha(i, j) > 12 {
                count += 1;
                if count >= 4 {
                    return true;
                }
            }
        }
    }
    false
}
fn any_art(img: &impl AlphaImage) -> bool {
    let (w, h) = img.dimensions();
    (0..h).any(|y| (0..w).any(|x| img.alpha(x, y) > 0))
}
fn is_head(part: &str) -> bool {
    matches!(part, "hair" | "hats" | "bear" | "glas" | "mask")
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Check {
    pub can_wear_in_simulator: bool,
    pub missing: Vec<String>,
    pub valid_format: bool,
    pub has_art: bool,
}
impl Check {
    pub fn can_import_locally(&self) -> bool {
        self.valid_format && self.has_art
    }
    pub fn summary(&self) -> String {
        if !self.valid_format {
            self.missing.join("、")
        } else if !self.has_art {
            "图集尚无绘制内容。".into()
        } else if self.can_wear_in_simulator {
            "尺寸及必要图层检查通过，可在 YeGuo 本地换装预览；这不代表游戏服务器认可自制装备。"
                .into()
        } else {
            format!(
                "仍缺少：{}（可入库，缺失区域暂不显示）",
                self.missing.join("、")
            )
        }
    }
    fn invalid(reason: String) -> Self {
        Self {
            can_wear_in_simulator: false,
            missing: vec![reason],
            valid_format: false,
            has_art: false,
        }
    }
}
pub fn inspect(img: &impl AlphaImage, part: &str, encoded_bytes: u64) -> Result<Check, Error> {
    let (w, h) = img.dimensions();
    validate_source(encoded_bytes, w, h)?;
    let mut missing = vec![];
    let required = if w == 160 && h == 60 {
        if !is_head(part) {
            return Ok(Check::invalid("160×60 仅可用于头部部件".into()));
        }
        for (i, name) in [
            "小人背面（镜像）",
            "小人正面",
            "小人正面（镜像）",
            "小人背面",
        ]
        .iter()
        .enumerate()
        {
            if !has_pixels(img, i as u32 * 40, 0, 40, 60) {
                missing.push((*name).into())
            }
        }
        4
    } else {
        if w != 700 || !(780..=1024).contains(&h) {
            return Ok(Check::invalid(format!("标准图集 700×840（当前 {w}×{h}）")));
        }
        let ids = required_cells(part)?;
        for id in ids {
            let c = cell(id)?;
            if !has_pixels(img, c.x, c.y, c.width, c.height) {
                missing.push(c.label.into());
            }
        }
        ids.len()
    };
    let has_art = missing.len() < required || any_art(img);
    Ok(Check {
        can_wear_in_simulator: missing.is_empty(),
        missing,
        valid_format: true,
        has_art,
    })
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Rect {
    pub left: f32,
    pub top: f32,
    pub right: f32,
    pub bottom: f32,
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Placement {
    pub clip: Rect,
    pub destination: Rect,
}
pub fn placement(
    id: &str,
    input_size: (u32, u32),
    draft_size: Option<(u32, u32)>,
) -> Result<Placement, Error> {
    let c = cell(id)?;
    let (w, h) = input_size;
    validate_source(0, w, h)?;
    if draft_size.is_some_and(|size| size != DRAFT_SIZE) {
        return Err(Error::InvalidDraftDimensions);
    }
    let scale = (f64::from(c.width) / f64::from(w)).min(f64::from(c.height) / f64::from(h));
    let x = (f64::from(c.width)).min(f64::from(w) * scale) as f32;
    let y = (f64::from(c.height)).min(f64::from(h) * scale) as f32;
    let left = c.x as f32 + (c.width as f32 - x) / 2.0;
    let top = c.y as f32 + (c.height as f32 - y) / 2.0;
    Ok(Placement {
        clip: Rect {
            left: c.x as f32,
            top: c.y as f32,
            right: (c.x + c.width) as f32,
            bottom: (c.y + c.height) as f32,
        },
        destination: Rect {
            left,
            top,
            right: left + x,
            bottom: top + y,
        },
    })
}
pub fn clear_white(red: u8, green: u8, blue: u8) -> bool {
    red >= 248 && green >= 248 && blue >= 248
}
#[cfg(test)]
mod tests {
    use super::*;
    struct Sparse {
        dims: (u32, u32),
        pixels: std::collections::HashMap<(u32, u32), u8>,
    }
    impl AlphaImage for Sparse {
        fn dimensions(&self) -> (u32, u32) {
            self.dims
        }
        fn alpha(&self, x: u32, y: u32) -> u8 {
            *self.pixels.get(&(x, y)).unwrap_or(&0)
        }
    }
    #[test]
    fn threshold_and_art() {
        let mut img = Sparse {
            dims: (160, 60),
            pixels: std::collections::HashMap::new(),
        };
        assert!(!inspect(&img, "hair", 1).unwrap().has_art);
        img.pixels.insert((0, 0), 1);
        assert!(inspect(&img, "hair", 1).unwrap().can_import_locally());
        for i in 0..4 {
            img.pixels.insert((i, 0), 13);
        }
        let r = inspect(&img, "hair", 1).unwrap();
        assert_eq!(r.missing.len(), 3);
        assert!(!r.can_wear_in_simulator);
    }
    #[test]
    fn placement_preserves_size() {
        let p = placement("preview-head", (200, 100), None).unwrap();
        assert_eq!(
            p.destination,
            Rect {
                left: 600.0,
                top: 50.0,
                right: 700.0,
                bottom: 100.0
            }
        );
        assert!(placement("preview-head", (100, 100), Some((700, 780))).is_err());
    }
}
