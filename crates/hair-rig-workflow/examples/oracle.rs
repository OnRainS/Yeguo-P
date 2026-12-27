use serde_json::{Value, json};
use std::{
    collections::HashMap,
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_h5_package::RgbaImage;
use yeguo_hair_rig_adapter::actor::ActorReferences;
use yeguo_hair_rig_core::rig;
use yeguo_hair_rig_workflow::{TemplateInput, create};
fn image(p: &Path, w: u32, h: u32) -> io::Result<RgbaImage> {
    RgbaImage::from_raw(w, h, fs::read(p)?).ok_or_else(|| io::Error::other("invalid dimensions"))
}
fn main() {
    let mut input = String::new();
    io::stdin().read_to_string(&mut input).unwrap();
    for line in input.lines() {
        let q: Value = serde_json::from_str(line).unwrap();
        let id = &q["id"];
        let p = Path::new(q["path"].as_str().unwrap());
        let out = (|| -> io::Result<Value> {
            let atlas = image(&p.join("actor.rgba"), 700, 840)?;
            let mut n = HashMap::new();
            for d in [3, 7] {
                for part in ["leg", "body", "head", "arm"] {
                    n.insert(
                        (d, part.into()),
                        image(&p.join(format!("dir{d}_{part}.rgba")), 40, 60)?,
                    );
                }
            }
            let actor = ActorReferences::new(atlas, n)?;
            let neutral = image(&p.join("neutral.rgba"), 700, 840)?;
            let preset = rig::read_rig(&fs::read_to_string(
                p.join("Assets/ActionPoseReference/clothes-rig-v1.json"),
            )?)
            .map_err(|e| io::Error::other(format!("{e:?}")))?;
            let draft = create(
                &neutral,
                &p.join("rs"),
                &p.join("source.yeguo.json"),
                "synthetic title",
                &preset,
                &actor,
                |part, sex| {
                    let t = p.join("Tools/PicaTemplate/output").join(format!(
                        "yeguo_{part}_{}_compact.ase",
                        if sex == 1 { "m" } else { "f" }
                    ));
                    Ok(TemplateInput {
                        ase: fs::read(&t)?,
                        manifest: serde_json::from_slice(&fs::read(
                            t.with_extension("yeguo.json"),
                        )?)
                        .map_err(io::Error::other)?,
                    })
                },
            )?;
            Ok(json!({"id":id,"ok":true,"project":draft.project,"count":draft.generated_frames}))
        })();
        println!(
            "{}",
            out.unwrap_or_else(|e| json!({"id":id,"ok":false,"error":e.to_string()}))
        );
    }
}
