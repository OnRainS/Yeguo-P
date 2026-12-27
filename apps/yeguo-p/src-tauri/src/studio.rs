use super::*;
use crate::dto::{DecodedAseFrameDto, DecodedAseLayerDto};
use flate2::read::ZlibDecoder;
use std::io::Read;

fn find_libresprite(ctx: &Context) -> Option<PathBuf> {
    let candidates = [
        ctx.paths.app.join("LibreSprite").join("LibreSprite.exe"),
        ctx.paths
            .app
            .join("Components")
            .join("LibreSprite")
            .join("LibreSprite.exe"),
        ctx.paths.source.join("LibreSprite").join("LibreSprite.exe"),
    ];
    candidates.into_iter().find(|p| p.is_file())
}

pub(super) fn launch_external_editor(ctx: &Context, target: &Path) -> Result<String, String> {
    let Some(exe) = find_libresprite(ctx) else {
        open_folder(target)?;
        return Ok("未检测到内置 LibreSprite.exe，已为你打开工程目录".to_owned());
    };
    let mut cmd = Command::new(&exe);
    for (k, v) in ctx.child_environment() {
        cmd.env(k, v);
    }
    if target.is_file() {
        cmd.arg(target);
    }
    cmd.spawn()
        .map_err(|e| format!("启动 LibreSprite 失败：{e}"))?;
    Ok("已独立窗口启动 LibreSprite".to_owned())
}

fn find_template_dir(ctx: &Context) -> Option<PathBuf> {
    let candidates = [
        ctx.paths.source.join("PicaTemplate"),
        ctx.paths.app.join("PicaTemplate"),
        ctx.paths.root.join("PicaTemplate"),
    ];
    candidates.into_iter().find(|p| p.is_dir())
}

fn load_actor_references(ctx: &Context) -> Option<yeguo_hair_rig_adapter::actor::ActorReferences> {
    let asset_root = [
        ctx.paths.source.join("Assets"),
        ctx.paths.app.join("Assets"),
        ctx.paths.root.join("Assets"),
    ]
    .into_iter()
    .find(|p| p.join("ActorBase").join("actor.png").is_file())?;

    let atlas_bytes = fs::read(asset_root.join("ActorBase").join("actor.png")).ok()?;
    let atlas = yeguo_raster::decode_image(&atlas_bytes).ok()?;
    let mut neutral = HashMap::new();
    for dir in [3, 7] {
        for part in ["leg", "body", "head", "arm"] {
            let p = asset_root
                .join("ActorDirections")
                .join(format!("dir{dir}_{part}.png"));
            let bytes = fs::read(p).ok()?;
            let img = yeguo_raster::decode_image(&bytes).ok()?;
            neutral.insert((dir, part.to_owned()), img);
        }
    }
    yeguo_hair_rig_adapter::actor::ActorReferences::new(atlas, neutral).ok()
}

fn part_cn_label(part: &str) -> &'static str {
    match part {
        "cset" => "套装",
        "hair" => "发型",
        "clot" => "上衣",
        "pant" => "下装",
        "coat" => "外套",
        "hats" => "帽子",
        "bear" => "饰品",
        "glas" => "眼镜",
        "mask" => "面具",
        "wing" => "翅膀",
        _ => "模板",
    }
}

pub(super) fn scan_official_templates(ctx: &Context) -> Vec<OfficialTemplateDto> {
    let Some(dir) = find_template_dir(ctx) else {
        return Vec::new();
    };
    let Ok(entries) = fs::read_dir(&dir) else {
        return Vec::new();
    };
    let mut list = Vec::new();
    for entry in entries.flatten() {
        let p = entry.path();
        if !p.is_file() || !p.extension().is_some_and(|e| e.eq_ignore_ascii_case("ase")) {
            continue;
        }
        let filename = entry.file_name().to_string_lossy().into_owned();
        let lower = filename.to_ascii_lowercase();
        let parts: Vec<&str> = lower.trim_end_matches(".ase").split('_').collect();
        let (part, sex) = if parts.len() >= 3 && parts[0] == "yeguo" {
            let s = match parts[2] {
                "m" => 1,
                "f" => 2,
                _ => 0,
            };
            (parts[1].to_owned(), s)
        } else {
            ("cset".to_owned(), 2)
        };
        let sex_cn = match sex {
            1 => "男模",
            2 => "女模",
            _ => "通用",
        };
        let label = format!("{} · {}", part_cn_label(&part), sex_cn);
        list.push(OfficialTemplateDto {
            filename,
            part,
            sex,
            label,
        });
    }
    list.sort_by(|a, b| a.part.cmp(&b.part).then(a.sex.cmp(&b.sex)));
    list
}

fn u16_le(b: &[u8], i: usize) -> Option<u16> {
    Some(u16::from_le_bytes(b.get(i..i + 2)?.try_into().ok()?))
}

fn i16_le(b: &[u8], i: usize) -> Option<i16> {
    Some(i16::from_le_bytes(b.get(i..i + 2)?.try_into().ok()?))
}

fn u32_le(b: &[u8], i: usize) -> Option<u32> {
    Some(u32::from_le_bytes(b.get(i..i + 4)?.try_into().ok()?))
}

