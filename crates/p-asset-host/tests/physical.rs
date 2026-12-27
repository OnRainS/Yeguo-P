use serde_json::{Value, json};
use std::{
    collections::HashMap,
    fs,
    path::{Path, PathBuf},
};
use yeguo_appearance::Outfit;
use yeguo_p_actor_preview::{Assets, Equipped, Frames, Meta, Preview, render};
use yeguo_p_asset_host::Host;
use yeguo_resource_pack::{PackStore, address::costume_uri};
const PARTS: [&str; 10] = [
    "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing",
];
fn int(v: &Value) -> i32 {
    v.as_i64().unwrap() as i32
}
fn strp(p: &Path) -> String {
    p.to_string_lossy().into_owned()
}
fn copy_tree(src: &Path, dst: &Path) {
    fs::create_dir_all(dst).unwrap();
    for e in fs::read_dir(src).unwrap() {
        let e = e.unwrap();
        if e.path().is_dir() {
            copy_tree(&e.path(), &dst.join(e.file_name()))
        } else {
            fs::copy(e.path(), dst.join(e.file_name())).unwrap();
        }
    }
}
#[test]
fn actual_pack_matches_loose_and_csharp_oracle() {
    let fixture = PathBuf::from(r"F:\Rust\YeGuoRustBuild\parallel\p_actor_preview\evidence");
    let base = std::env::temp_dir().join(format!(
        "yeguo-p-asset-fixture-{}-{}",
        std::process::id(),
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap()
            .as_nanos()
    ));
    fs::create_dir_all(&base).unwrap();
    let app = base.join("app");
    let original = app.clone();
    let custom = base.join("custom");
    let draft = base.join("draft");
    for g in [
        "ActorBase",
        "ActorDirections",
        "FaceLooks",
        "FaceLooksDirectional",
    ] {
        copy_tree(&fixture.join(g), &app.join("Assets").join(g));
    }
    copy_tree(&fixture.join("custom"), &custom);
    copy_tree(&fixture.join("draft"), &draft);
    let loose_store = PackStore::new(base.join("loose"), base.join("loose-tmp"));
    let pack_store = PackStore::new(base.join("pack"), base.join("pack-tmp"));
    for p in PARTS {
        let code = format!("m_{p}001");
        let src = fixture.join("costumes").join(&code);
        let loose = loose_store.costume_cache().join(&code);
        copy_tree(&src, &loose);
        fs::copy(loose.join("body.png"), loose.join("catalog.png")).unwrap();
        let full = base.join("packing").join(&code);
        copy_tree(&loose, &full);
        assert!(pack_store.pack_directory(&code, &full, true).unwrap());
        assert!(!full.exists());
    }
    let mut loose = Host::new(
        loose_store,
        original.clone(),
        app.clone(),
        None,
        custom.clone(),
    );
    let mut packed = Host::new(pack_store, original, app, None, custom);
    let cases: Vec<Value> =
        serde_json::from_slice(&fs::read(fixture.join("cases.json")).unwrap()).unwrap();
    let mut pixels = 0;
    let mut packed_bad = 0;
    let mut loose_bad = 0;
    let mut between_bad = 0;
    let mut thumb_count = 0;
    let mut baked_count = 0;
    let mut baked_bad = 0;
    for c in &cases {
        let n = int(&c["n"]);
        let outfit = Outfit {
            sex: int(&c["sex"]),
            face: int(&c["face"]),
            slots: std::array::from_fn(|i| int(&c["slots"][i])),
            variants: std::array::from_fn(|i| int(&c["variants"][i])),
        };
        let eq = std::array::from_fn(|i| {
            (outfit.slots[i] > 0).then(|| Equipped {
                id: i as i32 + 1,
                sex: 1,
                serial: 1,
                path: costume_uri(&format!("m_{}001", PARTS[i]), "catalog.png"),
                virtual_asset: true,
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
        let draft_path = draft.join("catalog.png");
        let draft_path = strp(&draft_path);
        let di = int(&c["draft"]);
        let mut view = Preview {
            outfit: &outfit,
            equipped: &eq,
            official: &official,
            diy: &HashMap::new(),
            motion: &HashMap::new(),
            draft: (di >= 0).then_some((di as usize, draft_path.as_str())),
            posed: c["posed"].as_bool().unwrap(),
            baked: false,
            direction: int(&c["dir"]),
            elapsed: c["elapsed"].as_i64().unwrap(),
        };
        let small = c["small"].as_bool().unwrap();
        if !small {
            view.baked = true;
            let no_materialized = !packed.store.materialized_root.exists();
            let plan = view.large(&mut packed, &mut Frames::default());
            let baked = render(&plan, &mut packed, false);
            if no_materialized {
                assert!(
                    !packed.store.materialized_root.exists(),
                    "baked preview materialized full pack"
                );
            }
            let oracle = image::open(fixture.join("expected").join(format!("{n}.png")))
                .unwrap()
                .into_rgba8();
            baked_count += 1;
            if baked != oracle {
                baked_bad += 1;
            }
            view.baked = false;
        }
        let lp = if small {
            view.small(&mut loose, &mut Frames::default())
        } else {
            view.large(&mut loose, &mut Frames::default())
        };
        let pp = if small {
            view.small(&mut packed, &mut Frames::default())
        } else {
            view.large(&mut packed, &mut Frames::default())
        };
        let l = render(&lp, &mut loose, small);
        let p = render(&pp, &mut packed, small);
        let original = image::open(fixture.join("expected").join(format!("{n}.png")))
            .unwrap()
            .into_rgba8();
        pixels += u64::from(l.width()) * u64::from(l.height());
        if l != original {
            loose_bad += 1;
        }
        if p != original {
            packed_bad += 1;
        }
        if p != l {
            between_bad += 1;
        }
    }
    for part in PARTS {
        let code = format!("m_{part}001");
        let uri = costume_uri(&code, "catalog.png");
        for mask in [false, true] {
            let l =
                yeguo_catalog_face::catalog::build(&loose.thumbnail(&uri), part, 1, 80, 80, mask)
                    .unwrap();
            let p =
                yeguo_catalog_face::catalog::build(&packed.thumbnail(&uri), part, 1, 80, 80, mask)
                    .unwrap();
            assert_eq!(l, p, "thumbnail {part}");
            thumb_count += 1;
        }
    }
    assert_eq!(packed.store.packed_codes().unwrap().len(), 10);
    let packed_codes = packed.store.packed_codes().unwrap();
    let mut index = vec![];
    for (i, p) in PARTS.iter().enumerate() {
        index.push(json!({"type":i+1,"serial":1,"sex":1,"part":p,"name":p}));
    }
    index.push(json!({"type":100,"serial":2,"sex":1,"part":"clot","name":"missing downloadable"}));
    index.push(json!({"type":101,"serial":3,"sex":1,"part":"clot","name":"missing unavailable"}));
    fs::create_dir_all(packed.store.data()).unwrap();
    fs::write(
        packed.store.data().join("h5_costume_index.json"),
        json!({"items":index}).to_string(),
    )
    .unwrap();
    let rec=yeguo_resource_manifest_core::CostumeRecord{code:"m_clot002".into(),part:"clot".into(),url:"https://web.picatown.com/release/res/actorCostume/boy/0123456789abcdef0123456789abcdef_m_clot002.zip".into(),hash:"0123456789abcdef0123456789abcdef".into(),use_mask:false};
    let snapshot = yeguo_resource_manifest_core::Snapshot::restore(
        "resource_list_fixture.txt".into(),
        638900000000000000,
        vec![rec],
    )
    .unwrap();
    let manifest = packed.store.data().join("snapshot.json");
    yeguo_resource_manifest_json::save_cache(&manifest, &snapshot).unwrap();
    packed.load_verified(&manifest);
    let catalog = yeguo_p_catalog::official(&packed);
    assert_eq!(catalog.len(), 12);
    assert!(
        catalog
            .iter()
            .take(10)
            .all(|g| !g.unavailable && !g.unverified)
    );
    assert!(!catalog[10].unavailable && !catalog[10].unverified);
    assert!(catalog[11].unavailable && !catalog[11].unverified);
    let uri = costume_uri("m_hair001", "head_front.png");
    let before = packed.image(&uri).unwrap();
    let over = packed.store.costume_cache().join("m_hair001");
    fs::create_dir_all(&over).unwrap();
    fs::write(over.join("player_override.flag"), "1").unwrap();
    fs::copy(
        fixture.join("costumes/m_hair001/head_back.png"),
        over.join("head_front.png"),
    )
    .unwrap();
    packed.clear_images();
    let after = packed.image(&uri).unwrap();
    assert_ne!(before, after);
    assert!(!packed.packed_catalog("m_hair001"));
    assert!(!packed.exists(&costume_uri("m_hair001", "head_back.png")));
    let result = json!({"cases":cases.len(),"pixels_per_mode":pixels,"loose_vs_original_mismatch":loose_bad,"packed_vs_original_mismatch":packed_bad,"packed_vs_loose_mismatch":between_bad,"thumbnails":thumb_count,"baked_count":baked_count,"baked_mismatch":baked_bad,"packed_codes":packed_codes,"catalog_rows":catalog.len(),"override_masked_old_pack":true});
    println!("{result}");
    assert_eq!(
        (loose_bad, packed_bad, between_bad, baked_bad),
        (0, 0, 0, 0)
    );
    drop(loose);
    drop(packed);
    fs::remove_dir_all(base).unwrap();
}
