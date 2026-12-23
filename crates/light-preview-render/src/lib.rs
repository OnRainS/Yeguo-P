pub const PARTS: [&str; 10] = [
    "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing",
];
const ORDER: [(&str, &str); 13] = [
    ("hair", "head_back"),
    ("wing", "body"),
    ("base", ""),
    ("pant", "body"),
    ("clot", "body"),
    ("coat", "body"),
    ("bear", "head_front"),
    ("glas", "head_front"),
    ("cset", "body"),
    ("hair", "head_front"),
    ("mask", "head_front"),
    ("hats", "head_front"),
    ("wing", "wing_mask"),
];
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Flags {
    pub cover_head: bool,
    pub display_template: bool,
    pub use_mask: bool,
}
pub trait Catalog {
    fn available(&self, code: &str) -> bool;
    fn metadata(&self, code: &str) -> bool;
    fn flags(&self, code: &str) -> Flags;
}
pub fn code(sex: i32, part: &str, serial: i32) -> String {
    format!(
        "{}_{}{serial:03}",
        match sex {
            1 => "m",
            2 => "f",
            _ => "u",
        },
        part
    )
}
pub fn resolve_code(c: &impl Catalog, part: &str, serial: i32, variant: Option<i32>) -> String {
    let candidates = variant.map_or_else(|| vec![2, 0, 1], |v| vec![v]);
    for v in &candidates {
        let k = code(*v, part, serial);
        if c.available(&k) {
            return k;
        }
    }
    for v in &candidates {
        let k = code(*v, part, serial);
        if c.metadata(&k) {
            return k;
        }
    }
    code(candidates[0], part, serial)
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Draw {
    Base {
        file: String,
        required: bool,
    },
    Garment {
        code: String,
        layer: &'static str,
        masked: bool,
        required: bool,
    },
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Plan {
    pub codes: [Option<String>; 10],
    pub draws: Vec<Draw>,
}
pub fn plan(c: &impl Catalog, slots: [i32; 10], variants: Option<[i32; 10]>) -> Plan {
    let suit = slots[0] > 0;
    let mut codes: [Option<String>; 10] = Default::default();
    for i in 0..10 {
        if slots[i] <= 0 || suit && [2, 3, 4, 9].contains(&i) {
            continue;
        }
        let cover0 = codes[0].as_deref().is_some_and(|k| c.flags(k).cover_head);
        let cover1 = codes[1].as_deref().is_some_and(|k| c.flags(k).cover_head);
        if i == 1 && cover0 || i == 5 && (cover0 || cover1) {
            continue;
        }
        codes[i] = Some(resolve_code(c, PARTS[i], slots[i], variants.map(|v| v[i])));
    }
    let model = if codes[0]
        .as_ref()
        .or(codes[1].as_ref())
        .or(codes[2].as_ref())
        .is_some_and(|x| x.starts_with("m_"))
    {
        "m"
    } else {
        "f"
    };
    let mut draws = vec![];
    for (part, layer) in ORDER {
        if part == "base" {
            let body = !suit
                && (slots[2] == 0
                    || codes[2]
                        .as_deref()
                        .is_some_and(|k| c.flags(k).display_template));
            let leg = !suit
                && (slots[3] == 0
                    || codes[3]
                        .as_deref()
                        .is_some_and(|k| c.flags(k).display_template));
            if body {
                draws.push(Draw::Base {
                    file: format!("model_{model}body.png"),
                    required: false,
                })
            }
            if leg {
                draws.push(Draw::Base {
                    file: format!("model_{model}leg.png"),
                    required: false,
                })
            }
            draws.push(Draw::Base {
                file: format!("model_{model}head.png"),
                required: true,
            });
            draws.push(Draw::Base {
                file: format!("face_default_{model}.png"),
                required: false,
            });
            continue;
        }
        let i = PARTS.iter().position(|p| *p == part).unwrap();
        if let Some(code) = &codes[i] {
            draws.push(Draw::Garment {
                code: code.clone(),
                layer,
                masked: layer.starts_with("head_") && c.flags(code).use_mask,
                required: layer != "head_back" && layer != "wing_mask",
            })
        }
    }
    Plan { codes, draws }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Crop {
    pub x: u32,
    pub y: u32,
    pub width: u32,
    pub height: u32,
}
pub fn crop(width: u32, height: u32, layer: &str) -> Option<Crop> {
    if width >= 700 && height >= 780 {
        let y = match layer {
            "head_front" => 0,
            "head_back" => 150,
            "body" => 300,
            "wing_mask" => 450,
            _ => return None,
        };
        Some(Crop {
            x: 600,
            y,
            width: 100,
            height: 150,
        })
    } else if width == 160 && height == 60 && matches!(layer, "head_front" | "head_back") {
        Some(Crop {
            x: if layer == "head_front" { 40 } else { 120 },
            y: 0,
            width: 40,
            height: 60,
        })
    } else if width >= 100 && height == 150 {
        Some(Crop {
            x: 0,
            y: 0,
            width: 100,
            height: 150,
        })
    } else {
        None
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ArchivePlan {
    LooseOverride,
    Packed,
    LooseLayers,
    CachedZip,
    MaterializeNative {
        key: String,
    },
    Download {
        key: String,
        hash: String,
        url: String,
    },
    Missing,
}
pub trait ArchiveFacts {
    fn override_file(&self) -> bool;
    fn packed(&self) -> bool;
    fn loose_png(&self) -> bool;
    fn cached_zip(&self) -> bool;
    fn native_available(&self, key: &str) -> bool;
    fn manifest_hash(&self, key: &str) -> Option<String>;
}
pub fn archive_plan(code: &str, facts: &impl ArchiveFacts) -> ArchivePlan {
    if facts.override_file() {
        return ArchivePlan::LooseOverride;
    }
    if facts.packed() {
        return ArchivePlan::Packed;
    }
    if facts.loose_png() {
        return ArchivePlan::LooseLayers;
    }
    if facts.cached_zip() {
        return ArchivePlan::CachedZip;
    }
    let folder = if code.starts_with("m_") {
        "boy"
    } else if code.starts_with("f_") {
        "girl"
    } else {
        "all"
    };
    let key = format!("actorCostume/{folder}/{code}.zip");
    if facts.native_available(&key) {
        return ArchivePlan::MaterializeNative { key };
    }
    let Some(hash) = facts.manifest_hash(&key) else {
        return ArchivePlan::Missing;
    };
    // Unlike previous length-only check, don't build partner URLs from invalid digest data.
    if hash.len() != 32 || !hash.bytes().all(|b| b.is_ascii_hexdigit()) {
        return ArchivePlan::Missing;
    }
    ArchivePlan::Download {
        key,
        url: format!(
            "https://web.picatown.com/release/res/actorCostume/{folder}/{hash}_{code}.zip"
        ),
        hash,
    }
}
pub trait Images {
    fn load(&mut self, draw: &Draw) -> Option<image::RgbaImage>;
}
pub fn compose(p: &Plan, images: &mut impl Images) -> Option<image::RgbaImage> {
    let mut canvas = image::RgbaImage::new(100, 150);
    for draw in &p.draws {
        let required = match draw {
            Draw::Base { required, .. } | Draw::Garment { required, .. } => *required,
        };
        let Some(mut layer) = images.load(draw) else {
            if required { return None } else { continue }
        };
        if layer.dimensions() != (100, 150) {
            layer =
                image::imageops::resize(&layer, 100, 150, image::imageops::FilterType::Triangle);
        }
        image::imageops::overlay(&mut canvas, &layer, 0, 0);
    }
    Some(canvas)
}

pub mod local;