fn decode_ase_all_frames(
    name: &str,
    part: &str,
    bytes: &[u8],
) -> Result<DecodedAseTemplateDto, String> {
    if bytes.len() < 128 || u16_le(bytes, 4) != Some(0xA5E0) {
        return Err("无效的 ASE 模板文件".to_owned());
    }
    let frame_count = u16_le(bytes, 6).ok_or("无效帧数")?.max(1) as usize;
    let width = u16_le(bytes, 8).ok_or("无效宽度")? as u32;
    let height = u16_le(bytes, 10).ok_or("无效高度")? as u32;
    let depth = u16_le(bytes, 12).ok_or("无效色深")?;
    let default_duration = u16_le(bytes, 18).unwrap_or(150).max(20) as u32;
    let transparent_idx = bytes[28];

    let mut palette: Vec<[u8; 4]> = vec![[0, 0, 0, 255]; 256];
    let mut layer_meta: Vec<(String, bool)> = Vec::new();
    let mut frame_durations: Vec<u32> = Vec::with_capacity(frame_count);
    let mut frame_cels: Vec<HashMap<usize, Vec<u8>>> = Vec::with_capacity(frame_count);

    let mut pos = 128usize;
    for f_idx in 0..frame_count {
        if pos + 16 > bytes.len() {
            break;
        }
        let frame_size = u32_le(bytes, pos).ok_or("缺少帧头")? as usize;
        if frame_size < 16
            || pos + frame_size > bytes.len()
            || u16_le(bytes, pos + 4) != Some(0xF1FA)
        {
            break;
        }
        let dur = u16_le(bytes, pos + 8).unwrap_or(0) as u32;
        frame_durations.push(if dur > 0 { dur } else { default_duration });
        let mut cels: HashMap<usize, Vec<u8>> = HashMap::new();

        let mut at = pos + 16;
        let end = pos + frame_size;
        while at + 6 <= end {
            let chunk_size = u32_le(bytes, at).ok_or("chunk size")? as usize;
            let chunk_kind = u16_le(bytes, at + 4).ok_or("chunk kind")?;
            if chunk_size < 6 || at + chunk_size > end {
                break;
            }
            let body = &bytes[at + 6..at + chunk_size];
            match chunk_kind {
                0x2019 => {
                    if body.len() >= 20 {
                        let first = u32_le(body, 4).unwrap_or(0) as usize;
                        let last = u32_le(body, 8).unwrap_or(0) as usize;
                        let mut p = 20usize;
                        for entry in palette.iter_mut().take(last.min(255) + 1).skip(first) {
                            if p + 6 > body.len() {
                                break;
                            }
                            let flags = u16_le(body, p).unwrap_or(0);
                            *entry = [body[p + 2], body[p + 3], body[p + 4], body[p + 5]];
                            p += 6;
                            if flags & 1 != 0 && p + 2 <= body.len() {
                                let slen = u16_le(body, p).unwrap_or(0) as usize;
                                p = p.saturating_add(2 + slen);
                            }
                        }
                    }
                }
                0x2004 => {
                    if f_idx == 0 && body.len() >= 18 {
                        let flags = u16_le(body, 0).unwrap_or(1);
                        let visible = (flags & 1) != 0;
                        let nlen = u16_le(body, 16).unwrap_or(0) as usize;
                        let lname = body
                            .get(18..18 + nlen)
                            .map(|s| String::from_utf8_lossy(s).into_owned())
                            .unwrap_or_else(|| format!("图层 {}", layer_meta.len() + 1));
                        layer_meta.push((lname, visible));
                    }
                }
                0x2005 if body.len() >= 16 => {
                    let layer_index = u16_le(body, 0).unwrap_or(0) as usize;
                    let x_pos = i16_le(body, 2).unwrap_or(0) as i32;
                    let y_pos = i16_le(body, 4).unwrap_or(0) as i32;
                    let cel_type = u16_le(body, 7).unwrap_or(0);
                    if cel_type == 1 && body.len() >= 18 {
                        // Linked cel referencing an earlier frame
                        let linked_frame = u16_le(body, 16).unwrap_or(0) as usize;
                        if let Some(prev) = frame_cels
                            .get(linked_frame)
                            .and_then(|m| m.get(&layer_index))
                        {
                            cels.insert(layer_index, prev.clone());
                        }
                    } else if (cel_type == 0 || cel_type == 2) && body.len() >= 20 {
                        let cw = u16_le(body, 16).unwrap_or(0) as i32;
                        let ch = u16_le(body, 18).unwrap_or(0) as i32;
                        let raw = if cel_type == 2 {
                            let mut dec = ZlibDecoder::new(&body[20..]);
                            let mut out = Vec::new();
                            dec.read_to_end(&mut out).ok();
                            out
                        } else {
                            body[20..].to_vec()
                        };
                        let bpp = (depth / 8).max(1) as usize;
                        let mut buf = vec![0u8; (width * height * 4) as usize];
                        for cy in 0..ch {
                            let dy = y_pos + cy;
                            if dy < 0 || dy >= height as i32 {
                                continue;
                            }
                            for cx in 0..cw {
                                let dx = x_pos + cx;
                                if dx < 0 || dx >= width as i32 {
                                    continue;
                                }
                                let sidx = ((cy * cw + cx) as usize) * bpp;
                                if sidx + bpp > raw.len() {
                                    continue;
                                }
                                let rgba = match depth {
                                    32 => [raw[sidx], raw[sidx + 1], raw[sidx + 2], raw[sidx + 3]],
                                    16 => [raw[sidx], raw[sidx], raw[sidx], raw[sidx + 1]],
                                    8 => {
                                        let pi = raw[sidx];
                                        if pi == transparent_idx {
                                            [0, 0, 0, 0]
                                        } else {
                                            palette[pi as usize]
                                        }
                                    }
                                    _ => [0, 0, 0, 0],
                                };
                                let didx = ((dy as u32 * width + dx as u32) as usize) * 4;
                                buf[didx..didx + 4].copy_from_slice(&rgba);
                            }
                        }
                        cels.insert(layer_index, buf);
                    }
                }
                _ => {}
            }
            at += chunk_size;
        }
        frame_cels.push(cels);
        pos += frame_size;
    }

    let empty_buf = vec![0u8; (width * height * 4) as usize];
    let mut frames = Vec::with_capacity(frame_cels.len());
    for (f_idx, cels) in frame_cels.into_iter().enumerate() {
        let mut layers: Vec<DecodedAseLayerDto> = layer_meta
            .iter()
            .enumerate()
            .map(|(l_idx, (lname, visible))| DecodedAseLayerDto {
                name: lname.clone(),
                visible: *visible,
                rgba: cels
                    .get(&l_idx)
                    .cloned()
                    .unwrap_or_else(|| empty_buf.clone()),
            })
            .collect();
        layers.reverse();
        frames.push(DecodedAseFrameDto {
            duration_ms: *frame_durations.get(f_idx).unwrap_or(&default_duration),
            layers,
        });
    }

    Ok(DecodedAseTemplateDto {
        name: name.to_owned(),
        part: part.to_owned(),
        width,
        height,
        frames,
    })
}

