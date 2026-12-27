use crate::{
    invalid,
    pixels::{Canvas, normalize_png},
};
use std::{
    cmp::Ordering,
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_h5_package::{RgbaImage, crop, decode_image, encode_png, flip, nearest};
pub const FIRST_ID: i32 = 100_000;
pub fn is_custom(id: i32) -> bool {
    id >= FIRST_ID
}
pub fn directory_for(root: &Path, id: i32) -> PathBuf {
    root.join(id.to_string())
}
pub fn file_for(root: &Path, id: i32, file: &str) -> PathBuf {
    directory_for(root, id).join(file)
}
pub fn official_ids() -> std::ops::RangeInclusive<i32> {
    1..=22
}
pub fn sex_suffix(sex: i32) -> &'static str {
    if sex == 1 { "m" } else { "f" }
}
pub fn face_image_name(sex: i32, face: i32, icon: bool) -> String {
    let suffix = sex_suffix(sex);
    if is_custom(face) {
        format!("{}_{suffix}.png", if icon { "icon" } else { "preview" })
    } else if face < 0 {
        format!("-{:03}_{suffix}.png", -(face as i64))
    } else {
        format!("{face:03}_{suffix}.png")
    }
}
pub fn face_path(root: &Path, packaged_assets: &Path, sex: i32, face: i32, icon: bool) -> PathBuf {
    let name = face_image_name(sex, face, icon);
    if is_custom(face) {
        file_for(root, face, &name)
    } else {
        packaged_assets
            .join(if icon {
                "FaceIconPreviews"
            } else {
                "FacePreviews"
            })
            .join(name)
    }
}
fn read_name(path: &Path) -> io::Result<String> {
    let b = fs::read(path)?;
    for (prefix, le) in [([0xff, 0xfe, 0, 0], true), ([0, 0, 0xfe, 0xff], false)] {
        if let Some(data) = b.strip_prefix(&prefix) {
            return Ok(data
                .as_chunks::<4>()
                .0
                .iter()
                .map(|c| {
                    char::from_u32(if le {
                        u32::from_le_bytes(*c)
                    } else {
                        u32::from_be_bytes(*c)
                    })
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
                })
                .collect());
        }
    }
    for (prefix, le) in [([0xff, 0xfe], true), ([0xfe, 0xff], false)] {
        if let Some(data) = b.strip_prefix(&prefix) {
            return Ok(char::decode_utf16(data.as_chunks::<2>().0.iter().map(|c| {
                if le {
                    u16::from_le_bytes(*c)
                } else {
                    u16::from_be_bytes(*c)
                }
            }))
            .map(|c| c.unwrap_or(char::REPLACEMENT_CHARACTER))
            .collect());
        }
    }
    Ok(String::from_utf8_lossy(b.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&b)).into_owned())
}
pub fn display_name(
    root: &Path,
    face: i32,
    official: impl FnOnce(i32) -> Option<String>,
) -> String {
    if is_custom(face) {
        read_name(&file_for(root, face, "name.txt")).unwrap_or_else(|_| "自制表情（缺失）".into())
    } else {
        official(face).unwrap_or_else(|| format!("表情 {face}"))
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Entry {
    pub id: i32,
    pub name: String,
}
pub fn list(
    root: &Path,
    mut compare: impl FnMut(&str, &str) -> Ordering,
) -> io::Result<Vec<Entry>> {
    let dirs = match fs::read_dir(root) {
        Ok(d) => d,
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(vec![]),
        Err(e) => return Err(e),
    };
    let mut result = vec![];
    for d in dirs {
        let d = d?;
        if !d.path().is_dir() {
            continue;
        }
        let Ok(id) = d.file_name().to_string_lossy().trim().parse::<i32>() else {
            continue;
        };
        if !is_custom(id)
            || !d.path().join("name.txt").is_file()
            || !d.path().join("large.png").is_file()
        {
            continue;
        }
        if let Ok(name) = read_name(&d.path().join("name.txt")) {
            result.push(Entry { id, name });
        }
    }
    result.sort_by(|a, b| compare(&a.name, &b.name).then(a.id.cmp(&b.id)));
    Ok(result)
}
pub struct FaceImages {
    pub large: RgbaImage,
    pub small3: RgbaImage,
    pub small5: RgbaImage,
    pub preview_m: RgbaImage,
    pub preview_f: RgbaImage,
    pub icon_m: RgbaImage,
    pub icon_f: RgbaImage,
}
fn validate_image(img: &RgbaImage) -> io::Result<()> {
    if !matches!(img.dimensions(), (100, 150) | (40, 60) | (68, 68)) {
        return Err(invalid(
            "表情图片应为 100×150、40×60 或 68×68 像素的透明 PNG。",
        ));
    }
    if !img.pixels().any(|p| p[3] < 255) {
        return Err(invalid("请使用带透明背景的表情 PNG。"));
    }
    Ok(())
}
pub fn build_images(
    input: &RgbaImage,
    head_m: Option<&RgbaImage>,
    head_f: Option<&RgbaImage>,
) -> io::Result<FaceImages> {
    validate_image(input)?;
    let large = if input.width() == 68 {
        let mut c = Canvas::new(100, 150);
        c.draw(input, 16, 0, false);
        c.finish()
    } else {
        nearest(input, 100, 150)
    };
    let small3 = nearest(&large, 40, 60);
    let small5 = flip(&small3);
    let preview = |head: Option<&RgbaImage>| -> io::Result<RgbaImage> {
        let mut c = Canvas::new(100, 150);
        if let Some(head) = head {
            c.draw(head, 0, 0, false);
        }
        c.draw(&large, 0, 0, false);
        crop(&c.finish(), 16, 0, 68, 68)
    };
    let preview_m = preview(head_m)?;
    let preview_f = preview(head_f)?;
    let icon_m = nearest(&crop(&preview_m, 13, 18, 42, 42)?, 28, 28);
    let icon_f = nearest(&crop(&preview_f, 13, 18, 42, 42)?, 28, 28);
    let mut result = FaceImages {
        large,
        small3,
        small5,
        preview_m,
        preview_f,
        icon_m,
        icon_f,
    };
    for img in [
        &mut result.large,
        &mut result.small3,
        &mut result.small5,
        &mut result.preview_m,
        &mut result.preview_f,
        &mut result.icon_m,
        &mut result.icon_f,
    ] {
        normalize_png(img);
    }
    Ok(result)
}
fn import_name(path: &Path) -> String {
    let name = path
        .file_name()
        .map(|x| x.to_string_lossy())
        .unwrap_or_default();
    let stem = name
        .rsplit_once('.')
        .map_or(name.as_ref(), |(s, _)| s)
        .trim();
    if stem.is_empty() {
        "自制表情".into()
    } else {
        stem.into()
    }
}
pub fn import(source: &Path, root: &Path, actor_base: &Path) -> io::Result<Entry> {
    if !source.is_file() || fs::metadata(source)?.len() > 16 * 1024 * 1024 {
        return Err(invalid("请选择不超过 16 MiB 的 PNG 表情。"));
    }
    let bytes = fs::read(source)?;
    if !bytes.starts_with(b"\x89PNG\r\n\x1a\n") {
        return Err(invalid("PNG required"));
    }
    let input = decode_image(&bytes)?;
    let head = |suffix: &str| {
        fs::read(actor_base.join(format!("model_{suffix}head.png")))
            .ok()
            .and_then(|x| decode_image(&x).ok())
    };
    let m = head("m");
    let f = head("f");
    let images = build_images(&input, m.as_ref(), f.as_ref())?;
    let name = import_name(source);
    fs::create_dir_all(root)?;
    let id = loop {
        let n = (Uuid::new_v4().as_u128() % (i32::MAX - FIRST_ID) as u128) as i32 + FIRST_ID;
        if !directory_for(root, n).exists() {
            break n;
        }
    };
    let stage = root.join(format!(".import-{}", Uuid::new_v4().simple()));
    fs::create_dir(&stage)?;
    let result = (|| {
        for (file, img) in [
            ("large.png", &images.large),
            ("small3.png", &images.small3),
            ("small5.png", &images.small5),
            ("preview_m.png", &images.preview_m),
            ("preview_f.png", &images.preview_f),
            ("icon_m.png", &images.icon_m),
            ("icon_f.png", &images.icon_f),
        ] {
            fs::write(stage.join(file), encode_png(img)?)?;
        }
        fs::write(stage.join("name.txt"), &name)?;
        let dest = directory_for(root, id);
        if dest.exists() {
            return Err(io::Error::new(
                io::ErrorKind::AlreadyExists,
                "face ID raced",
            ));
        }
        fs::rename(&stage, dest)?;
        Ok(Entry { id, name })
    })();
    if result.is_err() {
        let _ = fs::remove_dir_all(stage);
    }
    result
}
