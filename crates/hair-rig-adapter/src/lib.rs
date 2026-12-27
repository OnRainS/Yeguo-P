use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::{Path, PathBuf},
};
use yeguo_h5_package::{RgbaImage, crop, decode_image, flip};
use yeguo_hair_rig_core::{hair, rig, workflow};
pub use yeguo_pica_export_raster::encode_skia_png;
fn invalid(e: impl std::fmt::Debug) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, format!("{e:?}"))
}
fn suffix(path: &Path, s: &str) -> PathBuf {
    let mut p = path.as_os_str().to_os_string();
    p.push(s);
    PathBuf::from(p)
}
/// Split only a caller-owned project. Preserve a backup before the atomic replacement.
/// The host must serialize writes against the live editor to avoid concurrent modification.
pub fn split_file(source: &Path) -> io::Result<PathBuf> {
    let input = fs::read(source)?;
    let output = hair::split(&input).map_err(invalid)?;
    let backup = suffix(
        source,
        &format!(
            ".before-split-{}.bak",
            chrono::Local::now().format("%Y%m%d%H%M%S%3f")
        ),
    );
    let temp = suffix(
        source,
        &format!(".split.{}.tmp", uuid::Uuid::new_v4().simple()),
    );
    if fs::read(source)? != input {
        return Err(io::Error::other("project changed before hair split"));
    }
    let mut f = OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&backup)?;
    f.write_all(&input)?;
    drop(f);
    let result = (|| {
        let mut f = OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temp)?;
        f.write_all(&output)?;
        drop(f);
        if fs::read(source)? != input {
            return Err(io::Error::other("project changed before commit"));
        }
        fs::rename(&temp, source)?;
        Ok(backup)
    })();
    if result.is_err() {
        let _ = fs::remove_file(&temp);
    }
    result
}
pub fn generate_atlas(
    image: &RgbaImage,
    part: &str,
    preset: &rig::ClothingRig,
) -> io::Result<(RgbaImage, u32)> {
    if image.width() != 700 || image.height() != 840 {
        return Err(invalid(rig::Error::InvalidAtlas));
    }
    let out = rig::generate(image.as_raw(), part, preset).map_err(invalid)?;
    let atlas =
        RgbaImage::from_raw(700, 840, out.atlas).ok_or_else(|| invalid("invalid rig atlas"))?;
    Ok((atlas, out.generated_frames))
}
pub fn generate_from_png(
    bytes: &[u8],
    part: &str,
    preset: &rig::ClothingRig,
) -> io::Result<(Vec<u8>, u32)> {
    let image = decode_image(bytes)?;
    let (out, count) = generate_atlas(&image, part, preset)?;
    Ok((encode_skia_png(&out)?, count))
}
pub fn actor_direction(
    atlas: &RgbaImage,
    x: u32,
    front: u32,
    back: u32,
    direction: i32,
) -> io::Result<RgbaImage> {
    if atlas.width() != 700 || atlas.height() != 840 {
        return Err(invalid("actor atlas invalid"));
    }
    let (x, y, mirror) = workflow::direction_plan(x, front, back, direction);
    let part = crop(atlas, x, y, 40, 60)?;
    Ok(if mirror { flip(&part) } else { part })
}

pub mod actor;