fn static_essential_layers(part: &str) -> Option<&'static [&'static str]> {
    match part {
        "hair" => Some(&[
            "绘制_大人物_前发",
            "绘制_大人物_后发",
            "绘制_小人正面_发型",
            "绘制_小人背面_发型",
        ]),
        "wing" => Some(&[
            "绘制_大人物_翅膀前景",
            "绘制_大人物_翅膀背景",
            "绘制_小人正面_翅膀",
            "绘制_小人背面_翅膀",
        ]),
        "clot" => Some(&["绘制_大人物_上衣", "绘制_小人正面_上衣", "绘制_小人背面_上衣"]),
        "coat" => Some(&["绘制_大人物_外套", "绘制_小人正面_外套", "绘制_小人背面_外套"]),
        "cset" => Some(&["绘制_大人物_套装", "绘制_小人正面_套装", "绘制_小人背面_套装"]),
        "pant" => Some(&["绘制_大人物_裤装", "绘制_小人正面_裤装", "绘制_小人背面_裤装"]),
        _ => None,
    }
}

fn is_background_draw_layer(name: &str) -> bool {
    matches!(name, "绘制_大人物_后发" | "绘制_大人物_翅膀背景")
}

fn alpha_over_rgba(dst: &mut [u8], src: &[u8]) {
    if dst.len() != src.len() {
        return;
    }
    for (d, s) in dst
        .as_chunks_mut::<4>()
        .0
        .iter_mut()
        .zip(src.as_chunks::<4>().0.iter())
    {
        let sa = s[3] as u32;
        if sa == 0 {
            continue;
        }
        if sa == 255 || d[3] == 0 {
            d.copy_from_slice(s);
        } else {
            let da = d[3] as u32;
            let inv = 255 - sa;
            let oa = (sa + (da * inv + 127) / 255).max(1);
            for c in 0..3 {
                d[c] = ((s[c] as u32 * sa + d[c] as u32 * da * inv / 255) / oa) as u8;
            }
            d[3] = oa.min(255) as u8;
        }
    }
}

fn static_merge_target(name: &str) -> Option<&'static str> {
    match name {
        "绘制_小人正面_上衣_下摆" => Some("绘制_小人正面_上衣"),
        "绘制_小人背面_上衣_下摆" => Some("绘制_小人背面_上衣"),
        "绘制_小人正面_外套_下摆" => Some("绘制_小人正面_外套"),
        "绘制_小人背面_外套_下摆" => Some("绘制_小人背面_外套"),
        "绘制_小人正面_套装手臂" | "绘制_小人正面_套装腿部" => Some("绘制_小人正面_套装"),
        "绘制_小人背面_套装手臂" | "绘制_小人背面_套装腿部" => Some("绘制_小人背面_套装"),
        _ => None,
    }
}

fn simplify_to_static_template(mut decoded: DecodedAseTemplateDto) -> DecodedAseTemplateDto {
    let Some(first_frame) = decoded.frames.into_iter().next() else {
        return DecodedAseTemplateDto {
            frames: Vec::new(),
            ..decoded
        };
    };
    let len = (decoded.width as usize)
        .saturating_mul(decoded.height as usize)
        .saturating_mul(4);
    let mut ref_merged = vec![0u8; len];
    let mut has_ref = false;

    // Composite all 参考_* layers bottom-to-top into a single 参考_底模 layer
    for layer in first_frame.layers.iter().rev() {
        if !layer.name.starts_with("参考_") || layer.rgba.len() != len {
            continue;
        }
        has_ref = true;
        if !layer.visible {
            continue;
        }
        alpha_over_rgba(&mut ref_merged, &layer.rgba);
    }

    // Collect any extra split-part layers (e.g. 下摆 / 套装手臂 / 套装腿部) so imported garments keep all pixels
    let mut extra_overlays: HashMap<&'static str, Vec<u8>> = HashMap::new();
    for layer in first_frame.layers.iter().rev() {
        if let Some(target) = static_merge_target(&layer.name)
            && layer.visible
            && layer.rgba.len() == len
        {
            let buf = extra_overlays
                .entry(target)
                .or_insert_with(|| vec![0u8; len]);
            alpha_over_rgba(buf, &layer.rgba);
        }
    }

    let allowed = static_essential_layers(&decoded.part);
    let mut fg_layers: Vec<DecodedAseLayerDto> = Vec::new();
    let mut bg_layers: Vec<DecodedAseLayerDto> = Vec::new();

    for mut layer in first_frame.layers {
        if layer.name.starts_with("参考_") {
            continue;
        }
        if let Some(allow_list) = allowed
            && !allow_list.iter().any(|n| *n == layer.name)
        {
            continue;
        }
        if let Some(overlay) = extra_overlays.remove(layer.name.as_str()) {
            alpha_over_rgba(&mut layer.rgba, &overlay);
        }
        if is_background_draw_layer(&layer.name) {
            bg_layers.push(layer);
        } else {
            fg_layers.push(layer);
        }
    }

    let mut layers = Vec::with_capacity(fg_layers.len() + bg_layers.len() + usize::from(has_ref));
    layers.extend(fg_layers);
    if has_ref {
        layers.push(DecodedAseLayerDto {
            name: "参考_底模".to_owned(),
            visible: true,
            rgba: ref_merged,
        });
    }
    layers.extend(bg_layers);

    decoded.frames = vec![DecodedAseFrameDto {
        duration_ms: first_frame.duration_ms,
        layers,
    }];
    decoded
}

pub(super) fn load_official_template_file(
    ctx: &Context,
    filename: &str,
) -> Result<DecodedAseTemplateDto, String> {
    load_official_template_file_with_mode(ctx, filename, None)
}

