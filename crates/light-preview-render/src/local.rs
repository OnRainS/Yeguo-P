use super::{Catalog, Draw, Flags, Images, crop};
use image::RgbaImage;
use std::{
    collections::{HashMap, HashSet},
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
};
const MAX: u64 = 32 * 1024 * 1024;
pub trait NativePreview {
    fn flash_available(&self, code: &str) -> bool;
    fn frame(&mut self, code: &str, class_name: &str) -> Option<RgbaImage>;
}
pub struct LocalPreview<'a> {
    pub base: &'a Path,
    pub resources: &'a Path,
    pub preview_cache: &'a Path,
    pub codes: HashSet<String>,
    pub render_flags: HashMap<String, Flags>,
    pub archives: HashMap<String, PathBuf>,
    pub native: &'a mut dyn NativePreview,
}
fn ext(path: &Path, s: &str) -> bool {
    path.extension()
        .and_then(|v| v.to_str())
        .is_some_and(|v| v.eq_ignore_ascii_case(s))
}
impl LocalPreview<'_> {
    fn loose(&self, k: &str) -> PathBuf {
        self.resources.join("h5_costumes").join(k)
    }
    fn packed(&self, k: &str) -> PathBuf {
        self.resources.join("CostumePacks").join(format!("{k}.ygc"))
    }
    fn cached(&self, k: &str) -> Option<PathBuf> {
        let dir = self.preview_cache.join("zips");
        if let Ok(es) = fs::read_dir(&dir) {
            for e in es.flatten() {
                if ext(&e.path(), "zip")
                    && e.file_name()
                        .to_string_lossy()
                        .to_ascii_lowercase()
                        .starts_with(&format!("{}_", k.to_ascii_lowercase()))
                    && e.path().is_file()
                {
                    return Some(e.path());
                }
            }
        }
        let p = dir.join(format!("{k}.zip"));
        p.is_file().then_some(p)
    }
    fn garment(&mut self, k: &str, layer: &str, masked: bool) -> Option<RgbaImage> {
        let loose = self.loose(k);
        let masked_path = loose.join(format!("{layer}_masked.png"));
        let file = if masked && masked_path.is_file() {
            masked_path
        } else {
            loose.join(format!("{layer}.png"))
        };
        if file.is_file() {
            return open_image(&file);
        }
        if loose.join("player_override.flag").is_file() {
            return None;
        }
        let packed = self.packed(k);
        let archive = if packed.is_file() {
            Some(packed)
        } else if fs::read_dir(&loose)
            .ok()
            .is_some_and(|mut es| es.any(|e| e.ok().is_some_and(|x| ext(&x.path(), "png"))))
        {
            None
        } else {
            self.cached(k).or_else(|| self.archives.get(k).cloned())
        };
        if let Some(p) = archive
            && let Some(img) = archive_image(&p, k, layer, masked)
        {
            return Some(img);
        }
        if !self.native.flash_available(k) {
            return None;
        }
        let class = if layer == "head_back" {
            format!("{k}_back")
        } else {
            k.into()
        };
        let img = self.native.frame(k, &class)?;
        let c = crop(img.width(), img.height(), layer)?;
        Some(image::imageops::crop_imm(&img, c.x, c.y, c.width, c.height).to_image())
    }
}
impl Catalog for LocalPreview<'_> {
    fn available(&self, k: &str) -> bool {
        self.packed(k).is_file()
            || self.loose(k).is_dir()
            || self.native.flash_available(k)
            || self.cached(k).is_some()
    }
    fn metadata(&self, k: &str) -> bool {
        self.codes.contains(&k.to_ascii_lowercase())
    }
    fn flags(&self, k: &str) -> Flags {
        self.render_flags.get(k).copied().unwrap_or_default()
    }
}
impl Images for LocalPreview<'_> {
    fn load(&mut self, d: &Draw) -> Option<RgbaImage> {
        match d {
            Draw::Base { file, .. } => [
                self.base.join("Assets/ActorBase").join(file),
                self.base.join("Assets/Preview/ActorBase").join(file),
                self.base.join("../../Assets/ActorBase").join(file),
            ]
            .into_iter()
            .find(|p| p.is_file())
            .and_then(|p| open_image(&p)),
            Draw::Garment {
                code,
                layer,
                masked,
                ..
            } => self.garment(code, layer, *masked),
        }
    }
}
fn decode(b: &[u8]) -> Option<RgbaImage> {
    let mut reader = image::ImageReader::with_format(io::Cursor::new(b), image::ImageFormat::Png);
    let mut lim = image::Limits::default();
    lim.max_image_width = Some(4096);
    lim.max_image_height = Some(4096);
    lim.max_alloc = Some(128 * 1024 * 1024);
    reader.limits(lim);
    reader.decode().ok().map(|x| x.to_rgba8())
}
fn bounded(file: impl Read) -> Option<Vec<u8>> {
    let mut b = vec![];
    file.take(MAX + 1).read_to_end(&mut b).ok()?;
    (b.len() as u64 <= MAX).then_some(b)
}
fn open_image(p: &Path) -> Option<RgbaImage> {
    decode(&bounded(fs::File::open(p).ok()?)?)
}
fn entry(z: &mut zip::ZipArchive<fs::File>, n: &str) -> Option<Vec<u8>> {
    let f = z.by_name(n).ok()?;
    if f.size() > MAX {
        return None;
    }
    bounded(f)
}
fn archive_image(p: &Path, k: &str, layer: &str, masked: bool) -> Option<RgbaImage> {
    let mut z = zip::ZipArchive::new(fs::File::open(p).ok()?).ok()?;
    if ext(p, "ygc") {
        let b = if masked {
            entry(&mut z, &format!("{layer}_masked.png"))
                .or_else(|| entry(&mut z, &format!("{layer}.png")))
        } else {
            entry(&mut z, &format!("{layer}.png"))
        }?;
        return decode(&b);
    }
    let data: serde_json::Value = serde_json::from_slice(&entry(&mut z, "data.json")?).ok()?;
    let syms = data.get("symbols")?.as_array()?;
    let class = if layer == "head_back" {
        format!("{k}_back")
    } else {
        k.into()
    };
    let find = |cl: &str| {
        syms.iter().find(|s| {
            s.get("className")
                .and_then(|x| x.as_str())
                .is_some_and(|x| x.eq_ignore_ascii_case(cl))
                && s.get("path").is_some()
        })
    };
    let n = find(&class).or_else(|| find(k))?.get("path")?.as_str()?;
    let img = decode(&entry(&mut z, n)?)?;
    let c = crop(img.width(), img.height(), layer)?;
    Some(image::imageops::crop_imm(&img, c.x, c.y, c.width, c.height).to_image())
}
pub fn load_catalog(data: &str) -> Result<HashSet<String>, serde_json::Error> {
    let a: Vec<serde_json::Value> = serde_json::from_str(data)?;
    Ok(a.iter()
        .filter(|x| x.is_object())
        .map(|x| {
            super::code(
                x.get("sex").and_then(|x| x.as_i64()).unwrap_or(0) as i32,
                x.get("part").and_then(|x| x.as_str()).unwrap_or(""),
                x.get("serial").and_then(|x| x.as_i64()).unwrap_or(0) as i32,
            )
            .to_ascii_lowercase()
        })
        .collect())
}
pub fn load_flags(data: &str) -> Result<HashMap<String, Flags>, serde_json::Error> {
    let a: HashMap<String, serde_json::Value> = serde_json::from_str(data)?;
    Ok(a.iter()
        .map(|(k, v)| {
            (
                k.to_owned(),
                Flags {
                    cover_head: v.get("coverHead").and_then(|x| x.as_bool()) == Some(true),
                    display_template: v.get("displaytemplate").and_then(|x| x.as_bool())
                        == Some(true),
                    use_mask: v.get("useMask").and_then(|x| x.as_bool()) == Some(true),
                },
            )
        })
        .collect())
}
