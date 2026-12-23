use image::Rgba;
use std::{fs, io, io::Write, path::Path};
use uuid::Uuid;
use yeguo_catalog_face::pixels::{Canvas, Rect};
use yeguo_diy_atlas::{self as atlas, AlphaImage, Check, DRAFT_SIZE, MAX_BYTES};
use yeguo_h5_package::{RgbaImage, decode_image, encode_png};

fn invalid(msg: impl std::fmt::Display) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, msg.to_string())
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
fn load(path: &Path) -> io::Result<(RgbaImage, u64)> {
    if !path.is_file() {
        return Err(invalid("图片不存在或文件超过 16 MB。"));
    }
    let size = fs::metadata(path)?.len();
    if size > MAX_BYTES {
        return Err(invalid("图片不存在或文件超过 16 MB。"));
    }
    let bytes = fs::read(path)?;
    if bytes.len() as u64 > MAX_BYTES {
        return Err(invalid("图片不存在或文件超过 16 MB。"));
    }
    let img = decode_image(&bytes)?;
    atlas::validate_source(bytes.len() as u64, img.width(), img.height())
        .map_err(|_| invalid("图片像素尺寸超过限制。"))?;
    Ok((img, bytes.len() as u64))
}
pub fn inspect(path: &Path, part: &str) -> io::Result<Check> {
    let (img, size) = load(path)?;
    atlas::inspect(&Alpha(&img), part, size).map_err(|e| invalid(format!("{e:?}")))
}
fn write_atomic(path: &Path, bytes: &[u8]) -> io::Result<()> {
    let parent = path
        .parent()
        .filter(|p| !p.as_os_str().is_empty())
        .unwrap_or_else(|| Path::new("."));
    fs::create_dir_all(parent)?;
    let name = path
        .file_name()
        .ok_or_else(|| invalid("output filename required"))?
        .to_string_lossy();
    let temp = parent.join(format!("{name}.{}.new", Uuid::new_v4().simple()));
    let result = (|| {
        let mut file = fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temp)?;
        file.write_all(bytes)?;
        file.flush()?;
        drop(file);
        fs::rename(&temp, path)
    })();
    if result.is_err() {
        let _ = fs::remove_file(&temp);
    }
    result
}
pub fn create_empty(path: &Path) -> io::Result<()> {
    let img = RgbaImage::new(DRAFT_SIZE.0, DRAFT_SIZE.1);
    write_atomic(path, &encode_png(&img)?)
}
pub fn place(
    input: &Path,
    existing_atlas: Option<&Path>,
    output: &Path,
    cell_id: &str,
    clear_white: bool,
) -> io::Result<()> {
    atlas::cell(cell_id).map_err(|_| invalid("未知的官方图层区域。"))?;
    let (mut overlay, _) = load(input)?;
    let base = if let Some(path) = existing_atlas.filter(|p| p.is_file()) {
        load(path)?.0
    } else {
        RgbaImage::new(DRAFT_SIZE.0, DRAFT_SIZE.1)
    };
    let placement = atlas::placement(cell_id, overlay.dimensions(), Some(base.dimensions()))
        .map_err(|e| invalid(format!("{e:?}")))?;
    if clear_white {
        for p in overlay.pixels_mut() {
            if atlas::clear_white(p[0], p[1], p[2]) {
                *p = Rgba([0; 4]);
            }
        }
    }
    let rect = placement.destination;
    let mut canvas = Canvas::from_image(&base);
    // Fit rect is strictly inside its integer cell bounds. Existing art outside the cell is preserved.
    canvas.draw_rect(
        &overlay,
        Rect {
            left: rect.left,
            top: rect.top,
            right: rect.right,
            bottom: rect.bottom,
        },
        false,
    );
    write_atomic(output, &encode_png(&canvas.finish())?)
}
