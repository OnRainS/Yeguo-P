use crate::template::{
    Chunk, ImportError, ImportedTemplate, rgba_cel, u16_at, u16_push, u32_at, u32_push,
    write_chunks,
};
use flate2::read::ZlibDecoder;
use serde_json::{Value, json};
use std::{
    collections::{HashMap, HashSet},
    io::Read,
};
#[derive(Clone)]
struct Frame {
    chunks: Vec<Chunk>,
    duration: u16,
    original_range: Option<std::ops::Range<usize>>,
}
fn read_frames(ase: &[u8]) -> Result<Vec<Frame>, ImportError> {
    if ase.len() < 128 || u16_at(ase, 4) != Some(0xa5e0) {
        return Err(ImportError::InvalidTemplate);
    }
    let count = u16_at(ase, 6).ok_or(ImportError::InvalidTemplate)? as usize;
    let mut at = 128usize;
    let mut frames = vec![];
    for _ in 0..count {
        let start = at;
        let size = u32_at(ase, at).ok_or(ImportError::InvalidTemplate)? as usize;
        if size < 16 || size > ase.len() - at || u16_at(ase, at + 4) != Some(0xf1fa) {
            return Err(ImportError::InvalidTemplate);
        }
        let duration = u16_at(ase, at + 8).ok_or(ImportError::InvalidTemplate)?;
        let end = at + size;
        at += 16;
        let mut chunks = vec![];
        while at < end {
            let size = u32_at(ase, at).ok_or(ImportError::InvalidTemplate)? as usize;
            let kind = u16_at(ase, at + 4).ok_or(ImportError::InvalidTemplate)?;
            if size < 6 || size > end - at {
                return Err(ImportError::InvalidTemplate);
            }
            chunks.push(Chunk {
                kind,
                body: ase[at + 6..at + size].to_vec(),
            });
            at += size
        }
        frames.push(Frame {
            chunks,
            duration,
            original_range: Some(start..end),
        })
    }
    if at != ase.len() {
        return Err(ImportError::InvalidTemplate);
    }
    Ok(frames)
}
fn encode_frames(
    header: &[u8],
    frames: &[Frame],
    preserve_old_frames: bool,
) -> Result<Vec<u8>, ImportError> {
    let mut out = header
        .get(..128)
        .ok_or(ImportError::InvalidTemplate)?
        .to_vec();
    for (i, f) in frames.iter().enumerate() {
        if preserve_old_frames
            && i != 0
            && let Some(range) = &f.original_range
        {
            out.extend(
                header
                    .get(range.clone())
                    .ok_or(ImportError::InvalidTemplate)?,
            );
            continue;
        }
        let size = f
            .chunks
            .iter()
            .try_fold(16usize, |n, c| n.checked_add(c.body.len() + 6))
            .and_then(|n| u32::try_from(n).ok())
            .ok_or(ImportError::InvalidTemplate)?;
        let count = u16::try_from(f.chunks.len()).map_err(|_| ImportError::InvalidTemplate)?;
        u32_push(&mut out, size);
        u16_push(&mut out, 0xf1fa);
        u16_push(&mut out, count);
        u16_push(&mut out, f.duration);
        u16_push(&mut out, 0);
        u32_push(&mut out, u32::from(count));
        write_chunks(&mut out, &f.chunks)?
    }
    let len = u32::try_from(out.len()).map_err(|_| ImportError::InvalidTemplate)?;
    let count = u16::try_from(frames.len()).map_err(|_| ImportError::InvalidTemplate)?;
    out[..4].copy_from_slice(&len.to_le_bytes());
    out[6..8].copy_from_slice(&count.to_le_bytes());
    Ok(out)
}
fn layer_name(c: &Chunk) -> Result<String, ImportError> {
    let len = u16_at(&c.body, 16).ok_or(ImportError::InvalidTemplate)? as usize;
    Ok(String::from_utf8_lossy(
        c.body
            .get(18..18 + len)
            .ok_or(ImportError::InvalidTemplate)?,
    )
    .to_string())
}
fn layer_cel(c: &Chunk, i: u16) -> bool {
    c.kind == 0x2005 && u16_at(&c.body, 0) == Some(i)
}
fn inflate(c: &[u8]) -> Result<Vec<u8>, ImportError> {
    let n = usize::from(u16_at(c, 16).ok_or(ImportError::InvalidTemplate)?)
        * usize::from(u16_at(c, 18).ok_or(ImportError::InvalidTemplate)?);
    if n > 16_777_216 {
        return Err(ImportError::InvalidTemplate);
    }
    let mut out = vec![];
    ZlibDecoder::new(c.get(20..).ok_or(ImportError::InvalidTemplate)?)
        .take((n * 4 + 1) as u64)
        .read_to_end(&mut out)?;
    if out.len() != n * 4 {
        return Err(ImportError::InvalidTemplate);
    }
    Ok(out)
}
fn identical(first: &Chunk, other: &Chunk) -> Result<bool, ImportError> {
    let (a, b) = (&first.body, &other.body);
    if b.len() == 18 && u16_at(b, 7) == Some(1) {
        return Ok(u16_at(b, 16) == Some(0) && a.get(..7) == b.get(..7));
    }
    if a == b {
        return Ok(true);
    }
    if a.len() < 20
        || b.len() < 20
        || u16_at(a, 7) != Some(2)
        || u16_at(b, 7) != Some(2)
        || a[..9] != b[..9]
        || a[16..20] != b[16..20]
    {
        return Ok(false);
    }
    Ok(inflate(a)? == inflate(b)?)
}
pub fn share_portrait_cels(mut doc: ImportedTemplate) -> Result<ImportedTemplate, ImportError> {
    let m = &mut doc.manifest;
    if !m["sharedPortraitCelsVersion"].is_null() {
        return Ok(doc);
    }
    let Some(poses) = m["poseFrames"].as_array().filter(|p| !p.is_empty()) else {
        return Ok(doc);
    };
    let Some(original_count) = m["poseOriginalFrameCount"]
        .as_u64()
        .and_then(|n| usize::try_from(n).ok())
        .filter(|&n| n >= 1)
    else {
        return Ok(doc);
    };
    let mut frames = read_frames(&doc.ase)?;
    let count = frames.len();
    if original_count >= count {
        return Ok(doc);
    }
    let mut seen = HashSet::new();
    let indices = poses
        .iter()
        .map(|p| p["frame"].as_i64().ok_or(ImportError::InvalidMetadata))
        .collect::<Result<Vec<_>, _>>()?;
    if indices
        .iter()
        .any(|&i| i < original_count as i64 || i >= count as i64)
    {
        return Ok(doc);
    }
    let indices = indices
        .into_iter()
        .map(|i| i as usize)
        .filter(|i| seen.insert(*i))
        .collect::<Vec<_>>();
    let mut names: HashMap<String, bool> = HashMap::new();
    for r in m["regions"]
        .as_array()
        .ok_or(ImportError::InvalidMetadata)?
        .iter()
        .filter(|r| r.is_object())
    {
        let name = r["name"].as_str().ok_or(ImportError::InvalidMetadata)?;
        let portrait = r["source"].get(2).and_then(Value::as_i64) == Some(100)
            && r["source"].get(3).and_then(Value::as_i64) == Some(150);
        names
            .entry(name.to_owned())
            .and_modify(|all| *all &= portrait)
            .or_insert(portrait);
    }
    let definitions = frames[0]
        .chunks
        .iter()
        .enumerate()
        .filter(|(_, c)| c.kind == 0x2004)
        .map(|(i, c)| Ok((i, layer_name(c)?)))
        .collect::<Result<Vec<_>, ImportError>>()?;
    let mut changed = false;
    for (layer, (def, name)) in definitions.into_iter().enumerate() {
        if names.get(&name) != Some(&true) {
            continue;
        }
        let layer = u16::try_from(layer).map_err(|_| ImportError::InvalidTemplate)?;
        let Some(first) = frames[0]
            .chunks
            .iter()
            .find(|c| layer_cel(c, layer))
            .cloned()
        else {
            continue;
        };
        if first.body.len() < 20 || u16_at(&first.body, 7) != Some(2) {
            continue;
        }
        let mut matches = vec![];
        let mut all = true;
        for &i in &indices {
            let Some((j, c)) = frames[i]
                .chunks
                .iter()
                .enumerate()
                .find(|(_, c)| layer_cel(c, layer))
            else {
                all = false;
                break;
            };
            if !identical(&first, c)? {
                all = false;
                break;
            }
            matches.push((i, j));
        }
        if !all {
            continue;
        }
        for (i, j) in matches {
            if u16_at(&frames[i].chunks[j].body, 7) == Some(1) {
                continue;
            }
            let mut linked = vec![0; 18];
            linked[..7].copy_from_slice(&first.body[..7]);
            linked[7..9].copy_from_slice(&1u16.to_le_bytes());
            frames[i].chunks[j] = Chunk {
                kind: 0x2005,
                body: linked,
            };
            changed = true
        }
        if original_count == 1 && indices.len() == count - 1 {
            let body = &mut frames[0].chunks[def].body;
            let flags = u16_at(body, 0).ok_or(ImportError::InvalidTemplate)?;
            if flags & 16 == 0 {
                body[..2].copy_from_slice(&(flags | 16).to_le_bytes());
                changed = true
            }
        }
    }
    if changed {
        doc.ase = encode_frames(&doc.ase, &frames, false)?
    }
    doc.manifest["sharedPortraitCelsVersion"] = json!(1);
    Ok(doc)
}
fn num(v: &Value) -> Result<i64, ImportError> {
    v.as_i64().ok_or(ImportError::InvalidMetadata)
}
fn has_pixels(rgba: &[u8], row: usize, count: usize) -> bool {
    (row..row + 60).any(|y| (0..count * 40).any(|x| rgba[(y * 700 + x) * 4 + 3] != 0))
}
fn pose_cel(
    index: u16,
    x: i64,
    y: i64,
    rgba: &[u8],
    ax: usize,
    ay: usize,
) -> Result<Chunk, ImportError> {
    let mut pixels = Vec::with_capacity(40 * 60 * 4);
    for py in 0..60 {
        let start = ((ay + py) * 700 + ax) * 4;
        pixels.extend(&rgba[start..start + 40 * 4])
    }
    let mut body = rgba_cel(index, 40, 60, &pixels)?;
    let x = i16::try_from(x).map_err(|_| ImportError::InvalidRegion)?;
    let y = i16::try_from(y).map_err(|_| ImportError::InvalidRegion)?;
    body[2..4].copy_from_slice(&x.to_le_bytes());
    body[4..6].copy_from_slice(&y.to_le_bytes());
    Ok(Chunk { kind: 0x2005, body })
}
pub fn append_poses(
    mut doc: ImportedTemplate,
    rgba: &[u8],
) -> Result<ImportedTemplate, ImportError> {
    let part = doc.manifest["part"]
        .as_str()
        .ok_or(ImportError::InvalidMetadata)?;
    if !matches!(part, "clot" | "coat" | "cset" | "pant") || !doc.manifest["poseFrames"].is_null() {
        return Ok(doc);
    }
    if rgba.len() != 700 * 840 * 4 {
        return Ok(doc);
    }
    let mut frames = read_frames(&doc.ase)?;
    let original_count = frames.len();
    if original_count == 0 {
        return Err(ImportError::InvalidTemplate);
    }
    let first = &frames[0].chunks;
    let names = first
        .iter()
        .filter(|c| c.kind == 0x2004)
        .map(layer_name)
        .collect::<Result<Vec<_>, _>>()?;
    let regions = doc.manifest["regions"]
        .as_array()
        .ok_or(ImportError::InvalidMetadata)?;
    let mut groups = vec![];
    if matches!(part, "clot" | "coat" | "cset") {
        groups.push((
            "手臂动作一",
            120usize,
            540usize,
            15usize,
            120usize,
            540usize,
        ));
        groups.push(("手臂动作二", 180, 600, 9, 120, 540));
    }
    if matches!(part, "pant" | "cset")
        || regions.iter().any(|r| {
            r["target"].get(1).and_then(Value::as_i64) == Some(300)
                && r["source"].get(2).and_then(Value::as_i64) == Some(40)
        })
    {
        groups.push((
            if matches!(part, "clot" | "coat") {
                "下摆动作"
            } else {
                "腿部动作"
            },
            300,
            720,
            12,
            300,
            720,
        ));
    }
    let mut tags = vec![(
        if original_count > 1 {
            "大人物动画"
        } else {
            "默认姿态"
        },
        0,
        original_count - 1,
    )];
    let mut poses = vec![];
    let mut appended = vec![];
    for (label, front, back, count, canonical_front, canonical_back) in groups {
        if !has_pixels(rgba, front, count) && !has_pixels(rgba, back, count) {
            continue;
        }
        let from = original_count + appended.len();
        for pose in 0..count {
            let mut mapping = regions.clone();
            let mut replacements = HashMap::new();
            for r in mapping.iter_mut().filter(|r| r.is_object()) {
                let ty = num(&r["target"][1])? as usize;
                if num(&r["source"][2])? != 40 || ty != canonical_front && ty != canonical_back {
                    continue;
                }
                let y = if ty == canonical_front { front } else { back };
                let name = r["name"].as_str().ok_or(ImportError::InvalidMetadata)?;
                let layer = names
                    .iter()
                    .position(|n| n == name)
                    .and_then(|i| u16::try_from(i).ok())
                    .ok_or(ImportError::MissingLayer)?;
                let cel = pose_cel(
                    layer,
                    num(&r["source"][0])?,
                    num(&r["source"][1])?,
                    rgba,
                    pose * 40,
                    y,
                )?;
                if replacements.insert(layer, cel).is_some() {
                    return Err(ImportError::InvalidRegion);
                }
                r["target"][0] = json!(pose * 40);
                r["target"][1] = json!(y)
            }
            let cels = first
                .iter()
                .filter(|c| c.kind == 0x2005)
                .map(|c| {
                    u16_at(&c.body, 0)
                        .and_then(|i| replacements.get(&i))
                        .unwrap_or(c)
                        .clone()
                })
                .collect();
            appended.push(Frame {
                chunks: cels,
                duration: 100,
                original_range: None,
            });
            poses.push(json!({"frame":original_count+appended.len()-1,"label":format!("{label} {}",pose+1),"regions":mapping}));
        }
        tags.push((label, from, original_count + appended.len() - 1));
    }
    if appended.is_empty() {
        return Ok(doc);
    }
    let mut body = vec![];
    u16_push(
        &mut body,
        u16::try_from(tags.len()).map_err(|_| ImportError::InvalidTemplate)?,
    );
    body.extend([0; 8]);
    for (label, a, b) in tags {
        u16_push(
            &mut body,
            u16::try_from(a).map_err(|_| ImportError::InvalidTemplate)?,
        );
        u16_push(
            &mut body,
            u16::try_from(b).map_err(|_| ImportError::InvalidTemplate)?,
        );
        body.push(0);
        u16_push(&mut body, 0);
        body.extend([0; 6]);
        body.extend([96, 112, 137, 0]);
        u16_push(&mut body, label.len() as u16);
        body.extend(label.as_bytes());
    }
    frames[0].chunks.retain(|c| c.kind != 0x2018);
    frames[0].chunks.push(Chunk { kind: 0x2018, body });
    frames.extend(appended);
    doc.ase = encode_frames(&doc.ase, &frames, true)?;
    doc.manifest["poseFrames"] = json!(poses);
    doc.manifest["poseOriginalFrameCount"] = json!(original_count);
    share_portrait_cels(doc)
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PoseSelection {
    pub component: &'static str,
    pub x: i32,
    pub front_row: i32,
    pub back_row: i32,
}
pub fn read_pose(meta: &Value, frame: i32) -> Result<Option<PoseSelection>, ImportError> {
    let Some(poses) = meta.get("poseFrames") else {
        return Ok(None);
    };
    let p = poses
        .as_array()
        .ok_or(ImportError::InvalidMetadata)?
        .iter()
        .find(|p| p["frame"].as_i64() == Some(i64::from(frame)));
    let Some(p) = p else { return Ok(None) };
    let label = p["label"].as_str().unwrap_or_default();
    let arm = label.starts_with("手臂");
    let front = if arm {
        if label.starts_with("手臂动作二") {
            180
        } else {
            120
        }
    } else {
        300
    };
    let r = p["regions"]
        .as_array()
        .ok_or(ImportError::InvalidMetadata)?
        .iter()
        .find(|r| {
            r["target"].get(1).and_then(Value::as_i64) == Some(i64::from(front))
                && r["source"].get(2).and_then(Value::as_i64) == Some(40)
        })
        .ok_or(ImportError::InvalidRegion)?;
    Ok(Some(PoseSelection {
        component: if arm { "arm" } else { "leg" },
        x: i32::try_from(num(&r["target"][0])?).map_err(|_| ImportError::InvalidRegion)?,
        front_row: front,
        back_row: front + 420,
    }))
}

// Format owns the existing ASE parser; pixels are supplied through two explicit callbacks.
// No second parser and no coupling of the format crate to Skia/image/platform.
pub fn refresh_actor_references(
    mut doc: ImportedTemplate,
    mut masks: impl FnMut(&[u8]) -> Result<(u8, u8), ImportError>,
    mut replace: impl FnMut(&[u8], u8, u8, &PoseSelection) -> Result<Vec<u8>, ImportError>,
) -> Result<ImportedTemplate, ImportError> {
    if !doc.manifest["poseFrames"]
        .as_array()
        .is_some_and(|x| !x.is_empty())
        || doc.manifest["actorPoseReferenceVersion"].as_i64() == Some(1)
    {
        return Ok(doc);
    }
    let mut frames = read_frames(&doc.ase)?;
    let first = frames.first().ok_or(ImportError::InvalidTemplate)?;
    let paint = doc.manifest["layers"]
        .as_array()
        .ok_or(ImportError::InvalidMetadata)?
        .iter()
        .map(|x| x["export"].as_bool().ok_or(ImportError::InvalidMetadata))
        .collect::<Result<Vec<_>, _>>()?;
    let mut references = HashMap::new();
    for c in first.chunks.iter().filter(|c| c.kind == 0x2005) {
        let index = u16_at(&c.body, 0).ok_or(ImportError::InvalidTemplate)?;
        if paint.get(usize::from(index)).is_none_or(|x| *x) {
            continue;
        }
        let (front, back) = masks(&c.body)?;
        if front != 0 || back != 0 {
            references.insert(index, (c.body.clone(), front, back));
        }
    }
    for (i, frame) in frames.iter_mut().enumerate() {
        let Some(pose) = read_pose(&doc.manifest, i as i32)? else {
            continue;
        };
        for c in frame.chunks.iter_mut().filter(|c| c.kind == 0x2005) {
            let index = u16_at(&c.body, 0).ok_or(ImportError::InvalidTemplate)?;
            if let Some((body, front, back)) = references.get(&index) {
                c.body = replace(body, *front, *back, &pose)?;
            }
        }
    }
    doc.ase = encode_frames(&doc.ase, &frames, false)?;
    doc.manifest["actorPoseReferenceVersion"] = json!(1);
    Ok(doc)
}
