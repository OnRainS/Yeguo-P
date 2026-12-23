use super::*;
use crate::pixels::{
    RgbaImage, apply_alpha, crop, decode_image, encode_skia_png, fit, flip, masked, nearest,
};
pub type PreviewEntries = BTreeMap<String, Vec<u8>>;
pub(crate) fn head_part(part: &str) -> bool {
    ["hair", "hats", "bear", "glas", "mask"]
        .iter()
        .any(|p| p.eq_ignore_ascii_case(part))
}
fn save(entries: &mut PreviewEntries, n: &str, img: &RgbaImage) -> io::Result<()> {
    entries.insert(n.to_owned(), encode_skia_png(img)?);
    Ok(())
}
fn direction(img: &RgbaImage, front: u32, back: u32, dir: u32) -> io::Result<RgbaImage> {
    let y = if matches!(dir, 3 | 5) { front } else { back };
    let c = crop(img, 0, y, 40, 60)?;
    Ok(if matches!(dir, 1 | 5) { flip(&c) } else { c })
}
fn body_count(img: &RgbaImage, y: u32) -> u32 {
    let mut first = 0;
    let mut count = 0;
    for i in 0..15 {
        let mut visible = 0;
        for row in y..y + 60 {
            for col in i * 40..i * 40 + 40 {
                if img.get_pixel(col, row)[3] > 16 {
                    visible += 1
                }
            }
        }
        if i == 0 {
            first = visible
        }
        if visible < 10.max(first / 10) {
            break;
        }
        count += 1;
    }
    count
}
fn small_motion(
    img: &RgbaImage,
    y: u32,
    count: u32,
    layer: &str,
    d: u32,
    mirror: u32,
    out: &mut PreviewEntries,
) -> io::Result<()> {
    if count < 2 {
        return Ok(());
    }
    for i in 0..count {
        let c = crop(img, i * 40, y, 40, 60)?;
        save(out, &format!("small_dir{d}_{layer}_{i:02}.png"), &c)?;
        save(
            out,
            &format!("small_dir{mirror}_{layer}_{i:02}.png"),
            &flip(&c),
        )?
    }
    Ok(())
}
fn standard(
    img: &RgbaImage,
    part: &str,
    use_mask: bool,
    out: &mut PreviewEntries,
) -> io::Result<()> {
    let head = head_part(part);
    let front = crop(img, 600, 0, 100, 150)?;
    let back = crop(img, 600, 150, 100, 150)?;
    let body = crop(img, 600, 300, 100, 150)?;
    let wing = crop(img, 600, 450, 100, 150)?;
    save(out, "catalog.png", if head { &front } else { &body })?;
    save(out, "head_front.png", &front)?;
    save(out, "head_back.png", &back)?;
    save(out, "body.png", &body)?;
    save(out, "wing_mask.png", &wing)?;
    if use_mask {
        save(out, "head_front_masked.png", &masked(front.clone()))?;
        save(out, "head_back_masked.png", &masked(back.clone()))?
    }
    if matches!(part, "clot" | "coat" | "cset") {
        for (n, y, count) in [
            ("pose_front_arm_primary.png", 120, 15),
            ("pose_front_arm_secondary.png", 180, 9),
            ("pose_back_arm_primary.png", 540, 15),
            ("pose_back_arm_secondary.png", 600, 9),
        ] {
            save(out, n, &crop(img, 0, y, count * 40, 60)?)?
        }
    }
    if matches!(part, "pant" | "cset") {
        for (n, y, count) in [
            ("pose_front_leg.png", 300, 12),
            ("pose_back_leg.png", 720, 12),
        ] {
            save(out, n, &crop(img, 0, y, count * 40, 60)?)?
        }
    }
    for d in [1, 3, 5, 7] {
        if head || part == "cset" {
            let c = direction(img, 0, 420, d)?;
            save(
                out,
                &format!("dir{d}_head.png"),
                &if use_mask { masked(c) } else { c },
            )?
        }
        if matches!(part, "clot" | "coat" | "cset") {
            save(
                out,
                &format!("dir{d}_body.png"),
                &direction(img, 60, 480, d)?,
            )?;
            save(
                out,
                &format!("dir{d}_arm.png"),
                &direction(img, 120, 540, d)?,
            )?
        }
        if matches!(part, "pant" | "cset") {
            save(
                out,
                &format!("dir{d}_leg.png"),
                &direction(img, 300, 720, d)?,
            )?
        }
        if part == "wing" {
            save(
                out,
                &format!("dir{d}_wing.png"),
                &direction(img, 60, 480, d)?,
            )?
        }
    }
    Ok(())
}
fn compact(img: &RgbaImage, use_mask: bool, out: &mut PreviewEntries) -> io::Result<()> {
    let process = |c: RgbaImage| if use_mask { masked(c) } else { c };
    if img.width() == 160 && img.height() == 60 {
        for (i, d) in [1, 3, 5, 7].iter().enumerate() {
            save(
                out,
                &format!("dir{d}_head.png"),
                &process(crop(img, i as u32 * 40, 0, 40, 60)?),
            )?
        }
        let front = nearest(&process(crop(img, 40, 0, 40, 60)?), 100, 150);
        let back = nearest(&process(crop(img, 120, 0, 40, 60)?), 100, 150);
        save(out, "catalog.png", &front)?;
        save(out, "head_front.png", &front)?;
        save(out, "head_back.png", &back)?;
        return Ok(());
    }
    let first = process(crop(img, 0, 0, 40, 60)?);
    let mirror = flip(&first);
    for d in [1, 3, 5, 7] {
        save(
            out,
            &format!("dir{d}_head.png"),
            if matches!(d, 1 | 5) { &mirror } else { &first },
        )?
    }
    let full = nearest(&first, 100, 150);
    for n in ["catalog.png", "head_front.png", "head_back.png"] {
        save(out, n, &full)?
    }
    Ok(())
}
pub fn image_outputs(
    img: &RgbaImage,
    part: &str,
    use_mask: bool,
    out: &mut PreviewEntries,
) -> io::Result<()> {
    if img.width() >= 700 && img.height() >= 780 {
        standard(img, part, use_mask, out)
    } else if img.height() >= 60 && img.width() >= 40 && head_part(part) {
        compact(img, use_mask, out)
    } else {
        save(out, "catalog.png", &fit(img))
    }
}
fn symbol_image<R: Read + Seek>(
    z: &mut ZipArchive<R>,
    s: &Value,
    apply: bool,
) -> io::Result<RgbaImage> {
    let p = strval(&s["path"]).ok_or_else(|| invalid("image path missing"))?;
    let mut img = decode_image(&entry(z, &p)?.ok_or_else(|| missing(&p))?)?;
    if apply
        && let Some(p) = nonblank(&s["alpha"])
        && let Some(b) = entry(z, &p)?
    {
        apply_alpha(&mut img, &decode_image(&b)?)
    }
    Ok(img)
}
fn old_frame(n: &str) -> bool {
    let s = n.strip_suffix(".png").unwrap_or("");
    ((2..=3).contains(&s.len()) && s.bytes().all(|c| c.is_ascii_digit()))
        || s.strip_prefix("head_front_eye_")
            .is_some_and(|s| !s.is_empty() && s.bytes().all(|c| c.is_ascii_digit()))
}
fn old_small(n: &str) -> bool {
    n.starts_with("small_dir") && n.ends_with(".png") && n["small_dir".len()..].contains('_')
}
pub fn generate_packed_previews<R: Read + Seek>(
    reader: R,
    code: &str,
    part: &str,
    use_mask: bool,
    source_symbol: Option<&str>,
    out: &mut PreviewEntries,
) -> io::Result<()> {
    let mut z = archive(reader)?;
    let data = read_json(&mut z, "data.json")?;
    if !data["symbols"].is_array() {
        return Err(invalid("data.json missing symbols"));
    }
    let symbol_code = source_symbol.unwrap_or(code);
    let primary = objects(&data["symbols"])
        .find(|s| {
            strval(&s["className"]).as_deref() == Some(symbol_code) && s.get("path").is_some()
        })
        .or_else(|| objects(&data["symbols"]).find(|s| s.get("path").is_some()))
        .ok_or_else(|| invalid("no image symbol"))?;
    let img = symbol_image(&mut z, primary, true)?;
    out.retain(|n, _| !old_small(n));
    image_outputs(&img, part, use_mask, out)?;
    if part == "cset" && img.width() >= 600 && img.height() >= 780 {
        let front = body_count(&img, 60);
        if front > 1 {
            small_motion(&img, 60, front, "body", 3, 5, out)?;
            let back = body_count(&img, 480);
            if back > 1 {
                small_motion(&img, 480, back, "body", 7, 1, out)?
            }
        }
    }
    let name = format!("{symbol_code}_Animate");
    if let Some(a) = objects(&data["symbols"]).find(|s| {
        strval(&s["className"]).is_some_and(|s| s.eq_ignore_ascii_case(&name))
            && s.get("path").is_some()
    }) && strval(&a["path"]).is_some_and(|p| has(&mut z, &p))
    {
        let strip = symbol_image(&mut z, a, true)?;
        let count = strip.width().div_ceil(100);
        if strip.height() == 150 && (2..=80).contains(&count) && count * 100 - strip.width() <= 10 {
            out.retain(|n, _| !old_frame(n));
            for i in 0..count {
                let width = 100.min(strip.width() - i * 100);
                let partial = crop(&strip, i * 100, 0, width, 150)?;
                let mut frame = RgbaImage::new(100, 150);
                image::imageops::replace(&mut frame, &partial, 0, 0);
                save(out, &format!("{i:02}.png"), &frame)?;
                if part == "glas" {
                    save(out, &format!("head_front_eye_{i}.png"), &frame)?
                }
                if i == 0 {
                    save(out, "catalog.png", &frame)?;
                    save(
                        out,
                        if head_part(part) {
                            "head_front.png"
                        } else {
                            "body.png"
                        },
                        &frame,
                    )?
                }
            }
            if head_part(part) && img.height() == 60 && img.width() >= 40 {
                small_motion(&img, 0, count.min(img.width() / 40), "head", 3, 5, out)?;
                let front = crop(&img, 0, 0, 40, 60)?;
                save(out, "dir3_head.png", &front)?;
                save(out, "dir5_head.png", &flip(&front))?;
                let name = format!("{symbol_code}_back");
                let back = objects(&data["symbols"]).find(|s| {
                    strval(&s["className"]).is_some_and(|s| s.eq_ignore_ascii_case(&name))
                        && s.get("path").is_some()
                });
                let strip = if let Some(s) = back
                    && strval(&s["path"]).is_some_and(|p| has(&mut z, &p))
                {
                    Some(symbol_image(&mut z, s, false)?)
                } else {
                    None
                };
                if let Some(s) = &strip
                    && s.width() >= 80
                    && s.height() == 60
                {
                    small_motion(s, 0, count.min(s.width() / 40), "head", 7, 1, out)?
                }
                let back = if let Some(s) = strip
                    && s.width() >= 40
                    && s.height() == 60
                {
                    crop(&s, 0, 0, 40, 60)?
                } else {
                    RgbaImage::new(40, 60)
                };
                save(out, "dir7_head.png", &back)?;
                save(out, "dir1_head.png", &flip(&back))?;
                save(out, "head_back.png", &nearest(&back, 100, 150))?;
            }
        }
    }
    out.insert("preview_schema.txt".into(), b"3".to_vec());
    out.insert(
        "done.json".into(),
        serde_json::to_vec(&json!({"processor":"avalonia-skia-v3","code":code}))
            .map_err(io::Error::other)?,
    );
    Ok(())
}
pub fn extract_animation_frame(bytes: &[u8], part: &str) -> io::Result<RgbaImage> {
    let img = decode_image(bytes)?;
    if img.width() < 700 || img.height() < 450 {
        return Err(invalid("animation frame needs standard atlas"));
    }
    crop(&img, 600, if head_part(part) { 0 } else { 300 }, 100, 150)
}
pub fn process_loose_image(
    path: &Path,
    code: &str,
    part: &str,
    folder: &Path,
    use_mask: bool,
) -> io::Result<()> {
    let img = decode_image(&fs::read(path)?)?;
    let mut out = PreviewEntries::new();
    image_outputs(&img, part, use_mask, &mut out)?;
    let ext = path.extension().and_then(|s| s.to_str()).unwrap_or("");
    let name = if ext.is_empty() {
        "source".to_string()
    } else {
        format!("source.{ext}")
    };
    out.insert(name, fs::read(path)?);
    out.insert("preview_schema.txt".into(), b"2".to_vec());
    out.insert(
        "done.json".into(),
        serde_json::to_vec(
            &json!({"processor":"avalonia-skia-v1","code":code,"source":"player-image"}),
        )
        .map_err(io::Error::other)?,
    );
    fs::create_dir_all(folder)?;
    for (n, b) in out {
        fs::write(folder.join(n), b)?
    }
    Ok(())
}
pub fn process_official_zip_to_dir(
    path: &Path,
    code: &str,
    part: &str,
    folder: &Path,
    use_mask: bool,
    source_symbol: Option<&str>,
) -> io::Result<()> {
    fs::create_dir_all(folder)?;
    let mut out = PreviewEntries::new();
    let mut old = vec![];
    for e in fs::read_dir(folder)? {
        let e = e?;
        let p = e.path();
        if let Some(n) = p.file_name().and_then(|s| s.to_str())
            && (old_frame(n) || old_small(n))
            && p.is_file()
        {
            old.push(n.to_string());
            out.insert(n.to_string(), fs::read(&p)?);
        }
    }
    generate_packed_previews(
        File::open(path)?,
        code,
        part,
        use_mask,
        source_symbol,
        &mut out,
    )?;
    for n in old {
        if !out.contains_key(&n) {
            fs::remove_file(folder.join(&n))?
        }
    }
    for (n, b) in out {
        fs::write(folder.join(n), b)?
    }
    let destination = folder.join("asset.zip");
    if fs::canonicalize(path).ok() != fs::canonicalize(&destination).ok() {
        fs::copy(path, destination)?;
    }
    Ok(())
}
pub fn needs_animation_preview_repair(
    path: &Path,
    folder: &Path,
    code: &str,
    motion_name: Option<&str>,
) -> io::Result<bool> {
    if folder.join("player_override.flag").is_file() {
        return Ok(false);
    }
    let schema = folder.join("preview_schema.txt");
    if !schema.is_file() || !folder.join("catalog.png").is_file() {
        return Ok(true);
    }
    if fs::read_to_string(schema)?.trim() == "3" {
        return Ok(false);
    }
    if code.to_ascii_lowercase().contains("_cset")
        && motion_name.is_some_and(|s| !s.trim().is_empty())
    {
        return Ok(true);
    }
    let mut z = archive(File::open(path)?)?;
    if z.by_name("data.json")
        .map_or(true, |e| e.size() > 4 * 1024 * 1024)
    {
        return Ok(false);
    }
    let d = read_json(&mut z, "data.json")?;
    let name = format!("{code}_Animate");
    Ok(objects(&d["symbols"]).any(|s| {
        strval(&s["className"]).is_some_and(|s| s.eq_ignore_ascii_case(&name))
            && s.get("path").is_some()
    }))
}