pub(super) fn load_official_template_file_with_mode(
    ctx: &Context,
    filename: &str,
    mode: Option<&str>,
) -> Result<DecodedAseTemplateDto, String> {
    if filename.contains(['/', '\\', ':']) || filename.contains("..") {
        return Err("非法的模板文件名".to_owned());
    }
    let dir = find_template_dir(ctx).ok_or_else(|| "未找到 PicaTemplate 模板目录".to_owned())?;
    let path = dir.join(filename);
    let bytes = fs::read(&path).map_err(|e| format!("读取模板失败：{e}"))?;
    let lower = filename.to_ascii_lowercase();
    let stem = filename.trim_end_matches(".ase");
    let parts: Vec<&str> = lower.trim_end_matches(".ase").split('_').collect();
    let part = if parts.len() >= 2 && parts[0] == "yeguo" {
        parts[1]
    } else {
        "cset"
    };

    if mode == Some("animated") && matches!(part, "clot" | "coat" | "cset" | "pant") {
        let meta_path = dir.join(format!("{stem}.yeguo.json"));
        if let Ok(meta_str) = fs::read_to_string(&meta_path)
            && let Ok(meta_val) = serde_json::from_str::<serde_json::Value>(&meta_str)
        {
            let blank_atlas = vec![0u8; 700 * 840 * 4];
            let mut doc = yeguo_studio_format::template::ImportedTemplate {
                ase: bytes.clone(),
                manifest: meta_val,
            };
            if let Ok(with_poses) = yeguo_studio_format::pose::append_poses(
                yeguo_studio_format::template::ImportedTemplate {
                    ase: doc.ase.clone(),
                    manifest: doc.manifest.clone(),
                },
                &blank_atlas,
            ) {
                doc = with_poses;
            }
            if let Some(actor_refs) = load_actor_references(ctx)
                && let Ok(refreshed) = yeguo_hair_rig_workflow::refresh(
                    yeguo_studio_format::template::ImportedTemplate {
                        ase: doc.ase.clone(),
                        manifest: doc.manifest.clone(),
                    },
                    &actor_refs,
                )
            {
                doc = refreshed;
            }
            if let Ok(shared) = yeguo_studio_format::pose::share_portrait_cels(
                yeguo_studio_format::template::ImportedTemplate {
                    ase: doc.ase.clone(),
                    manifest: doc.manifest.clone(),
                },
            ) {
                doc = shared;
            }
            if let Ok(decoded) = decode_ase_all_frames(stem, part, &doc.ase) {
                return Ok(decoded);
            }
        }
    }

    let decoded = decode_ase_all_frames(stem, part, &bytes)?;
    if mode == Some("static") {
        Ok(simplify_to_static_template(decoded))
    } else {
        Ok(decoded)
    }
}

fn composite_decoded_frame0(
    decoded: &DecodedAseTemplateDto,
) -> Result<yeguo_raster::RgbaImage, String> {
    let w = decoded.width.max(1);
    let h = decoded.height.max(1);
    let mut out = vec![0u8; (w * h * 4) as usize];
    if let Some(frame) = decoded.frames.first() {
        for layer in frame.layers.iter().rev() {
            if !layer.visible || layer.rgba.len() != out.len() {
                continue;
            }
            for (dst, src) in out
                .as_chunks_mut::<4>()
                .0
                .iter_mut()
                .zip(layer.rgba.as_chunks::<4>().0.iter())
            {
                let sa = src[3] as u32;
                if sa == 0 {
                    continue;
                }
                if sa == 255 || dst[3] == 0 {
                    dst.copy_from_slice(src);
                } else {
                    let da = dst[3] as u32;
                    let inv = 255 - sa;
                    let oa = (sa + (da * inv + 127) / 255).max(1);
                    for c in 0..3 {
                        dst[c] = ((src[c] as u32 * sa + dst[c] as u32 * da * inv / 255) / oa) as u8;
                    }
                    dst[3] = oa.min(255) as u8;
                }
            }
        }
    }
    let img =
        yeguo_raster::RgbaImage::from_raw(w, h, out).ok_or_else(|| "无法合成预览图".to_owned())?;
    let (mut l, mut t, mut r, mut b) = (w, h, 0u32, 0u32);
    for (x, y, p) in img.enumerate_pixels() {
        if p[3] > 0 {
            l = l.min(x);
            t = t.min(y);
            r = r.max(x + 1);
            b = b.max(y + 1);
        }
    }
    if r > l && b > t {
        let pad = 2u32;
        let cl = l.saturating_sub(pad);
        let ct = t.saturating_sub(pad);
        let cr = (r + pad).min(w);
        let cb = (b + pad).min(h);
        Ok(yeguo_raster::RgbaImage::from_fn(
            cr - cl,
            cb - ct,
            |x, y| *img.get_pixel(cl + x, ct + y),
        ))
    } else {
        Ok(img)
    }
}

pub(super) fn render_decoded_template_png(
    decoded: &DecodedAseTemplateDto,
) -> Result<Vec<u8>, String> {
    let img = composite_decoded_frame0(decoded)?;
    yeguo_raster::encode_png(&img).map_err(|e| e.to_string())
}

fn find_newest_file_with_ext(dir: &Path, ext: &str) -> Option<PathBuf> {
    let entries = fs::read_dir(dir).ok()?;
    let mut best: Option<(SystemTime, PathBuf)> = None;
    for entry in entries.flatten() {
        let p = entry.path();
        if p.is_file() && p.extension().is_some_and(|e| e.eq_ignore_ascii_case(ext)) {
            let mtime = entry
                .metadata()
                .ok()
                .and_then(|m| m.modified().ok())
                .unwrap_or(UNIX_EPOCH);
            if best.as_ref().is_none_or(|(t, _)| mtime > *t) {
                best = Some((mtime, p));
            }
        }
    }
    best.map(|(_, p)| p)
}

pub(super) fn render_studio_project_preview(dir: &Path) -> Result<Vec<u8>, String> {
    if !dir.is_dir() {
        return Err("工程目录不存在".to_owned());
    }
    if let Some(png_path) = find_newest_file_with_ext(dir, "png") {
        let raw = fs::read(&png_path).map_err(|e| e.to_string())?;
        return Ok(raw);
    }
    if let Some(ase_path) = find_newest_file_with_ext(dir, "ase") {
        let bytes = fs::read(&ase_path).map_err(|e| e.to_string())?;
        let decoded = decode_ase_all_frames("preview", "cset", &bytes)?;
        return render_decoded_template_png(&decoded);
    }
    Err("工程暂无预览图".to_owned())
}

