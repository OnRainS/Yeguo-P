use serde_json::{Value, json};
use std::{fs, path::PathBuf};
use yeguo_raster::decode_image;
use yeguo_studio_asset_prep::{AnimationSource, animation::LocalAnimation};
#[test]
fn actual_full_strip_and_strict_alpha() {
    let root = std::env::temp_dir().join(format!(
        "yeguo-studio-strip-{}",
        uuid::Uuid::new_v4().simple()
    ));
    fs::create_dir_all(&root).unwrap();
    let evidence =
        PathBuf::from(r"F:\Rust\YeGuoRustBuild\parallel\studio_asset_prep_r002\evidence");
    let fixtures: Vec<Value> =
        serde_json::from_slice(&fs::read(evidence.join("cases.json")).unwrap()).unwrap();
    let template_root = PathBuf::from(
        r"F:\Rust\YeGuoRustBuild\parallel\ase_studio\evidence-template-003\csharp\case-021",
    );
    let app = root.join("app-empty");
    let mut report = vec![];
    let mut pix = 0u64;
    for c in fixtures {
        let key = c["key"].as_str().unwrap();
        let dir = evidence.join(key);
        let input = dir.join("f_wing123.zip");
        let ok = c["ok"].as_bool().unwrap();
        let raw =
            yeguo_h5_package::studio_animation_strip(fs::File::open(&input).unwrap(), "f_wing123");
        assert_eq!(raw.is_ok(), ok, "raw strip {key}");
        if !ok {
            report.push(json!({"key":key,"rejected":true}));
            continue;
        }
        let strip = raw.unwrap().unwrap();
        assert_eq!(
            strip.dimensions(),
            (
                c["w"].as_u64().unwrap() as u32,
                c["h"].as_u64().unwrap() as u32
            )
        );
        // All valid 840 strips exercise full real C# TryCreate; 81/82 frame portrait boundaries
        // verify raw strip acceptance and source count here, while existing C# assembly codec is reused.
        if key.starts_with("portrait") {
            let count = strip.width().div_ceil(100);
            assert_eq!(u64::from(count), c["count"].as_u64().unwrap());
            let expected: Value =
                serde_json::from_slice(&fs::read(dir.join("output.yeguo.json")).unwrap()).unwrap();
            let sequence = expected["animationSourceFrames"].as_array().unwrap();
            assert_eq!(sequence.len(), count as usize);
            for (i, frame) in sequence.iter().enumerate() {
                let index = frame.as_u64().unwrap() as u32 - 1;
                let actual = 100.min(strip.width() - 100 * index);
                let partial = yeguo_raster::crop(&strip, index * 100, 0, actual, 150).unwrap();
                let mut expected_frame = yeguo_raster::RgbaImage::new(100, 150);
                image::imageops::replace(&mut expected_frame, &partial, 0, 0);
                let atlas = decode_image(
                    &fs::read(dir.join("AnimationSource").join(format!("{i:03}.png"))).unwrap(),
                )
                .unwrap();
                let csharp = yeguo_raster::crop(&atlas, 600, 450, 100, 150).unwrap();
                let bad = expected_frame
                    .pixels()
                    .zip(csharp.pixels())
                    .filter(|(a, b)| a != b)
                    .count();
                assert_eq!(bad, 0, "{key} raw frame {i}");
                pix += 15000;
            }
            report.push(
                json!({"key":key,"accepted_raw_frames":count,"portrait_pixels_exact":count*15000}),
            );
            continue;
        }
        let rust = root
            .join("tmp")
            .join(uuid::Uuid::new_v4().simple().to_string());
        fs::create_dir_all(&rust).unwrap();
        let primary = rust.join("primary.png");
        fs::copy(dir.join("primary.png"), &primary).unwrap();
        let mut loader = LocalAnimation {
            roots: vec![dir.clone(), template_root.clone()],
            app: &app,
            source_root: &template_root,
        };
        let doc = loader
            .try_create(&input, &primary, Some("f_wing123"), "wing", 2)
            .unwrap()
            .unwrap();
        let expected: Value =
            serde_json::from_slice(&fs::read(dir.join("output.yeguo.json")).unwrap()).unwrap();
        for f in [
            "animationMotion",
            "animationSourceFrames",
            "animationDurations",
            "smallCharacterSource",
        ] {
            assert_eq!(doc.manifest[f], expected[f], "metadata {key}/{f}");
        }
        let count = doc.manifest["animationSourceFrames"]
            .as_array()
            .unwrap()
            .len();
        let original = fs::read(dir.join("output.ase")).unwrap();
        assert_eq!(&doc.ase[6..8], &original[6..8]);
        for i in 0..count {
            let name = format!("{i:03}.png");
            let a =
                decode_image(&fs::read(rust.join("AnimationSource").join(&name)).unwrap()).unwrap();
            let b =
                decode_image(&fs::read(dir.join("AnimationSource").join(&name)).unwrap()).unwrap();
            let mismatches = a.pixels().zip(b.pixels()).filter(|(x, y)| x != y).count();
            assert_eq!(mismatches, 0, "{key} frame {i}");
            pix += u64::from(a.width()) * u64::from(a.height());
        }
        report.push(json!({"key":key,"frames":count,"source_atlas":doc.manifest["smallCharacterSource"],"exact":true}));
    }
    println!("{}", json!({"cases":report,"pixels_exact":pix}));
    fs::remove_dir_all(root).unwrap();
}
