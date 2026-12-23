use serde_json::{Value, json};
use std::{
    collections::{HashMap, HashSet},
    path::{Path, PathBuf},
};
use yeguo_appearance::Outfit;
use yeguo_p_catalog::*;
fn strv(v: &Value) -> String {
    v.as_str().unwrap().to_string()
}
fn int(v: &Value) -> i32 {
    v.as_i64().unwrap() as i32
}
fn strings(v: &Value) -> Vec<String> {
    v.as_array().unwrap().iter().map(strv).collect()
}
fn pstr(p: PathBuf) -> String {
    p.to_string_lossy().into_owned()
}
struct Fs {
    index: Value,
    roots: Vec<String>,
    packed: Vec<String>,
    online: Option<HashSet<String>>,
}
impl Sources for Fs {
    fn index(&self) -> Option<Value> {
        Some(self.index.clone())
    }
    fn roots(&self) -> Vec<String> {
        self.roots.clone()
    }
    fn directories(&self, r: &str) -> Vec<String> {
        std::fs::read_dir(r)
            .into_iter()
            .flatten()
            .flatten()
            .filter(|e| e.path().is_dir())
            .map(|e| e.file_name().to_string_lossy().into_owned())
            .collect()
    }
    fn loose_catalog(&self, r: &str, c: &str) -> String {
        pstr(Path::new(r).join(c).join("catalog.png"))
    }
    fn virtual_catalog(&self, c: &str) -> String {
        format!("asset:{c}/catalog.png")
    }
    fn exists(&self, p: &str) -> bool {
        if let Some(p) = p.strip_prefix("asset:") {
            Path::new(&self.roots[0]).join(p).is_file()
                || self.packed.iter().any(|c| p.starts_with(&format!("{c}/")))
        } else {
            Path::new(p).is_file()
        }
    }
    fn packed_codes(&self) -> Vec<String> {
        self.packed.clone()
    }
    fn can_download(&self, c: &str) -> Option<bool> {
        self.online.as_ref().map(|s| s.contains(c))
    }
}
fn g(v: &Value) -> Garment {
    Garment {
        id: int(&v["Id"]),
        serial: int(&v["Serial"]),
        sex: int(&v["Sex"]),
        part: strv(&v["Part"]),
        name: strv(&v["Name"]),
        path: strv(&v["Path"]),
        unavailable: v["Unavailable"].as_bool().unwrap(),
        unverified: v["Unverified"].as_bool().unwrap(),
    }
}
fn main() {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    let cases: Vec<Value> =
        serde_json::from_slice(&std::fs::read(root.join("cases.json")).unwrap()).unwrap();
    let mut count = 0;
    let mut mismatch = 0;
    let mut rowcount = 0;
    let mut states = 0;
    for c in cases {
        let n = int(&c["n"]);
        let fs = Fs {
            index: c["index"].clone(),
            roots: strings(&c["roots"]),
            packed: strings(&c["packed"]),
            online: (!c["online"].is_null()).then(|| strings(&c["online"]).into_iter().collect()),
        };
        let mut all = official(&fs);
        let expected: Vec<_> = c["official"].as_array().unwrap().iter().map(g).collect();
        rowcount += expected.len();
        count += 1;
        if all != expected {
            mismatch += 1;
            eprintln!("official {n} actual {} vs {}", all.len(), expected.len());
            for (a, b) in all.iter().zip(expected.iter()) {
                if a != b {
                    eprintln!("{a:?} != {b:?}");
                    break;
                }
            }
        }
        let diy: Vec<Diy> = c["diy"]
            .as_array()
            .unwrap()
            .iter()
            .map(|d| Diy {
                id: int(&d["Id"]),
                serial: int(&d["Serial"]),
                sex: int(&d["Sex"]),
                part: strv(&d["Part"]),
                name: strv(&d["Name"]),
                render: RenderSettings {
                    cover_head: d["CoverHead"].as_bool().unwrap(),
                    display_template: d["DisplayTemplate"].as_bool().unwrap(),
                    use_mask: d["UseMask"].as_bool().unwrap(),
                    motion_name: d["MotionName"].as_str().map(str::to_owned),
                },
                animation_durations: d["AnimationDurations"]
                    .as_array()
                    .map(|v| v.iter().map(int).collect()),
                ..Default::default()
            })
            .collect();
        let md = append_diy(
            &mut all,
            &diy,
            |code| fs.loose_catalog(&fs.roots[0], code),
            |p| fs.exists(p),
        );
        count += 1;
        let exp: Vec<_> = c["all"].as_array().unwrap().iter().map(g).collect();
        if all != exp {
            mismatch += 1;
            eprintln!("diy {n}");
        }
        count += 1;
        let j:Value=Value::Object(md.into_iter().map(|(id,m)|(id.to_string(),json!({"coverHead":m.cover_head,"displaytemplate":m.display_template,"useMask":m.use_mask,"motionName":m.motion_name}))).collect());
        if j != c["metadata"] {
            mismatch += 1;
            eprintln!("meta {n}");
        }
        let mut timing = HashMap::new();
        add_diy_motion(&mut timing, &diy);
        count += 1;
        let j: Value = Value::Object(
            timing
                .into_iter()
                .map(|(name, steps)| {
                    (
                        name,
                        json!(
                            steps
                                .iter()
                                .map(|s| json!({"frame":s.frame,"duration":s.duration}))
                                .collect::<Vec<_>>()
                        ),
                    )
                })
                .collect(),
        );
        if j != c["motion"] {
            mismatch += 1;
            eprintln!("motion {n}");
        }
        count += 1;
        let ids = load_favorites(if n % 2 == 0 { b"[5,1,5,3]" } else { b"[bad]" });
        if save_favorites(&ids) != strv(&c["favorites"]) {
            mismatch += 1;
            eprintln!("favorites {n}");
        }
        for s in c["states"].as_array().unwrap() {
            states += 1;
            let state = Outfit {
                slots: std::array::from_fn(|i| int(&s["slots"][i])),
                variants: std::array::from_fn(|i| int(&s["variants"][i])),
                ..Default::default()
            };
            let r = resolve_equipped(&state, &all).map(|g| g.map(|g| g.id));
            count += 1;
            if json!(r) != s["resolved"] {
                mismatch += 1;
                eprintln!("resolve {n}");
            }
            let w = wear(&state, &g(&s["wear"])).unwrap_or(state.clone());
            count += 1;
            if json!(w.slots) != s["afterSlots"] || json!(w.variants) != s["afterVariants"] {
                mismatch += 1;
                eprintln!("wear {n}");
            }
        }
    }
    let result =
        json!({"scenarios":count,"official_rows":rowcount,"states":states,"mismatches":mismatch});
    std::fs::write(
        root.join("rust_result.json"),
        serde_json::to_vec_pretty(&result).unwrap(),
    )
    .unwrap();
    println!("{}", result);
}
