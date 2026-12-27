use serde::{Deserialize, Serialize};
const W: usize = 40;
const H: usize = 60;
const ATLAS_W: usize = 700;
const ATLAS_H: usize = 840;
const CELL_BYTES: usize = W * H * 4;
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RigPoint {
    pub x: f32,
    pub y: f32,
}
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RigChain {
    pub root: RigPoint,
    pub joint: RigPoint,
    pub tip: RigPoint,
}
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RigStrip {
    pub row: i32,
    pub source_row: i32,
    pub source: Vec<RigChain>,
    pub frames: Vec<Vec<RigChain>>,
}
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct ClothingRig {
    pub schema: i32,
    pub width: i32,
    pub height: i32,
    pub strips: Vec<RigStrip>,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Error {
    InvalidPreset,
    InvalidCell,
    ShortBone,
    UnsupportedPart,
    MissingPaint,
    LongHem,
    BlankPose,
    InvalidAtlas,
}
fn points(c: &RigChain) -> [RigPoint; 3] {
    [c.root, c.joint, c.tip]
}
pub fn read_rig(input: &str) -> Result<ClothingRig, Error> {
    let rig: ClothingRig = serde_json::from_str(input).map_err(|_| Error::InvalidPreset)?;
    validate(&rig)?;
    Ok(rig)
}
pub fn validate(rig: &ClothingRig) -> Result<(), Error> {
    if rig.schema != 1 || rig.width != 40 || rig.height != 60 || rig.strips.len() != 6 {
        return Err(Error::InvalidPreset);
    }
    for s in &rig.strips {
        let expected = match s.row {
            120 | 540 => 15,
            180 | 600 => 9,
            _ => 12,
        };
        if s.frames.len() != expected
            || s.source.len() != 2
            || s.frames.iter().any(|c| c.len() != 2)
        {
            return Err(Error::InvalidPreset);
        }
        for c in s.source.iter().chain(s.frames.iter().flatten()) {
            for p in points(c) {
                if !p.x.is_finite()
                    || !p.y.is_finite()
                    || p.x < 0.
                    || p.x >= 40.
                    || p.y < 0.
                    || p.y >= 60.
                {
                    return Err(Error::InvalidPreset);
                }
            }
        }
    }
    Ok(())
}
#[derive(Clone, Copy)]
struct Bone {
    a: RigPoint,
    b: RigPoint,
}
fn bones(c: &[RigChain]) -> [Bone; 4] {
    [
        Bone {
            a: c[0].root,
            b: c[0].joint,
        },
        Bone {
            a: c[0].joint,
            b: c[0].tip,
        },
        Bone {
            a: c[1].root,
            b: c[1].joint,
        },
        Bone {
            a: c[1].joint,
            b: c[1].tip,
        },
    ]
}
fn delta(a: f32, b: f32) -> f64 {
    f64::from(a - b)
} // C# subtraction of Single happens before promotion.
fn distance(p: RigPoint, b: Bone) -> f64 {
    let dx = delta(b.b.x, b.a.x);
    let dy = delta(b.b.y, b.a.y);
    let len = dx * dx + dy * dy;
    let x = delta(p.x, b.a.x);
    let y = delta(p.y, b.a.y);
    let t = if len < 0.01 {
        0.
    } else {
        ((x * dx + y * dy) / len).clamp(0., 1.)
    };
    (x - t * dx).powi(2) + (y - t * dy).powi(2)
}
fn map(p: RigPoint, from: Bone, to: Bone) -> Result<RigPoint, Error> {
    let dx = delta(from.b.x, from.a.x);
    let dy = delta(from.b.y, from.a.y);
    let len = (dx * dx + dy * dy).sqrt();
    let tx = delta(to.b.x, to.a.x);
    let ty = delta(to.b.y, to.a.y);
    let target_len = (tx * tx + ty * ty).sqrt();
    if len < 0.25 || target_len < 0.25 {
        return Err(Error::ShortBone);
    }
    let x = delta(p.x, from.a.x);
    let y = delta(p.y, from.a.y);
    let u = (x * dx + y * dy) / (len * len);
    let v = (-x * dy + y * dx) / len;
    Ok(RigPoint {
        x: (f64::from(to.a.x) + u * tx - v * ty / target_len) as f32,
        y: (f64::from(to.a.y) + u * ty + v * tx / target_len) as f32,
    })
}
fn owner(p: RigPoint, b: &[Bone; 4]) -> usize {
    let mut best = 0;
    for i in 1..4 {
        if distance(p, b[i]) < distance(p, b[best]) {
            best = i
        }
    }
    best
}
fn point(x: usize, y: usize) -> RigPoint {
    RigPoint {
        x: x as f32 + 0.5,
        y: y as f32 + 0.5,
    }
}
fn valid_point(p: RigPoint) -> bool {
    p.x.is_finite() && p.y.is_finite()
}
fn pixel_offset(p: RigPoint) -> Option<usize> {
    if !valid_point(p) {
        return None;
    }
    let (x, y) = (p.x.floor() as i32, p.y.floor() as i32);
    if !(0..40).contains(&x) || !(0..60).contains(&y) {
        return None;
    }
    Some((y as usize * W + x as usize) * 4)
}
pub fn warp(
    source: &[u8],
    source_chains: &[RigChain],
    target_chains: &[RigChain],
) -> Result<Vec<u8>, Error> {
    if source.len() != CELL_BYTES || source_chains.len() != 2 || target_chains.len() != 2 {
        return Err(Error::InvalidCell);
    }
    if source_chains
        .iter()
        .chain(target_chains)
        .flat_map(points)
        .any(|p| !valid_point(p))
    {
        return Err(Error::InvalidCell);
    }
    if source_chains == target_chains {
        return Ok(source.to_vec());
    }
    let from = bones(source_chains);
    let to = bones(target_chains);
    let mut output = vec![0; CELL_BYTES];
    for y in 0..H {
        for x in 0..W {
            let target = point(x, y);
            let mut best = f64::MAX;
            let mut chosen = None;
            for b in 0..4 {
                let mapped = map(target, to[b], from[b])?;
                let Some(off) = pixel_offset(mapped) else {
                    continue;
                };
                if source[off + 3] == 0 {
                    continue;
                }
                let sample = point((off / 4) % W, (off / 4) / W);
                let own = owner(sample, &from);
                if distance(sample, from[b]) > distance(sample, from[own]) + 0.5 {
                    continue;
                }
                let score = distance(target, to[b]);
                if score < best {
                    best = score;
                    chosen = Some(off)
                }
            }
            if let Some(off) = chosen {
                let dst = (y * W + x) * 4;
                output[dst..dst + 4].copy_from_slice(&source[off..off + 4])
            }
        }
    }
    // Fill uncovered joint pixels from owning bone only, in source row order.
    for sy in 0..H {
        for sx in 0..W {
            let off = (sy * W + sx) * 4;
            if source[off + 3] == 0 {
                continue;
            }
            let sample = point(sx, sy);
            let b = owner(sample, &from);
            let Some(dst) = pixel_offset(map(sample, from[b], to[b])?) else {
                continue;
            };
            if output[dst + 3] == 0 {
                output[dst..dst + 4].copy_from_slice(&source[off..off + 4])
            }
        }
    }
    Ok(output)
}
fn painted(a: &[u8], row: usize) -> bool {
    (row..row + H).any(|y| (0..W).any(|x| a[(y * ATLAS_W + x) * 4 + 3] != 0))
}
fn cell(a: &[u8], row: usize) -> Vec<u8> {
    let mut out = Vec::with_capacity(CELL_BYTES);
    for y in row..row + H {
        let x = y * ATLAS_W * 4;
        out.extend(&a[x..x + W * 4])
    }
    out
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct GeneratedRig {
    pub atlas: Vec<u8>,
    pub generated_frames: u32,
}
// Candidate generation is transactional in memory: a failure does not mutate source.
pub fn generate(atlas: &[u8], part: &str, rig: &ClothingRig) -> Result<GeneratedRig, Error> {
    if !matches!(part, "clot" | "pant") {
        return Err(Error::UnsupportedPart);
    }
    if atlas.len() != ATLAS_W * ATLAS_H * 4 {
        return Err(Error::InvalidAtlas);
    }
    let front = if part == "clot" { 120 } else { 300 };
    let back = front + 420;
    if !painted(atlas, front)
        || !painted(atlas, back)
        || part == "clot" && (!painted(atlas, 60) || !painted(atlas, 480))
    {
        return Err(Error::MissingPaint);
    }
    if part == "clot" && (painted(atlas, 300) || painted(atlas, 720)) {
        return Err(Error::LongHem);
    }
    validate(rig)?;
    let mut result = atlas.to_vec();
    let mut count = 0;
    for s in rig.strips.iter().filter(|s| {
        if part == "clot" {
            matches!(s.row, 120 | 180 | 540 | 600)
        } else {
            matches!(s.row, 300 | 720)
        }
    }) {
        let row = usize::try_from(s.row).map_err(|_| Error::InvalidPreset)?;
        let source_row = usize::try_from(s.source_row).map_err(|_| Error::InvalidPreset)?;
        if row + H > ATLAS_H || source_row > ATLAS_H - H || s.frames.len() * W > ATLAS_W {
            return Err(Error::InvalidPreset);
        }
        let source = cell(atlas, source_row);
        for (f, chains) in s.frames.iter().enumerate() {
            let pose = warp(&source, &s.source, chains)?;
            if !pose.iter().skip(3).step_by(4).any(|&a| a != 0) {
                return Err(Error::BlankPose);
            }
            for y in 0..H {
                let dst = ((row + y) * ATLAS_W + f * W) * 4;
                let src = y * W * 4;
                result[dst..dst + W * 4].copy_from_slice(&pose[src..src + W * 4]);
            }
            count += 1;
        }
    }
    Ok(GeneratedRig {
        atlas: result,
        generated_frames: count / 2,
    })
}
