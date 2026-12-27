use std::{fs, fs::File, path::PathBuf};
use yeguo_h5_package::*;
fn main() {
    let mut args = std::env::args().skip(1);
    let f = PathBuf::from(args.next().unwrap());
    let t = PathBuf::from(args.next().unwrap());
    fs::create_dir_all(&t).unwrap();
    for line in fs::read_to_string(f.join("cases.txt")).unwrap().lines() {
        let a = line.split('|').collect::<Vec<_>>();
        let name = a[0];
        let code = a[1];
        let part = a[2];
        let mask = a[3] == "1";
        let path = f.join(format!("{name}.zip"));
        let dir = t.join(name);
        fs::create_dir_all(&dir).unwrap();
        let info = read_package_path(&path).map_or("ERR".into(), |i| {
            format!(
                "{}|{}|{}|{}|{}",
                i.code,
                i.part.unwrap_or_default(),
                i.sex.map(|n| n.to_string()).unwrap_or_default(),
                i.name.as_deref().unwrap_or("-"),
                i.yg_code.as_deref().unwrap_or("-")
            )
        });
        let layout = validate_official_layout(File::open(&path).unwrap()).is_ok();
        let mut entries = PreviewEntries::new();
        let success = generate_packed_previews(
            File::open(&path).unwrap(),
            code,
            part,
            mask,
            None,
            &mut entries,
        )
        .is_ok();
        if success {
            for (n, b) in entries {
                fs::write(dir.join(n), b).unwrap()
            }
        }
        let primary = extract_primary_png(&path, &dir.join("primary.png")).is_ok();
        let eye = if let Ok(Some(im)) = extract_eye_portrait(File::open(&path).unwrap(), code) {
            fs::write(dir.join("eye.png"), encode_png(&im).unwrap()).unwrap();
            true
        } else {
            false
        };
        println!("{name}|{info}|{layout}|{success}|{primary}|{eye}");
    }
    let standard = f.join("atlas.png");
    let compact = f.join("compact.png");
    println!(
        "supported|{}|{}|{}",
        is_supported_image(&fs::read(&standard).unwrap(), "wing"),
        is_supported_image(&fs::read(&compact).unwrap(), "HAIR"),
        is_supported_image(&fs::read(&compact).unwrap(), "wing")
    );
    let ls = t.join("loose_standard");
    let lc = t.join("loose_compact");
    println!(
        "loose|{}|{}",
        process_loose_image(&standard, "m_cset123", "cset", &ls, true).is_ok(),
        process_loose_image(&compact, "f_hair123", "hair", &lc, true).is_ok()
    );
    fs::write(
        ls.join("animation_frame.png"),
        encode_png(&extract_animation_frame(&fs::read(&standard).unwrap(), "cset").unwrap())
            .unwrap(),
    )
    .unwrap();
    let od = t.join("official_dir");
    let op = f.join("animation_eye.zip");
    let success = process_official_zip_to_dir(&op, "f_glas125", "glas", &od, false, None).is_ok();
    let current = needs_animation_preview_repair(&op, &od, "f_glas125", None).unwrap();
    fs::write(od.join("preview_schema.txt"), "2").unwrap();
    let old = needs_animation_preview_repair(&op, &od, "f_glas125", None).unwrap();
    fs::write(od.join("player_override.flag"), "1").unwrap();
    let player = needs_animation_preview_repair(&op, &od, "f_glas125", None).unwrap();
    println!("official|{success}|{current}|{old}|{player}");
    let items = [
        BundleItem {
            id: 1800000000,
            serial: 800001,
            sex: 2,
            part: "hair".into(),
            name: "Custom".into(),
            yg_code: "yg_hair_0123456789abcdef0123456789abcdef".into(),
            cover_head: true,
            display_template: true,
            use_mask: true,
            motion_name: Some("walk".into()),
            animation_durations: Some(vec![100, 200]),
            auto_generated_action_poses: false,
            code: "f_hair800001".into(),
            workshop_yg_code: "yg_hair_0123456789abcdef0123456789abcdef".into(),
        },
        BundleItem {
            id: 1800000001,
            serial: 800002,
            sex: 1,
            part: "coat".into(),
            name: "New".into(),
            yg_code: "".into(),
            cover_head: false,
            display_template: false,
            use_mask: false,
            motion_name: None,
            animation_durations: None,
            auto_generated_action_poses: true,
            code: "m_coat800002".into(),
            workshop_yg_code: "yg_legacy_coat_800002".into(),
        },
    ];
    // Authority returns resolved YgCode for bundle manifests and raw underlying item for diy_garments.json separately. Current fixture uses valid explicit IDs for comparison.
    for i in &items {
        create_single_package(i, &f.join("costumes"), &t.join(format!("{}.zip", i.code))).unwrap();
    }
    export_bundle(&items, &f.join("costumes"), &t.join("bundle.zip")).unwrap();
}
