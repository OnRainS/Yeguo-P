use super::*;
use crate::pixels::{RgbaImage, apply_alpha, crop, decode_image, encode_skia_png};
#[derive(Debug, Clone, PartialEq, Eq, serde::Serialize)]
pub struct PackageImage {
    pub image_path: String,
    pub code: String,
    pub part: Option<String>,
    pub sex: Option<i32>,
    pub name: Option<String>,
    pub yg_code: Option<String>,
}
fn find_primary<'a>(data: &'a Value, code: &str) -> Option<&'a Value> {
    objects(&data["symbols"]).find(|s| {
        strval(&s["className"]).is_some_and(|v| v.eq_ignore_ascii_case(code))
            && nonblank(&s["path"]).is_some()
    })
}
fn parse<R: Read + Seek>(z: &mut ZipArchive<R>) -> io::Result<(PackageImage, Value)> {
    if !has(z, "library.json") {
        return Err(invalid("root library.json missing"));
    }
    let data = read_json(z, "data.json")?;
    if !data["symbols"].is_array() {
        return Err(invalid("symbols missing"));
    }
    let code = objects(&data["symbols"])
        .filter_map(|s| strval(&s["className"]))
        .find_map(|c| {
            if c.to_ascii_lowercase().contains("_animate") {
                None
            } else {
                code_regex().find(&c).map(|m| m.as_str().to_lowercase())
            }
        })
        .ok_or_else(|| invalid("no official-style resource code"))?;
    let primary = find_primary(&data, &code).ok_or_else(|| invalid("no primary symbol"))?;
    let image_path = nonblank(&primary["path"]).unwrap().replace('\\', "/");
    if !image_path.to_ascii_lowercase().starts_with("symbols/") || !has(z, &image_path) {
        return Err(invalid("primary picture missing"));
    }
    let metadata = if has(z, "yeguo_resource.json") {
        read_json(z, "yeguo_resource.json")?
    } else {
        Value::Null
    };
    let part = strval(&metadata["part"]).or_else(|| {
        code_regex()
            .captures(&code)?
            .name("part")
            .map(|m| m.as_str().to_lowercase())
    });
    let sex = int(&metadata["sex"])
        .and_then(|n| i32::try_from(n).ok())
        .or(Some(if code.starts_with("m_") {
            1
        } else if code.starts_with("f_") {
            2
        } else {
            0
        }));
    Ok((
        PackageImage {
            image_path: String::new(),
            code,
            part,
            sex,
            name: strval(&metadata["name"]),
            yg_code: strval(&metadata["ygCode"]),
        },
        data,
    ))
}
pub fn read_package<R: Read + Seek>(reader: R) -> io::Result<PackageImage> {
    let mut z = archive(reader)?;
    Ok(parse(&mut z)?.0)
}
pub fn read_package_path(path: &Path) -> io::Result<PackageImage> {
    read_package(File::open(path)?)
}
pub fn validate_official_layout<R: Read + Seek>(reader: R) -> io::Result<()> {
    let mut z = archive(reader)?;
    let data = read_json(&mut z, "data.json")?;
    let library = read_json(&mut z, "library.json")?;
    if int(&data["root"]) != Some(0)
        || data["symbols"].as_array().is_none_or(|v| v.len() < 2)
        || !objects(&data["symbols"]).any(|v| int(&v["type"]) == Some(5))
    {
        return Err(invalid("invalid symbol root graph"));
    }
    if !library["assets"].is_array()
        || library["libraryArgs"]
            .as_array()
            .is_none_or(|v| v.len() < 2)
        || strval(&library["libraryArgs"][0]).as_deref() != Some("data.json")
        || strval(&library["libraryArgs"][1]) != strval(&data["uuid"])
        || strval(&library["libraryType"]).as_deref()
            != Some("swf.exporters.animate.AnimateLibrary")
    {
        return Err(invalid("library graph mismatch"));
    }
    for s in objects(&data["symbols"]) {
        for field in ["path", "alpha"] {
            if let Some(p) = nonblank(&s[field])
                && !has(&mut z, &p)
            {
                return Err(invalid("missing symbol reference"));
            }
        }
    }
    for s in objects(&library["assets"]) {
        if nonblank(&s["path"]).is_none_or(|p| !has(&mut z, &p)) {
            return Err(invalid("missing asset reference"));
        }
    }
    if !objects(&data["symbols"]).any(|v| {
        int(&v["type"]) == Some(0)
            && nonblank(&v["className"]).is_some()
            && nonblank(&v["path"]).is_some()
    }) {
        return Err(invalid("no picture symbol"));
    }
    Ok(())
}
pub fn extract_primary_image<R: Read + Seek>(reader: R) -> io::Result<(PackageImage, RgbaImage)> {
    let mut z = archive(reader)?;
    let (info, data) = parse(&mut z)?;
    let symbol = find_primary(&data, &info.code).ok_or_else(|| invalid("no primary symbol"))?;
    let p = nonblank(&symbol["path"]).unwrap().replace('\\', "/");
    let mut img = decode_image(&entry(&mut z, &p)?.ok_or_else(|| missing(&p))?)?;
    if let Some(alpha) = nonblank(&symbol["alpha"])
        && let Some(bytes) = entry(&mut z, &alpha)?
    {
        apply_alpha(&mut img, &decode_image(&bytes)?);
    }
    Ok((info, img))
}
pub fn extract_primary_png(path: &Path, out: &Path) -> io::Result<PackageImage> {
    let (mut info, img) = extract_primary_image(File::open(path)?)?;
    fs::write(out, encode_skia_png(&img)?)?;
    info.image_path = out.to_string_lossy().into();
    Ok(info)
}
pub fn extract_eye_portrait<R: Read + Seek>(
    reader: R,
    code: &str,
) -> io::Result<Option<RgbaImage>> {
    let mut z = archive(reader)?;
    if !has(&mut z, "data.json") {
        return Ok(None);
    }
    let data = read_json(&mut z, "data.json")?;
    let Some(symbol) = objects(&data["symbols"]).find(|v| {
        strval(&v["className"]).is_some_and(|v| v.eq_ignore_ascii_case(&format!("{code}_Animate")))
            && nonblank(&v["path"]).is_some()
    }) else {
        return Ok(None);
    };
    let path = nonblank(&symbol["path"]).unwrap();
    let Some(bytes) = entry(&mut z, &path)? else {
        return Ok(None);
    };
    if bytes.len() > 16 * 1024 * 1024 {
        return Ok(None);
    }
    let Ok(img) = decode_image(&bytes) else {
        return Ok(None);
    };
    if img.width() < 100 || img.height() != 150 || img.width() % 100 != 0 {
        return Ok(None);
    }
    Ok(Some(crop(&img, 0, 0, 100, 150)?))
}
pub fn is_supported_image(bytes: &[u8], part: &str) -> bool {
    decode_image(bytes).is_ok_and(|im| {
        (im.width() == 700 && (780..=1024).contains(&im.height()))
            || (im.width() == 160 && im.height() == 60 && crate::previews::head_part(part))
    })
}