pub(super) fn load_studio_project_doc(
    ctx: &Context,
    project_dir: &str,
) -> Result<DecodedAseTemplateDto, String> {
    let dir = PathBuf::from(project_dir);
    if !dir.is_dir() {
        return Err("工程目录不存在".to_owned());
    }
    let meta = fs::read_to_string(dir.join("project.json"))
        .ok()
        .and_then(|s| serde_json::from_str::<serde_json::Value>(&s).ok());
    let name = meta
        .as_ref()
        .and_then(|v| v["name"].as_str())
        .map(str::to_owned)
        .unwrap_or_else(|| {
            dir.file_name()
                .map(|n| n.to_string_lossy().into_owned())
                .unwrap_or_else(|| "未命名工程".to_owned())
        });
    let part = meta
        .as_ref()
        .and_then(|v| v["part"].as_str())
        .unwrap_or("cset")
        .to_owned();
    let sex = meta.as_ref().and_then(|v| v["sex"].as_i64()).unwrap_or(2) as i32;

    if let Some(ase_path) = find_newest_file_with_ext(&dir, "ase") {
        let bytes = fs::read(&ase_path).map_err(|e| format!("读取工程失败：{e}"))?;
        return decode_ase_all_frames(&name, &part, &bytes);
    }
    if let Some(png_path) = find_newest_file_with_ext(&dir, "png") {
        let bytes = fs::read(&png_path).map_err(|e| format!("读取工程图片失败：{e}"))?;
        let img = yeguo_raster::decode_image(&bytes).map_err(|e| format!("解码图片失败：{e}"))?;
        let (w, h) = img.dimensions();
        return Ok(DecodedAseTemplateDto {
            name: name.clone(),
            part,
            width: w,
            height: h,
            frames: vec![DecodedAseFrameDto {
                duration_ms: 150,
                layers: vec![DecodedAseLayerDto {
                    name,
                    visible: true,
                    rgba: img.into_raw(),
                }],
            }],
        });
    }
    // Fall back to matching official template for this project's part & sex
    let sex_tag = if sex == 1 { "m" } else { "f" };
    let tpl_file = format!("yeguo_{part}_{sex_tag}_compact.ase");
    if let Ok(mut decoded) = load_official_template_file(ctx, &tpl_file) {
        decoded.name = name;
        return Ok(decoded);
    }
    Ok(DecodedAseTemplateDto {
        name,
        part,
        width: 64,
        height: 64,
        frames: vec![DecodedAseFrameDto {
            duration_ms: 150,
            layers: vec![DecodedAseLayerDto {
                name: "图层 1".to_owned(),
                visible: true,
                rgba: vec![0u8; 64 * 64 * 4],
            }],
        }],
    })
}