/// Studio editor animation source (not the bounded catalog-preview generator).
/// The full raw strip preserves the original 700x840 sequence and separately
/// encoded alpha. Missing/unknown variants are errors, never single-frame imports.
pub fn studio_animation_strip<R: Read + Seek>(
    reader: R,
    code: &str,
) -> io::Result<Option<RgbaImage>> {
    let mut z = archive(reader)?;
    let data = read_json(&mut z, "data.json")?;
    if !data["symbols"].is_array() {
        return Err(invalid("data.json missing symbols"));
    }
    let wanted = format!("{code}_Animate").to_ascii_lowercase();
    let mut found_variant = false;
    let mut exact = None;
    for symbol in objects(&data["symbols"]) {
        let Some(name) = strval(&symbol["className"]) else {
            continue;
        };
        let name = name.to_ascii_lowercase();
        if name.starts_with(&wanted) {
            found_variant = true;
            if name == wanted && exact.is_none() {
                exact = Some(symbol);
            }
        }
    }
    let Some(symbol) = exact else {
        return if found_variant {
            Err(invalid("unknown animation symbol"))
        } else {
            Ok(None)
        };
    };
    let mut strip = symbol_image(&mut z, symbol, false)?;
    if let Some(path) = nonblank(&symbol["alpha"]) {
        let alpha = decode_image(&entry(&mut z, &path)?.ok_or_else(|| missing(&path))?)?;
        if strip.dimensions() != alpha.dimensions() {
            return Err(invalid("animation alpha dimensions mismatch"));
        }
        apply_alpha(&mut strip, &alpha);
    }
    let (w, h) = strip.dimensions();
    let cell_width = match h {
        150 => 100,
        840 => 700,
        _ => return Err(invalid("unsupported animation strip height")),
    };
    let count = w.div_ceil(cell_width);
    if w > 8192
        || h > 8192
        || u64::from(w) * u64::from(h) > 16_000_000
        || !(1..=256).contains(&count)
        || (cell_width == 700 && !w.is_multiple_of(cell_width))
        || count * cell_width - w > 10
    {
        return Err(invalid("unsupported animation strip dimensions"));
    }
    Ok(Some(strip))
}
