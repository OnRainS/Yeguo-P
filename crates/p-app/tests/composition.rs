use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_app_bootstrap::{Context, Host, Request, prepare};
use yeguo_appearance::Outfit;
use yeguo_import_bridge::Ready;
use yeguo_import_fs::paths::{ResourcePaths, StartupHooks};
use yeguo_p_app::PApp;
use yeguo_resource_pack::PackStore;
use yeguo_text_icu::IcuText;
const PARTS: [&str; 10] = [
    "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing",
];
const NOW: i64 = 638900000000000000;
fn copy_tree(a: &Path, b: &Path) {
    fs::create_dir_all(b).unwrap();
    for e in fs::read_dir(a).unwrap() {
        let e = e.unwrap();
        if e.path().is_dir() {
            copy_tree(&e.path(), &b.join(e.file_name()))
        } else {
            fs::copy(e.path(), b.join(e.file_name())).unwrap();
        }
    }
}
#[derive(Default)]
struct H {
    events: Vec<&'static str>,
}
impl Host for H {
    fn progress(&mut self, _: u32, _: &'static str) {}
    fn start_logging(&mut self) {
        self.events.push("logging");
    }
    fn scratch_ready(&mut self, _: &Path) -> io::Result<()> {
        self.events.push("scratch");
        Ok(())
    }
    fn run(&mut self, _: &Context) -> io::Result<()> {
        panic!("UI must not start")
    }
    fn apply_update_after_exit(&mut self) -> io::Result<()> {
        panic!("no production update")
    }
    fn complete(&mut self) {}
}
#[derive(Default)]
struct Hooks {
    started: bool,
}
impl StartupHooks for Hooks {
    fn clean_official_archives(&mut self, _: &ResourcePaths) -> io::Result<bool> {
        Ok(false)
    }
    fn start_background_pack_migration(&mut self, _: &ResourcePaths) {
        self.started = true;
    }
}
fn int(v: &Value) -> i32 {
    v.as_i64().unwrap() as i32
}
#[test]
fn p_headless_lifecycle_catalog_actor_wardrobe_import() {
    let fixture = PathBuf::from(r"F:\Rust\YeGuoRustBuild\parallel\p_actor_preview\evidence");
    let import_fixture =
        PathBuf::from(r"F:\Rust\YeGuoRustBuild\parallel\resource_import_bridge\evidence");
    let root = std::env::temp_dir().join(format!("yeguo-papp-{}", uuid::Uuid::new_v4().simple()));
    let app_root = root.join("app");
    fs::create_dir_all(&app_root).unwrap();
    for g in [
        "ActorBase",
        "ActorDirections",
        "FaceLooks",
        "FaceLooksDirectional",
    ] {
        copy_tree(&fixture.join(g), &app_root.join("Assets").join(g));
    }
    let cases: Vec<Value> =
        serde_json::from_slice(&fs::read(fixture.join("cases.json")).unwrap()).unwrap();
    let c = cases
        .iter()
        .find(|c| {
            int(&c["draft"]) < 0
                && int(&c["face"]) < 100000
                && (int(&c["slots"][0]) == 0 || [2, 3, 4].iter().all(|&i| int(&c["slots"][i]) == 0))
        })
        .unwrap();
    let n = int(&c["n"]);
    let index: Vec<_> = PARTS
        .iter()
        .enumerate()
        .map(|(i, p)| json!({"type":i+1,"serial":1,"sex":1,"part":p,"name":format!("部件{i}")}))
        .collect();
    fs::create_dir_all(app_root.join("data")).unwrap();
    fs::write(
        app_root.join("data/h5_costume_index.json"),
        json!({"items":index}).to_string(),
    )
    .unwrap();
    let metadata: serde_json::Map<String, Value> = PARTS
        .iter()
        .enumerate()
        .map(|(i, p)| (format!("m_{p}001"), c["meta"][i].clone()))
        .collect();
    fs::write(
        app_root.join("data/costume_render_meta.json"),
        Value::Object(metadata).to_string(),
    )
    .unwrap();
    let (mut host, mut hooks) = (H::default(), Hooks::default());
    let ctx = prepare(
        Request {
            app: &app_root,
            asset_override: None,
            other_instances_running: false,
        },
        &mut host,
        &mut hooks,
    )
    .unwrap();
    assert_eq!(host.events, ["scratch", "logging"]);
    assert!(hooks.started);
    let store = PackStore::new(&ctx.paths.root, ctx.paths.temp());
    for p in PARTS {
        let code = format!("m_{p}001");
        let src = root.join("packing").join(&code);
        copy_tree(&fixture.join("costumes").join(&code), &src);
        fs::copy(src.join("body.png"), src.join("catalog.png")).unwrap();
        assert!(store.pack_directory(&code, &src, true).unwrap());
    }
    let text = IcuText::new("zh-CN").unwrap();
    let mut model = PApp::open(ctx.clone(), Ready, text, NOW).unwrap();
    assert_eq!(model.catalog().len(), 10);
    assert!(
        model
            .catalog()
            .iter()
            .all(|g| !g.unavailable && !g.unverified)
    );
    let state = Outfit {
        sex: int(&c["sex"]),
        face: int(&c["face"]),
        slots: std::array::from_fn(|i| int(&c["slots"][i])),
        variants: std::array::from_fn(|i| int(&c["variants"][i])),
    };
    model.set_outfit(state.clone()).unwrap();
    let img = model.preview(
        c["small"].as_bool().unwrap(),
        int(&c["dir"]),
        c["elapsed"].as_i64().unwrap(),
    );
    let oracle = yeguo_raster::decode_raw(
        &fs::read(fixture.join("expected").join(format!("{n}.png"))).unwrap(),
        yeguo_raster::DecodeLimits::RESOURCE,
    )
    .unwrap();
    assert_eq!(img, oracle, "full PApp preview vs original C# fixture {n}");
    let thumbnail = model.catalog_thumbnail(2, 80, 80).unwrap();
    assert_eq!(thumbnail.dimensions(), (80, 80));
    assert!(model.toggle_favorite(2).unwrap());
    assert!(model.favorites().contains(&2));
    let f = yeguo_catalog::Filter {
        favorite_ids: model.favorites(),
        favorites_only: true,
        part: None,
        search: None,
        sex: yeguo_catalog::SexFilter::All,
        order: yeguo_catalog::SortOrder::IdAscending,
    };
    assert_eq!(model.filter(&f).len(), 1);
    let entry = model.save_wardrobe("搭配一").unwrap();
    assert_eq!(entry.outfit, state);
    assert!(model.save_wardrobe("搭配一").is_err());
    assert_eq!(
        model
            .save_wardrobe_with_overwrite("搭配一", true)
            .unwrap()
            .outfit,
        state
    );
    assert_eq!(model.wardrobe_list().unwrap().len(), 1);
    assert!(model.wear(1).unwrap());
    assert!(model.current().slots[2..=4].iter().all(|&n| n == 0));
    assert!(model.undo());
    assert_eq!(model.current(), &state);
    assert!(model.redo());
    model.apply_wardrobe(&entry).unwrap();
    assert_eq!(model.current(), &state);
    let wardrobe_image = model.wardrobe_preview(&state);
    drop(model);
    // Reopen same managed data: favorites and wardrobe persist, while the preview is regenerated.
    let mut model = PApp::open(ctx.clone(), Ready, IcuText::new("zh-CN").unwrap(), NOW).unwrap();
    assert!(model.favorites().contains(&2));
    let entries = model.wardrobe_list().unwrap();
    assert_eq!(entries.len(), 1);
    model.apply_wardrobe(&entries[0]).unwrap();
    let restored = model.current().clone();
    assert_eq!(model.wardrobe_preview(&restored), wardrobe_image);
    // Real DIY H5 import using accepted prior synthetic package, not a mock processor.
    let input = root.join("direct.zip");
    fs::copy(
        import_fixture.join("diy-01e9edd7/rust/inputs/direct.zip"),
        &input,
    )
    .unwrap();
    let result = model.import(&[input], &[], NOW).unwrap();
    assert_eq!(result.registered, 1, "{:?}", result.messages);
    assert_eq!(model.catalog().len(), 11);
    let new = model
        .catalog()
        .iter()
        .find(|g| g.id >= 1_800_000_000)
        .unwrap()
        .clone();
    assert!(Path::new(&new.path).is_file());
    assert!(model.wear(new.id).unwrap());
    assert_eq!(
        model
            .catalog_thumbnail(new.id, 80, 80)
            .unwrap()
            .dimensions(),
        (80, 80)
    );
    let diy_preview = model.preview(false, 5, 0);
    assert_eq!(diy_preview.dimensions(), (100, 150));
    assert_ne!(diy_preview, wardrobe_image);
    assert!(
        ctx.paths
            .data()
            .join("yg_workshop_resources.json")
            .is_file()
    );
    // Real resource override import updates existing packed costume and cached preview.
    let garment = model.catalog().iter().find(|g| g.id == 2).unwrap().clone();
    let mut out = Outfit::default();
    out.slots[1] = garment.serial;
    out.variants[1] = garment.sex;
    model.set_outfit(out.clone()).unwrap();
    let old = model.wardrobe_preview(&out);
    let replacement = root.join("m_hair001.png");
    fs::copy(
        import_fixture.join("run-56c9ec63/rust/inputs/01_f_hair001.png"),
        &replacement,
    )
    .unwrap();
    let r = model.import(&[replacement], &[], NOW).unwrap();
    assert_eq!(r.imported, 1, "{:?}", r.messages);
    assert_eq!(r.registered, 0);
    assert!(store.override_exists("m_hair001"));
    let changed = model.wardrobe_preview(&out);
    assert_ne!(changed, old, "cached wardrobe was not invalidated");
    let r = json!({"bootstrap":true,"packed_catalog_rows":10,"oracle_case":n,"pixels":u64::from(img.width())*u64::from(img.height()),"favorites_restart":true,"wardrobe_restart":true,"diy_registered":result.registered,"diy_catalog_rows":11,"override_imported":r.imported,"override_new_registration":r.registered,"wardrobe_cache_changed":true});
    println!("{r}");
    drop(model);
    drop(store);
    fs::remove_dir_all(root).unwrap();
}