pub(super) fn import_garment_for_studio(
    app: &PApp<Ready, HostText>,
    garment_id: i32,
    mode: Option<&str>,
) -> Result<DecodedAseTemplateDto, String> {
    use base64::{Engine as _, engine::general_purpose::STANDARD};
    use yeguo_studio_asset_prep::{AnimationSource, animation::LocalAnimation};
    use yeguo_studio_format::{pose, template};

    let static_only = mode == Some("static");
    let g = app
        .catalog()
        .iter()
        .find(|x| x.id == garment_id)
        .ok_or_else(|| "未找到该服装".to_owned())?;
    let ctx = app.context();
    let sex_tag = if g.sex == 1 { "m" } else { "f" };
    let tpl_stem = format!("yeguo_{}_{}_compact", g.part, sex_tag);
    let tpl_dir = find_template_dir(ctx);

    let code = yeguo_diy_core::runtime_code(g.sex, &g.part, g.serial);
    let store = yeguo_resource_pack::PackStore::new(&ctx.paths.root, ctx.paths.temp());

    // Materialize the real garment source file (asset.zip -> source.png -> 00.png)
    let work_dir = ctx
        .paths
        .temp()
        .join(format!("studio_import_{}_{}", g.id, now_dotnet_ticks()));
    let _ = fs::create_dir_all(&work_dir);

    let mut source_file: Option<(PathBuf, &'static str)> = None;
    for fname in ["asset.zip", "source.png", "00.png"] {
        let loose = ctx.paths.costume_cache().join(&code).join(fname);
        if loose.is_file() {
            source_file = Some((loose, fname));
            break;
        }
        let uri = yeguo_resource_pack::address::costume_uri(&code, fname);
        if let Ok(Some(bytes)) = store.read_asset(&uri) {
            let dest = work_dir.join(fname);
            if fs::write(&dest, &bytes).is_ok() {
                source_file = Some((dest, fname));
                break;
            }
        }
    }

    let built_doc = (|| -> Result<Option<template::ImportedTemplate>, String> {
        let Some((src_path, fname)) = source_file else {
            return Ok(None);
        };
        let primary_png = work_dir.join("primary.png");
        if fname.ends_with(".zip") {
            yeguo_h5_package::extract_primary_png(&src_path, &primary_png)
                .map_err(|e| format!("解压 H5 素材包失败：{e}"))?;
        } else {
            fs::copy(&src_path, &primary_png).map_err(|e| e.to_string())?;
        }

        // 1) Try full animated garment import (skipped in static mode so only frame 0 is imported)
        let mut doc = if static_only {
            None
        } else {
            let tpl_root = tpl_dir
                .as_deref()
                .and_then(Path::parent)
                .unwrap_or(&ctx.paths.source);
            let mut anim = LocalAnimation {
                roots: vec![
                    ctx.paths.root.clone(),
                    ctx.paths.source.clone(),
                    ctx.paths.app.clone(),
                ],
                app: tpl_root,
                source_root: tpl_root,
            };
            anim.try_create(&src_path, &primary_png, Some(&code), &g.part, g.sex)
                .unwrap_or_default()
        };

        // 2) Static 700x840 atlas -> split into exact official template regions & layers
        if doc.is_none()
            && let Some(dir) = &tpl_dir
        {
            let ase_path = dir.join(format!("{tpl_stem}.ase"));
            let meta_path = dir.join(format!("{tpl_stem}.yeguo.json"));
            if let (Ok(ase_bytes), Ok(meta_str), Ok(png_bytes)) = (
                fs::read(&ase_path),
                fs::read_to_string(&meta_path),
                fs::read(&primary_png),
            ) && let (Ok(meta_val), Ok(img)) = (
                serde_json::from_str::<serde_json::Value>(&meta_str),
                yeguo_raster::decode_image(&png_bytes),
            ) && let Ok(imported) = template::import_template(
                &ase_bytes,
                meta_val,
                &g.part,
                img.width() as usize,
                img.height() as usize,
                img.as_raw(),
                &png_bytes,
            ) {
                doc = Some(imported);
            }
        }

        // 3) In animated mode, append pose frames (for clot/coat/cset/pant), refresh animated actor base references, and share portrait cels
        if let Some(mut d) = doc {
            if !static_only {
                let part_str = d.manifest["part"].as_str().unwrap_or("");
                if matches!(part_str, "clot" | "coat" | "cset" | "pant")
                    && d.manifest["poseFrames"].is_null()
                    && let Some(b64) = d.manifest["baseAtlasPng"].as_str()
                    && let Ok(atlas_png) = STANDARD.decode(b64)
                    && let Ok(atlas_img) = yeguo_raster::decode_image(&atlas_png)
                {
                    let copy = template::ImportedTemplate {
                        ase: d.ase.clone(),
                        manifest: d.manifest.clone(),
                    };
                    if let Ok(with_poses) = pose::append_poses(copy, atlas_img.as_raw()) {
                        d = with_poses;
                    }
                }
                if d.manifest["poseFrames"]
                    .as_array()
                    .is_some_and(|v| !v.is_empty())
                    && d.manifest["actorPoseReferenceVersion"].as_i64() != Some(1)
                    && let Some(actor_refs) = load_actor_references(ctx)
                {
                    let copy = template::ImportedTemplate {
                        ase: d.ase.clone(),
                        manifest: d.manifest.clone(),
                    };
                    if let Ok(refreshed) = yeguo_hair_rig_workflow::refresh(copy, &actor_refs) {
                        d = refreshed;
                    }
                }
                let copy = template::ImportedTemplate {
                    ase: d.ase.clone(),
                    manifest: d.manifest.clone(),
                };
                if let Ok(shared) = pose::share_portrait_cels(copy) {
                    d = shared;
                }
            }
            return Ok(Some(d));
        }

        Ok(None)
    })();

    let _ = fs::remove_dir_all(&work_dir);

    if let Ok(Some(doc)) = built_doc {
        let decoded = decode_ase_all_frames(&g.name, &g.part, &doc.ase)?;
        return Ok(if static_only {
            simplify_to_static_template(decoded)
        } else {
            decoded
        });
    }

    // Fallback: load official template (if present) or thumbnail
    if let Some(dir) = &tpl_dir {
        let ase_path = dir.join(format!("{tpl_stem}.ase"));
        if let Ok(ase_bytes) = fs::read(&ase_path) {
            return decode_ase_all_frames(&g.name, &g.part, &ase_bytes);
        }
    }

    let thumb = app
        .catalog_thumbnail(g.id, 128, 128)
        .map_err(|e| e.to_string())?;
    Ok(DecodedAseTemplateDto {
        name: g.name.clone(),
        part: g.part.clone(),
        width: thumb.width(),
        height: thumb.height(),
        frames: vec![DecodedAseFrameDto {
            duration_ms: 150,
            layers: vec![DecodedAseLayerDto {
                name: format!("{}（{}）", g.name, part_cn_label(&g.part)),
                visible: true,
                rgba: thumb.into_raw(),
            }],
        }],
    })
}

fn composite_visible_layers_rgba(
    layers: &[(String, bool, yeguo_h5_package::RgbaImage)],
    w: u32,
    h: u32,
) -> yeguo_h5_package::RgbaImage {
    let mut out = yeguo_h5_package::RgbaImage::new(w, h);
    for (name, visible, img) in layers.iter().rev() {
        if !*visible || name.starts_with("参考") {
            continue;
        }
        let bw = w.min(img.width());
        let bh = h.min(img.height());
        for y in 0..bh {
            for x in 0..bw {
                let s = img.get_pixel(x, y).0;
                if s[3] == 0 {
                    continue;
                }
                let d = out.get_pixel_mut(x, y);
                if s[3] == 255 || d.0[3] == 0 {
                    d.0 = s;
                } else {
                    let a = f32::from(s[3]) / 255.0;
                    let da = f32::from(d.0[3]) / 255.0;
                    let oa = a + da * (1.0 - a);
                    if oa > 0.0 {
                        d.0[0] = ((f32::from(s[0]) * a + f32::from(d.0[0]) * da * (1.0 - a)) / oa)
                            .round() as u8;
                        d.0[1] = ((f32::from(s[1]) * a + f32::from(d.0[1]) * da * (1.0 - a)) / oa)
                            .round() as u8;
                        d.0[2] = ((f32::from(s[2]) * a + f32::from(d.0[2]) * da * (1.0 - a)) / oa)
                            .round() as u8;
                        d.0[3] = (oa * 255.0).round() as u8;
                    }
                }
            }
        }
    }
    out
}

fn find_template_manifest(
    ctx: &yeguo_app_bootstrap::Context,
    part: &str,
    sex: i32,
) -> Option<PathBuf> {
    let sex_code = if sex == 1 { "m" } else { "f" };
    let fname = format!("yeguo_{part}_{sex_code}_compact.yeguo.json");
    let candidates = [
        ctx.installation.join("PicaTemplate").join(&fname),
        ctx.paths.app.join("PicaTemplate").join(&fname),
        ctx.paths.source.join("PicaTemplate").join(&fname),
    ];
    candidates.into_iter().find(|p| p.is_file())
}

fn find_action_ref_root(ctx: &yeguo_app_bootstrap::Context) -> Option<PathBuf> {
    let candidates = [
        ctx.installation.join("Assets").join("ActionPoseReference"),
        ctx.paths.app.join("Assets").join("ActionPoseReference"),
        ctx.paths.source.join("Assets").join("ActionPoseReference"),
    ];
    candidates.into_iter().find(|p| p.is_dir())
}

#[allow(clippy::too_many_arguments)]
pub(super) fn publish_studio_garment_impl(
    app: &mut PApp<Ready, HostText>,
    webview_cache_dir: &Path,
    related_cache: &mut Option<Vec<RelatedOutfit>>,
    thumb_cache: &mut HashMap<(i32, u32, u32), Vec<u8>>,
    preview_cache: &mut HashMap<(u64, bool, i32), Vec<u8>>,
    set_cache: &mut HashMap<i32, Vec<u8>>,
    preview_revision: &mut u64,
    req: StudioPublishRequestDto,
) -> Result<StudioPublishResultDto, String> {
    use base64::Engine as _;
    let trimmed_name = req.name.trim();
    if trimmed_name.is_empty() {
        return Err("请输入服装名称".to_owned());
    }
    if req.width == 0 || req.height == 0 || req.layers.is_empty() {
        return Err("画布数据为空".to_owned());
    }

    let expected_len = (req.width as usize)
        .checked_mul(req.height as usize)
        .and_then(|v| v.checked_mul(4))
        .ok_or_else(|| "画布尺寸溢出".to_owned())?;

    let mut decoded_layers: Vec<(String, bool, yeguo_h5_package::RgbaImage)> =
        Vec::with_capacity(req.layers.len());
    for l in &req.layers {
        let raw = base64::engine::general_purpose::STANDARD
            .decode(&l.rgba_base64)
            .map_err(|e| format!("图层像素解码失败：{e}"))?;
        if raw.len() != expected_len {
            return Err(format!(
                "图层「{}」尺寸与画布 {}×{} 不一致",
                l.name, req.width, req.height
            ));
        }
        let img = yeguo_h5_package::RgbaImage::from_raw(req.width, req.height, raw)
            .ok_or_else(|| "构建图层图像失败".to_owned())?;
        decoded_layers.push((l.name.clone(), l.visible, img));
    }

    let ctx = app.context().clone();
    let action_ref_root = find_action_ref_root(&ctx);

    let mut atlas: yeguo_h5_package::RgbaImage = if matches!(req.width, 240 | 320)
        && req.height == 250
    {
        let manifest_path = find_template_manifest(&ctx, &req.part, req.sex)
            .ok_or_else(|| format!("未找到官方模板清单 yeguo_{}_compact.yeguo.json", req.part))?;
        let meta: serde_json::Value = serde_json::from_slice(
            &fs::read(&manifest_path).map_err(|e| format!("读取模板清单失败：{e}"))?,
        )
        .map_err(|e| format!("解析模板清单失败：{e}"))?;
        let plan = yeguo_pica_export_plan::plan(&meta, 0, false)
            .map_err(|e| format!("构建皮卡堂导出计划失败：{e:?}"))?;

        let mut matched_any = false;
        let mut snapshots: Vec<yeguo_h5_package::RgbaImage> = plan
            .layer_names
            .iter()
            .map(|target| {
                if let Some((_, vis, img)) = decoded_layers.iter().find(|(n, _, _)| n == target) {
                    matched_any = true;
                    if *vis {
                        img.clone()
                    } else {
                        yeguo_h5_package::RgbaImage::new(req.width, req.height)
                    }
                } else {
                    yeguo_h5_package::RgbaImage::new(req.width, req.height)
                }
            })
            .collect();

        if !matched_any && !snapshots.is_empty() {
            snapshots[0] = composite_visible_layers_rgba(&decoded_layers, req.width, req.height);
        }

        yeguo_pica_export_raster::render(
            &plan,
            &snapshots,
            |rel| {
                let candidates = [
                    ctx.installation.join(rel),
                    ctx.paths.app.join(rel),
                    ctx.paths.source.join(rel),
                ];
                let full = candidates
                    .into_iter()
                    .find(|p| p.is_file())
                    .or_else(|| action_ref_root.as_deref().map(|r| r.join(rel)))
                    .unwrap_or_else(|| ctx.installation.join(rel));
                let bytes = fs::read(&full)?;
                yeguo_h5_package::decode_image(&bytes)
            },
            |_img, _part| Ok(()),
        )
        .map_err(|e| format!("合成 700×840 游戏图集失败：{e}"))?
    } else if req.width == 700 && req.height == 840 {
        composite_visible_layers_rgba(&decoded_layers, 700, 840)
    } else {
        let comp = composite_visible_layers_rgba(&decoded_layers, req.width, req.height);
        let mut out = yeguo_h5_package::RgbaImage::new(700, 840);
        let ox = 600i32 + (100 - req.width as i32) / 2;
        let oy = 300i32 + (150 - req.height as i32) / 2;
        for y in 0..req.height {
            for x in 0..req.width {
                let p = *comp.get_pixel(x, y);
                if p.0[3] == 0 {
                    continue;
                }
                let dx = ox + x as i32;
                let dy = oy + y as i32;
                if (600..700).contains(&dx) && (300..450).contains(&dy) {
                    out.put_pixel(dx as u32, dy as u32, p);
                }
            }
        }
        for dy in 0..60u32 {
            for dx in 0..40u32 {
                let sx = (dx * req.width / 40).min(req.width - 1);
                let sy = (dy * req.height / 60).min(req.height - 1);
                let p = *comp.get_pixel(sx, sy);
                if p.0[3] > 0 {
                    out.put_pixel(dx, 300 + dy, p);
                }
            }
        }
        out
    };

    let mut generated_frames: u32 = 0;
    let mut action_pose_note: Option<String> = None;
    if req.generate_action_poses {
        if let Some(ref_root) = action_ref_root.as_deref() {
            let rig_path = ref_root.join("clothes-rig-v1.json");
            if !rig_path.is_file() {
                action_pose_note = Some("未找到动作骨骼配置 clothes-rig-v1.json".into());
            } else {
                match fs::read_to_string(&rig_path)
                    .map_err(|e| format!("读取动作骨骼配置失败：{e}"))
                    .and_then(|rig_text| {
                        yeguo_hair_rig_core::rig::read_rig(&rig_text)
                            .map_err(|e| format!("解析动作骨骼配置失败：{e:?}"))
                    }) {
                    Ok(rig) => match yeguo_hair_rig_adapter::generate_atlas(&atlas, &req.part, &rig)
                    {
                        Ok((rigged, count)) => {
                            atlas = rigged;
                            generated_frames = count;
                        }
                        Err(e) => {
                            let err_text = e.to_string();
                            let reason = if err_text.contains("UnsupportedPart") {
                                "自动动帧目前仅支持上衣(clot)和下装(pant)"
                            } else if err_text.contains("MissingPaint") {
                                if req.part == "clot" {
                                    "未生成动帧：上衣需同时绘制正/背面衣身与袖子区域"
                                } else {
                                    "未生成动帧：下装需同时绘制正/背面区域"
                                }
                            } else if err_text.contains("LongHem") {
                                "未生成动帧：长下摆上衣暂不适用自动袖子动帧"
                            } else {
                                "未生成动帧：图集不满足自动骨骼变形条件"
                            };
                            action_pose_note = Some(reason.into());
                        }
                    },
                    Err(msg) => action_pose_note = Some(msg),
                }
            }
        } else {
            action_pose_note = Some("未找到动作参考目录 ActionPoseReference".into());
        }
    }

    let png_bytes = yeguo_hair_rig_adapter::encode_skia_png(&atlas)
        .map_err(|e| format!("编码图集 PNG 失败：{e}"))?;

    let tmp_dir = ctx.layout.root.join("Temp");
    let _ = fs::create_dir_all(&tmp_dir);
    let tmp_png = tmp_dir.join(format!("studio_publish_{}.png", now_dotnet_ticks()));
    fs::write(&tmp_png, &png_bytes).map_err(|e| format!("写入临时图集失败：{e}"))?;

    let data_dir = ctx.paths.data();
    let costumes_dir = ctx.paths.costume_cache();
    let existing_diy_items = yeguo_diy_files::load(&data_dir).unwrap_or_default();
    let prior_matches: Vec<yeguo_diy_core::Garment> = existing_diy_items
        .iter()
        .filter(|x| x.name.trim() == trimmed_name && x.part == req.part && x.sex == req.sex)
        .cloned()
        .collect();

    let exports_dir = ctx.layout.root.join("Exports");
    let safe_name: String = trimmed_name
        .chars()
        .map(|c| {
            if matches!(c, '\\' | '/' | ':' | '*' | '?' | '"' | '<' | '>' | '|') {
                '_'
            } else {
                c
            }
        })
        .collect();
    let zip_path = exports_dir.join(format!("{safe_name}.zip"));
    let zip_exists = req.export_package && zip_path.exists();

    if !req.overwrite && (!prior_matches.is_empty() || zip_exists) {
        let _ = fs::remove_file(&tmp_png);
        let conflict_msg = match (!prior_matches.is_empty(), zip_exists) {
            (true, true) => {
                format!("已存在同名自制服装「{trimmed_name}」及导出部件包「{safe_name}.zip」，是否覆盖？")
            }
            (true, false) => format!("已存在同名自制服装「{trimmed_name}」，是否覆盖？"),
            (false, true) => format!("导出目录中已存在同名部件包「{safe_name}.zip」，是否覆盖？"),
            (false, false) => unreachable!(),
        };
        return Err(format!("CONFLICT::{conflict_msg}"));
    }

    let existing_diy_ids: std::collections::HashSet<i32> =
        existing_diy_items.iter().map(|x| x.id).collect();
    let official: Vec<yeguo_diy_core::CostumeKey> = app
        .catalog()
        .iter()
        .filter(|g| !existing_diy_ids.contains(&g.id))
        .map(|g| yeguo_diy_core::CostumeKey {
            id: g.id,
            part: g.part.clone(),
            sex: g.sex,
            serial: g.serial,
        })
        .collect();

    let import_res = yeguo_diy_h5_bridge::import_h5(yeguo_diy_files::import::Request {
        png: &tmp_png,
        name: trimmed_name,
        part: &req.part,
        sex: req.sex,
        data: &data_dir,
        costumes: &costumes_dir,
        official: &official,
        source_package: None,
        source_symbol: None,
        source_yg: None,
        render: None,
        auto_generated_action_poses: generated_frames > 0,
    });
    let _ = fs::remove_file(&tmp_png);
    let garment = import_res.map_err(|e| format!("导入 DIY 服装失败：{e}"))?;

    let overwritten = !prior_matches.is_empty();
    let mut was_wearing_replaced = false;
    if overwritten {
        let remove_ids: std::collections::HashSet<i32> = prior_matches
            .iter()
            .filter(|x| x.id != garment.id)
            .map(|x| x.id)
            .collect();
        if !remove_ids.is_empty() {
            if let Ok(mut items) = yeguo_diy_files::load(&data_dir) {
                items.retain(|x| !remove_ids.contains(&x.id));
                let _ = yeguo_diy_files::save(&data_dir, &items);
            }
            if let Some(slot_idx) = yeguo_diy_core::part_slot(&req.part) {
                let current_serial = app.current().slots.get(slot_idx).copied().unwrap_or(0);
                was_wearing_replaced = prior_matches.iter().any(|x| x.serial == current_serial);
            }
            for old in &prior_matches {
                if old.id == garment.id {
                    continue;
                }
                let old_code = yeguo_diy_core::runtime_code(old.sex, &old.part, old.serial);
                if let Ok(entries) = fs::read_dir(&costumes_dir) {
                    for entry in entries.flatten() {
                        let fname = entry.file_name();
                        let name = fname.to_string_lossy();
                        if name.starts_with(&old_code)
                            || (!old.yg_code.is_empty() && name.starts_with(&old.yg_code))
                        {
                            let _ = fs::remove_file(entry.path());
                            let _ = fs::remove_dir_all(entry.path());
                        }
                    }
                }
            }
        }
    }
    let _ = yeguo_diy_files::refresh(&data_dir, &costumes_dir);

    let mut package_path: Option<String> = None;
    if req.export_package {
        let _ = fs::create_dir_all(&exports_dir);
        let tmp_zip = exports_dir.join(format!("{safe_name}.{}.tmp.zip", now_dotnet_ticks()));
        let export_res = yeguo_diy_h5_bridge::export_bundle(
            std::slice::from_ref(&garment),
            &costumes_dir,
            &tmp_zip,
        );
        if let Err(e) = export_res {
            let _ = fs::remove_file(&tmp_zip);
            return Err(format!("导出游戏部件包失败：{e}"));
        }
        if zip_path.exists() {
            let _ = fs::remove_file(&zip_path);
        }
        if let Err(e) = fs::rename(&tmp_zip, &zip_path) {
            let _ = fs::remove_file(&tmp_zip);
            return Err(format!("覆盖导出部件包失败：{e}"));
        }
        package_path = Some(zip_path.display().to_string());
    }

    app.refresh(now_dotnet_ticks())
        .map_err(|e| format!("刷新图鉴目录失败：{e:?}"))?;
    *related_cache = None;
    thumb_cache.clear();
    preview_cache.clear();
    set_cache.clear();

    if req.wear_immediately || was_wearing_replaced {
        let _ = app.wear(garment.id);
    }
    *preview_revision += 1;

    Ok(StudioPublishResultDto {
        snapshot: make_snapshot(app, webview_cache_dir, *preview_revision),
        garment_id: garment.id,
        garment_name: garment.name,
        package_path,
        generated_frames,
        overwritten,
        action_pose_note,
    })
}
