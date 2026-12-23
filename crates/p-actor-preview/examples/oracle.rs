use serde_json::Value;
use std::{
    collections::HashMap,
    path::{Path, PathBuf},
};
use yeguo_appearance::Outfit;
use yeguo_light_preview_render::PARTS;
use yeguo_p_actor_preview::*;
struct Files(PathBuf);
fn pstr(p: PathBuf) -> String {
    p.to_string_lossy().into_owned()
}
impl Assets for Files {
    fn asset(&self, g: &str, f: &str) -> String {
        pstr(self.0.join(g).join(f))
    }
    fn exists(&self, p: &str) -> bool {
        Path::new(p).is_file()
    }
    fn costume(&self, c: &str, f: &str) -> Option<String> {
        let p = pstr(self.0.join("costumes").join(c).join(f));
        self.exists(&p).then_some(p)
    }
    fn packed_catalog(&self, _: &str) -> bool {
        false
    }
    fn dynamic_files(&mut self, source: &FrameSource, prefix: &str) -> Vec<String> {
        let p = match source {
            FrameSource::Loose(p) => PathBuf::from(p),
            FrameSource::Packed(c) | FrameSource::Materialize(c) => self.0.join("costumes").join(c),
        };
        std::fs::read_dir(p)
            .into_iter()
            .flatten()
            .flatten()
            .filter(|e| {
                e.file_name()
                    .to_string_lossy()
                    .to_ascii_lowercase()
                    .starts_with(&prefix.to_ascii_lowercase())
                    && e.path()
                        .extension()
                        .is_some_and(|s| s.eq_ignore_ascii_case("png"))
            })
            .map(|e| pstr(e.path()))
            .collect()
    }
    fn original_dynamic_exists(&self, c: &str, f: &str) -> bool {
        self.0
            .join("Assets")
            .join("Dynamic")
            .join(c)
            .join(f)
            .is_file()
    }
    fn custom_face(&self, i: i32, f: &str) -> String {
        pstr(self.0.join("custom").join(i.to_string()).join(f))
    }
    fn image(&mut self, p: &str) -> Option<image::RgbaImage> {
        image::open(p).ok().map(|i| i.into_rgba8())
    }
}
fn int(v: &Value) -> i32 {
    v.as_i64().unwrap() as i32
}
fn main() {
    let root = std::fs::canonicalize(std::env::args().nth(1).unwrap()).unwrap();
    let root = PathBuf::from(root.to_string_lossy().trim_start_matches(r"\\?\"));
    let mut a = Files(root.clone());
    let cases: Vec<Value> =
        serde_json::from_slice(&std::fs::read(root.join("cases.json")).unwrap()).unwrap();
    let mut px = 0;
    let mut bad = 0;
    let mut max = 0;
    let mut bad_signature = 0;
    let mut bad_images = 0;
    let mut details = vec![];
    for c in &cases {
        let n = int(&c["n"]);
        let outfit = Outfit {
            sex: int(&c["sex"]),
            face: int(&c["face"]),
            slots: std::array::from_fn(|i| int(&c["slots"][i])),
            variants: std::array::from_fn(|i| int(&c["variants"][i])),
        };
        let equipped = std::array::from_fn(|i| {
            (outfit.slots[i] > 0).then(|| Equipped {
                id: i as i32 + 1,
                sex: 1,
                serial: 1,
                path: pstr(
                    root.join("costumes")
                        .join(format!("m_{}001", PARTS[i]))
                        .join("catalog.png"),
                ),
                virtual_asset: false,
                authored: false,
            })
        });
        let official = (0..10)
            .map(|i| {
                let m = &c["meta"][i];
                (
                    format!("m_{}001", PARTS[i]),
                    Meta {
                        cover_head: m["coverHead"].as_bool().unwrap(),
                        display_template: m["displaytemplate"].as_bool().unwrap(),
                        use_mask: m["useMask"].as_bool().unwrap(),
                        motion_name: m["motionName"].as_str().unwrap().into(),
                    },
                )
            })
            .collect();
        let draft_path = pstr(root.join("draft").join("catalog.png"));
        let draft = int(&c["draft"]);
        let view = Preview {
            outfit: &outfit,
            equipped: &equipped,
            official: &official,
            diy: &HashMap::new(),
            motion: &HashMap::new(),
            draft: (draft >= 0).then_some((draft as usize, draft_path.as_str())),
            posed: c["posed"].as_bool().unwrap(),
            baked: false,
            direction: int(&c["dir"]),
            elapsed: c["elapsed"].as_i64().unwrap(),
        };
        let small = c["small"].as_bool().unwrap();
        let mut f = Frames::default();
        let plan = if small {
            view.small(&mut a, &mut f)
        } else {
            view.large(&mut a, &mut f)
        };
        let sig = view.signature(&mut a, &mut f, small);
        if sig != c["signature"].as_str().unwrap() {
            bad_signature += 1;
            eprintln!("signature {n}: {sig:?} != {:?}", c["signature"]);
        }
        let got = render(&plan, &mut a, small);
        let expected = image::open(root.join("expected").join(format!("{n}.png")))
            .unwrap()
            .into_rgba8();
        let (mut local, mut lm) = (0, 0);
        for (p, q) in got.pixels().zip(expected.pixels()) {
            px += 1;
            if p != q {
                local += 1;
                for (x, y) in p.0.iter().zip(q.0) {
                    lm = lm.max(x.abs_diff(y));
                }
            }
        }
        bad += local;
        max = max.max(lm);
        if local > 0 {
            bad_images += 1;
            details.push(serde_json::json!({"n":n,"small":small,"pixels":local,"max":lm}));
        }
    }
    let v = serde_json::json!({"cases":cases.len(),"pixels":px,"bad_images":bad_images,"bad_pixels":bad,"max_channel_error":max,"bad_signature":bad_signature,"details":details});
    std::fs::write(
        root.join("rust_result.json"),
        serde_json::to_vec_pretty(&v).unwrap(),
    )
    .unwrap();
    println!("{}", v);
}
