use super::*;
use yeguo_raster::{RgbaImage, crop};
use yeguo_studio_core::motion::{self, Step};
/// Actual local-frame and supported portrait-H5 acquisition. Explicit root order from host.
pub struct LocalAnimation<'a> {
    pub roots: Vec<PathBuf>,
    pub app: &'a Path,
    pub source_root: &'a Path,
}
impl LocalAnimation<'_> {
    fn find(&self, relative: &str) -> Option<PathBuf> {
        self.roots
            .iter()
            .map(|r| r.join(relative))
            .find(|p| p.is_file())
    }
    fn metadata(&self, relative: &str) -> io::Result<Option<Value>> {
        self.find(relative)
            .map(|p| serde_json::from_slice(&fs::read(p)?).map_err(invalid))
            .transpose()
    }
    fn recover_primary(&self, source: &Path, primary: &Path, code: &str) -> io::Result<RgbaImage> {
        let mut img = decode_image(&fs::read(primary)?)?;
        if img.dimensions() != (100, 150) {
            return Ok(img);
        }
        let parent = source.parent().unwrap_or(Path::new("."));
        let package = std::iter::once(parent.join("asset.zip"))
            .chain(
                ["h5_costumes", "cache/h5_costumes", "Assets/CostumeSamples"]
                    .iter()
                    .filter_map(|r| self.find(&format!("{r}/{code}/asset.zip"))),
            )
            .find(|p| p.is_file());
        let png = std::iter::once(parent.join("source.png"))
            .chain(
                ["h5_costumes", "cache/h5_costumes"]
                    .iter()
                    .filter_map(|r| self.find(&format!("{r}/{code}/source.png"))),
            )
            .find(|p| p.is_file());
        let resolved = if let Some(package) = package {
            let (info, image) = yeguo_h5_package::extract_primary_image(fs::File::open(package)?)?;
            if !info.code.eq_ignore_ascii_case(code) {
                return Err(invalid("primary code mismatch"));
            }
            Some(image)
        } else {
            png.map(|p| decode_image(&fs::read(p)?)).transpose()?
        };
        if let Some(p) = resolved.filter(|p| matches!(p.dimensions(), (700, 840) | (160, 60))) {
            img = p;
        }
        Ok(img)
    }
    fn template(
        &self,
        part: &str,
        sex: i32,
        atlas: &RgbaImage,
        png: &[u8],
    ) -> io::Result<ImportedTemplate> {
        let name = format!(
            "yeguo_{part}_{}_compact.ase",
            if sex == 1 { "m" } else { "f" }
        );
        let source = [
            self.app.join("PicaTemplate").join(&name),
            self.source_root
                .join("Tools/PicaTemplate/output")
                .join(&name),
        ]
        .into_iter()
        .find(|p| p.is_file())
        .ok_or_else(|| io::Error::new(io::ErrorKind::NotFound, "template missing"))?;
        let doc = load_doc(&source)?;
        template::import_template(&doc.ase, doc.manifest, part, 700, 840, atlas.as_raw(), png)
            .map_err(invalid)
    }
}
fn atlas(primary: &RgbaImage, frame: &RgbaImage, part: &str) -> io::Result<RgbaImage> {
    if frame.dimensions() == (700, 840) {
        return Ok(frame.clone());
    }
    if frame.dimensions() != (100, 150) {
        return Err(invalid("unsupported animation frame dimensions"));
    }
    let head = matches!(part, "hair" | "hats" | "bear" | "glas" | "mask");
    let mut atlas = RgbaImage::new(700, 840);
    let (w, h) = primary.dimensions();
    if (w, h) == (700, 840) {
        atlas = primary.clone()
    } else if (w, h) == (160, 60) && head {
        image::imageops::replace(&mut atlas, &crop(primary, 40, 0, 40, 60)?, 0, 0);
        image::imageops::replace(&mut atlas, &crop(primary, 120, 0, 40, 60)?, 0, 420);
    } else if h == 60 && w >= 40 && w % 40 == 0 && head {
        image::imageops::replace(&mut atlas, &crop(primary, 0, 0, 40, 60)?, 0, 0);
    } else if (w, h) != (100, 150) {
        return Err(invalid("unsupported static directional atlas"));
    }
    let y = if head {
        0
    } else if part == "wing" {
        450
    } else {
        300
    };
    image::imageops::replace(&mut atlas, frame, 600, y);
    Ok(atlas)
}
fn zip_animation(path: &Path, code: &str) -> io::Result<Option<(Vec<RgbaImage>, bool)>> {
    let Some(strip) = yeguo_h5_package::studio_animation_strip(fs::File::open(path)?, code)? else {
        return Ok(None);
    };
    let w = if strip.height() == 840 { 700 } else { 100 };
    let atlas = strip.height() == 840;
    let mut frames = Vec::new();
    for i in 0..strip.width().div_ceil(w) {
        let actual = w.min(strip.width() - i * w);
        let img = crop(&strip, i * w, 0, actual, strip.height())?;
        let mut frame = RgbaImage::new(w, strip.height());
        image::imageops::replace(&mut frame, &img, 0, 0);
        frames.push(frame);
    }
    Ok(Some((frames, atlas)))
}
impl AnimationSource for LocalAnimation<'_> {
    fn try_create(
        &mut self,
        source: &Path,
        primary: &Path,
        code: Option<&str>,
        part: &str,
        sex: i32,
    ) -> io::Result<Option<ImportedTemplate>> {
        let Some(code) = code else { return Ok(None) };
        let cached = self.find(&format!("Assets/Dynamic/{code}/meta.json"));
        let mut motion_name = None;
        let mut available = 0;
        if let Some(meta) = &cached {
            let v: Value = serde_json::from_slice(&fs::read(meta)?).map_err(invalid)?;
            motion_name = v["motionName"].as_str().map(str::to_owned);
            available = v["frames"]
                .as_u64()
                .and_then(|n| usize::try_from(n).ok())
                .ok_or_else(|| invalid("missing frame count"))?;
        } else if let Some(settings) = self.metadata("data/costume_render_meta.json")? {
            motion_name = settings[code]["motionName"].as_str().map(str::to_owned);
        }
        let strip = if source
            .extension()
            .is_some_and(|s| s.eq_ignore_ascii_case("zip"))
        {
            zip_animation(source, code)?
        } else {
            None
        };
        if let Some(s) = &strip {
            available = s.0.len()
        } else if cached.is_none() {
            if motion_name.as_deref().is_some_and(|s| !s.trim().is_empty()) {
                return Err(io::Error::new(
                    io::ErrorKind::NotFound,
                    "declared animation frames unavailable",
                ));
            }
            return Ok(None);
        }
        if !(1..=256).contains(&available) {
            return Err(invalid("invalid animation frame count"));
        }
        let name = motion_name
            .filter(|s| !s.trim().is_empty())
            .unwrap_or_else(|| "local-frames".into());
        let known = self
            .metadata("data/costume_motion_timing.json")?
            .and_then(|v| v[&name].as_array().cloned())
            .unwrap_or_default()
            .into_iter()
            .map(|v| {
                Ok(Step {
                    frame: v["frame"]
                        .as_i64()
                        .and_then(|n| i32::try_from(n).ok())
                        .ok_or_else(|| invalid("invalid frame"))?,
                    duration: v["duration"]
                        .as_i64()
                        .and_then(|n| i32::try_from(n).ok())
                        .ok_or_else(|| invalid("invalid frame duration"))?,
                })
            })
            .collect::<io::Result<Vec<_>>>()?;
        let steps = motion::preview_steps(
            Some(&name),
            &(1..=available as i32).collect::<Vec<_>>(),
            &known,
            true,
        );
        if !(1..=256).contains(&steps.len())
            || steps.iter().any(|s| {
                s.frame < 1 || s.frame > available as i32 || !(10..=65535).contains(&s.duration)
            })
        {
            return Err(invalid("invalid animation timeline"));
        }
        let primary_img = self.recover_primary(source, primary, code)?;
        let folder = primary
            .parent()
            .unwrap_or(Path::new("."))
            .join("AnimationSource");
        fs::create_dir_all(&folder)?;
        let mut docs = vec![];
        let mut originals = vec![];
        for (i, s) in steps.iter().enumerate() {
            let index = (s.frame - 1) as usize;
            let frame = if let Some(strip) = &strip {
                strip.0[index].clone()
            } else {
                let p = cached
                    .as_ref()
                    .unwrap()
                    .parent()
                    .unwrap()
                    .join(format!("{index:02}.png"));
                decode_image(&fs::read(p)?)?
            };
            let a = atlas(&primary_img, &frame, part)?;
            let png = yeguo_hair_rig_adapter::encode_skia_png(&a)?;
            let doc = self.template(part, sex, &a, &png)?;
            let stem = folder.join(format!("{i:03}"));
            fs::write(stem.with_extension("png"), &png)?;
            fs::write(stem.with_extension("ase"), &doc.ase)?;
            fs::write(
                stem.with_extension("yeguo.json"),
                serde_json::to_vec_pretty(&doc.manifest).map_err(invalid)?,
            )?;
            originals.push(STANDARD.encode(&png));
            docs.push(doc);
        }
        let frames: Vec<_> = docs
            .iter()
            .zip(&steps)
            .map(|(d, s)| (d.ase.as_slice(), s.duration as u16))
            .collect();
        let ase = template::combine_animation(&frames).map_err(invalid)?;
        let mut manifest = docs.remove(0).manifest;
        manifest["smallCharacterSource"] = json!(if primary_img.width() == 100 {
            "missing"
        } else if strip.as_ref().is_some_and(|s| s.1) {
            "animated-atlas"
        } else {
            "static-original"
        });
        manifest["baseAtlasFramesPng"] = json!(originals);
        manifest["animationMotion"] = json!(name);
        manifest["animationSourceFrames"] =
            json!(steps.iter().map(|s| s.frame).collect::<Vec<_>>());
        manifest["animationDurations"] =
            json!(steps.iter().map(|s| s.duration).collect::<Vec<_>>());
        if primary_img.dimensions() == (160, 60) && !strip.as_ref().is_some_and(|s| s.1) {
            manifest["originalCompactDirectionsPng"] =
                json!(STANDARD.encode(yeguo_hair_rig_adapter::encode_skia_png(&primary_img)?))
        }
        Ok(Some(ImportedTemplate { ase, manifest }))
    }
}