// Identity/code are supplied by the authoritative DIY module (no local ID allocation here).
#[derive(Clone, Debug, serde::Serialize, serde::Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct BundleItem {
    pub id: i32,
    pub serial: i32,
    pub sex: i32,
    pub part: String,
    pub name: String,
    pub yg_code: String,
    pub cover_head: bool,
    pub display_template: bool,
    pub use_mask: bool,
    pub motion_name: Option<String>,
    pub animation_durations: Option<Vec<i32>>,
    pub auto_generated_action_poses: bool,
    #[serde(skip)]
    pub code: String,
    #[serde(skip)]
    pub workshop_yg_code: String,
}
fn checked_item(item: &BundleItem) -> io::Result<()> {
    if !safe_path(&item.code)
        || item.code.contains('/')
        || !code_regex()
            .find(&item.code)
            .is_some_and(|m| m.as_str() == item.code)
    {
        return Err(invalid("invalid DIY runtime resource code"));
    }
    Ok(())
}
fn generate_package<W: Read + Write + Seek>(
    mut writer: W,
    item: &BundleItem,
    folder: &Path,
) -> io::Result<W> {
    checked_item(item)?;
    let folder = folder.join(&item.code);
    let source = folder.join("asset.zip");
    if source.is_file() {
        let mut input = archive(File::open(source)?)?;
        if !has(&mut input, "data.json")
            || !has(&mut input, "library.json")
            || !input
                .file_names()
                .any(|s| s.to_ascii_lowercase().starts_with("symbols/"))
        {
            return Err(invalid("existing H5 ZIP invalid"));
        }
        let mut out = ZipWriter::new(writer);
        for i in 0..input.len() {
            let mut e = input.by_index(i)?;
            let n = e.name().to_owned();
            if n.eq_ignore_ascii_case("yeguo_resource.json") || e.is_dir() {
                continue;
            }
            if n.eq_ignore_ascii_case("data.json") {
                let mut b = Vec::new();
                e.read_to_end(&mut b)?;
                let mut data: Value =
                    serde_json::from_str(&decode_text(&b)?).map_err(io::Error::other)?;
                if let Some(symbols) = data["symbols"].as_array_mut() {
                    for s in symbols.iter_mut().filter(|s| s.is_object()) {
                        if let Some(old) = strval(&s["className"])
                            && code_regex().is_match(&old)
                        {
                            s["className"] = Value::String(
                                code_regex().replace(&old, item.code.as_str()).into_owned(),
                            )
                        }
                    }
                }
                write_json(&mut out, &n, &data, false)?;
            } else {
                out.start_file(
                    n,
                    SimpleFileOptions::default().compression_method(CompressionMethod::Deflated),
                )?;
                io::copy(&mut e, &mut out)?;
            }
        }
        writer = out.finish()?;
    } else {
        let path = ["source.png", "source.jpg", "original.png"]
            .iter()
            .map(|n| folder.join(n))
            .find(|p| p.is_file())
            .ok_or_else(|| missing("source image"))?;
        let image = fs::read(path)?;
        if image.len() as u64 > MAX_ENTRY {
            return Err(invalid("source image too large"));
        }
        let uuid = Uuid::new_v4().simple().to_string();
        let data = json!({"root":0,"uuid":uuid,"version":0.1,"symbols":[{"type":5,"frames":[{}]},{"path":"symbols/1.png","type":0,"className":item.code,"baseClassName":null,"id":1}],"frameRate":24});
        let library = json!({"name":null,"assets":[{"path":"symbols/1.png","type":"IMAGE"},{"path":"data.json","type":"TEXT"}],"rootPath":null,"version":3,"libraryArgs":["data.json",uuid],"libraryType":"swf.exporters.animate.AnimateLibrary"});
        let mut out = ZipWriter::new(writer);
        write_bytes(&mut out, "symbols/1.png", &image)?;
        write_json(&mut out, "data.json", &data, false)?;
        write_json(&mut out, "library.json", &library, false)?;
        writer = out.finish()?;
    }
    writer.rewind()?;
    validate_official_layout(&mut writer)?;
    writer.rewind()?;
    Ok(writer)
}
pub fn create_single_package(
    item: &BundleItem,
    costume_folder: &Path,
    out: &Path,
) -> io::Result<()> {
    atomic_output(out, |file| {
        drop(generate_package(file, item, costume_folder)?);
        Ok(())
    })
}
pub fn export_bundle(items: &[BundleItem], costume_folder: &Path, out: &Path) -> io::Result<()> {
    if items.is_empty() {
        return Err(invalid("no DIY items"));
    }
    atomic_output(out, |file| {
        let mut bundle = ZipWriter::new(file);
        let mut manifest = Vec::new();
        let mut render = serde_json::Map::new();
        let mut index = Vec::new();
        let mut names = serde_json::Map::new();
        let mut seen = HashSet::new();
        for item in items {
            checked_item(item)?;
            if !seen.insert(&item.code) {
                return Err(invalid("duplicate DIY runtime code"));
            }
            let nested =
                generate_package(Cursor::new(Vec::new()), item, costume_folder)?.into_inner();
            let relative = format!("costumes/{}/asset.zip", item.code);
            write_bytes(&mut bundle, &relative, &nested)?;
            let settings = json!({"coverHead":item.cover_head,"displaytemplate":item.display_template,"useMask":item.use_mask,"motionName":item.motion_name.as_deref().unwrap_or("")});
            manifest.push(json!({"code":item.code,"ygCode":item.workshop_yg_code,"name":item.name,"part":item.part,"sex":item.sex,"serial":item.serial,"package":relative,"autoGeneratedActionPoses":item.auto_generated_action_poses,"renderConfig":settings}));
            let mut settings = settings;
            settings["type"] = json!(item.part);
            render.insert(item.code.clone(), settings);
            index.push(json!({"type":item.id,"serial":item.serial,"part":item.part,"sex":item.sex,"logical":format!("player:{}",item.workshop_yg_code),"url":relative,"name":item.name}));
            names.insert(item.id.to_string(), json!(item.name));
        }
        write_json(
            &mut bundle,
            "data/costume_render_meta.json",
            &Value::Object(render),
            true,
        )?;
        write_json(
            &mut bundle,
            "data/diy_garments.json",
            &serde_json::to_value(items).map_err(io::Error::other)?,
            true,
        )?;
        write_json(
            &mut bundle,
            "data/h5_costume_index.json",
            &json!({"items":index}),
            true,
        )?;
        write_json(
            &mut bundle,
            "data/costume_names.json",
            &Value::Object(names),
            true,
        )?;
        write_json(
            &mut bundle,
            "yeguo_bundle.json",
            &json!({"format":"YeGuo.DIY.Bundle","version":2,"description":"Official-style H5 asset.zip layout with separate YeGuo local render metadata.","items":manifest}),
            true,
        )?;
        drop(bundle.finish()?);
        Ok(())
    })
}
