use serde_json::{Value, json};
use yeguo_p_actions::*;
use yeguo_text_icu::IcuText;
struct Port {
    v: Value,
    trace: Vec<String>,
}
impl Port {
    fn b(&self, k: &str) -> bool {
        self.v[k].as_bool().unwrap()
    }
    fn n(&self) -> i32 {
        self.v["source"].as_i64().unwrap() as i32
    }
}
impl CatalogImportPort for Port {
    fn asset_exists(&mut self, _: &str) -> bool {
        self.trace.push("exists".into());
        self.b("asset")
    }
    fn ensure(&mut self, _: &CatalogItem<'_>, archive: bool) -> bool {
        self.trace.push(format!(
            "ensure:{}",
            if archive { "archive" } else { "preview" }
        ));
        self.b(if archive {
            "ensureArchive"
        } else {
            "ensurePreview"
        })
    }
    fn is_diy(&mut self, _: i32) -> bool {
        self.b("diy")
    }
    fn player_override(&mut self, _: &str) -> bool {
        self.b("over")
    }
    fn contains(&mut self, c: &str, f: &str) -> bool {
        self.trace.push(format!("contains:{c}:{f}"));
        self.b(if f == "asset.zip" {
            "archive"
        } else {
            "pruned"
        })
    }
    fn can_download(&mut self, c: &str) -> bool {
        self.trace.push(format!("download:{c}"));
        self.b("online")
    }
    fn find_file(&mut self, c: &str, f: &str) -> Option<String> {
        self.trace.push(format!("find:{c}:{f}"));
        (self.n()
            == if f == "asset.zip" {
                1
            } else if f == "source.png" {
                2
            } else {
                3
            })
        .then(|| f.to_owned())
    }
    fn find_dynamic(&mut self, c: &str, f: &str) -> Option<String> {
        self.trace.push(format!("dynamic:{c}:{f}"));
        (self.n() == 4).then(|| "dynamic".into())
    }
}
fn main() {
    let root = std::path::PathBuf::from(std::env::args().nth(1).unwrap());
    let v: Value =
        serde_json::from_slice(&std::fs::read(root.join("cases.json")).unwrap()).unwrap();
    let mut mismatch = 0;
    let cases = v["cases"].as_array().unwrap();
    for c in cases {
        let mut p = Port {
            v: c["scenario"].clone(),
            trace: vec![],
        };
        let result = studio_source(
            &CatalogItem {
                id: 1,
                sex: 1,
                serial: 1,
                part: "hair",
                path: "catalog",
            },
            &mut p,
        );
        let r = match result {
            ImportSelection::NotReady => "NotReady".into(),
            ImportSelection::PreviewOnly => "PreviewOnly".into(),
            ImportSelection::Source(p) => format!("Source:{p}"),
        };
        if json!(r) != c["result"] || json!(p.trace) != c["trace"] {
            mismatch += 1;
        }
    }
    let text = IcuText::new("zh-CN").unwrap();
    let names = v["names"].as_array().unwrap();
    for c in names {
        let result = wardrobe_name(
            c["name"].as_str().unwrap(),
            c["entries"]
                .as_array()
                .unwrap()
                .iter()
                .map(|e| e.as_str().unwrap()),
            c["allow"].as_bool().unwrap(),
            &text,
        );
        if json!(format!("{result:?}")) != c["res"] {
            mismatch += 1;
        }
    }
    let r =
        json!({"source_decisions":cases.len(),"wardrobe_names":names.len(),"mismatches":mismatch});
    std::fs::write(
        root.join("result.json"),
        serde_json::to_vec_pretty(&r).unwrap(),
    )
    .unwrap();
    println!("{r}");
    assert_eq!(mismatch, 0);
}
