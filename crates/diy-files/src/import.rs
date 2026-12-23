use super::{invalid, load, read_render, save};
use std::{fs, io, path::Path};
use uuid::Uuid;
use yeguo_diy_core::{self as core, CostumeKey, Garment, ImportRequest, RenderSettings};

// Adapter owns filesystem transaction; the actual image/package processor is a replaceable port.
pub trait Processor {
    fn supported_image(&mut self, png: &Path, part: &str) -> io::Result<bool>;
    fn process_loose(
        &mut self,
        png: &Path,
        code: &str,
        part: &str,
        destination: &Path,
        use_mask: bool,
    ) -> io::Result<()>;
    fn process_package(
        &mut self,
        zip: &Path,
        code: &str,
        part: &str,
        destination: &Path,
        use_mask: bool,
        source_code: Option<&str>,
    ) -> io::Result<()>;
    fn create_single_package(
        &mut self,
        entry: &Garment,
        costumes: &Path,
        destination: &Path,
    ) -> io::Result<()>;
}
pub struct Request<'a> {
    pub png: &'a Path,
    pub name: &'a str,
    pub part: &'a str,
    pub sex: i32,
    pub data: &'a Path,
    pub costumes: &'a Path,
    pub official: &'a [CostumeKey],
    pub source_package: Option<&'a Path>,
    pub source_symbol: Option<&'a str>,
    pub source_yg: Option<&'a str>,
    pub render: Option<RenderSettings>,
    pub auto_generated_action_poses: bool,
}
pub fn import(processor: &mut impl Processor, req: Request<'_>) -> io::Result<Garment> {
    let name = req.name.trim();
    if name.is_empty() || name.encode_utf16().count() > 60 {
        return Err(invalid("name length"));
    }
    if core::part_slot(req.part).is_none() {
        return Err(invalid("unsupported part"));
    }
    if !(0..=2).contains(&req.sex) {
        return Err(invalid("invalid sex"));
    }
    let ext = req.png.extension().and_then(|s| s.to_str()).unwrap_or("");
    if !ext.eq_ignore_ascii_case("png") {
        return Err(invalid("PNG required"));
    }
    let size = fs::metadata(req.png)?.len();
    if size > 16 * 1024 * 1024 {
        return Err(invalid("image >16MB"));
    }
    let supported = processor.supported_image(req.png, req.part)?;
    if !supported {
        return Err(invalid("unsupported image"));
    }
    fs::create_dir_all(req.data)?;
    fs::create_dir_all(req.costumes)?;
    let mut items = load(req.data)?;
    let hex = Uuid::new_v4().simple().to_string();
    let entry = core::allocate(
        ImportRequest {
            name,
            part: req.part,
            sex: req.sex,
            extension: ".png",
            image_bytes: size,
            image_supported: supported,
            source_yg_code: req.source_yg,
            generated_hex: &hex,
            render: req
                .render
                .or_else(|| read_render(req.data, req.source_symbol)),
            auto_generated_action_poses: req.auto_generated_action_poses,
        },
        &items,
        req.official,
        |code| req.costumes.join(code).is_dir(),
    )
    .map_err(|e| invalid(format!("{e:?}")))?;
    let code = core::code(&entry);
    let destination = req.costumes.join(&code);
    // Caller serializes library mutations. Exclusive creation prevents rollback deleting existing resources.
    fs::create_dir(&destination)?;
    let result = (|| {
        if let Some(zip) = req.source_package {
            processor.process_package(
                zip,
                &code,
                req.part,
                &destination,
                entry.render.use_mask,
                req.source_symbol,
            )?;
        } else {
            processor.process_loose(
                req.png,
                &code,
                req.part,
                &destination,
                entry.render.use_mask,
            )?;
        }
        if !destination.join("catalog.png").is_file()
            || !fs::read_dir(&destination)?.any(|item| {
                item.ok().is_some_and(|item| {
                    item.path().is_file()
                        && item.file_name().to_str().is_some_and(|n| {
                            let n = n.to_ascii_lowercase();
                            n.starts_with("dir") && n.ends_with(".png") && n.contains('_')
                        })
                })
            })
        {
            return Err(invalid("missing wearable frames"));
        }
        if req.source_package.is_none() {
            processor.create_single_package(
                &entry,
                req.costumes,
                &destination.join("asset.zip"),
            )?;
        }
        if !destination.join("asset.zip").is_file() {
            return Err(invalid("missing package"));
        }
        fs::write(destination.join("player_override.flag"), "diy")?;
        items.push(entry.clone());
        save(req.data, &items)?;
        Ok(entry)
    })();
    if result.is_err() {
        fs::remove_dir_all(destination)?;
    }
    result
}
