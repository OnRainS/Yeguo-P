use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_studio_asset_prep::{
    AnimationSource, TemplateEngine, animation_code, prepare, prepare_reference,
};
use yeguo_studio_format::template::ImportedTemplate;
struct NoAnimation;
impl AnimationSource for NoAnimation {
    fn try_create(
        &mut self,
        _: &Path,
        _: &Path,
        _: Option<&str>,
        _: &str,
        _: i32,
    ) -> io::Result<Option<ImportedTemplate>> {
        Err(io::Error::new(
            io::ErrorKind::Unsupported,
            "animation acquisition not connected",
        ))
    }
}
#[test]
fn physical_preparation_copies_and_classifies_without_writing_original() {
    let root = std::env::temp_dir().join(format!(
        "yeguo-studio-prep-{}",
        uuid::Uuid::new_v4().simple()
    ));
    fs::create_dir_all(&root).unwrap();
    let fixture = PathBuf::from(
        r"F:\Rust\YeGuoRustBuild\parallel\ase_studio\evidence-template-003\csharp\case-000",
    );
    let app = root.join("app");
    fs::create_dir_all(&app).unwrap();
    let workspace = root.join("work");
    let mut engine = TemplateEngine {
        app: &app,
        source_root: &fixture,
        actor: None,
        animation: NoAnimation,
    };
    let png = PathBuf::from(
        r"F:\Rust\YeGuoRustBuild\parallel\p_actor_preview\evidence\ActorBase\model_mhead.png",
    );
    let plain = prepare(&png, &workspace, Some("普通:图片."), None, 2, &mut engine).unwrap();
    assert!(!plain.is_template);
    assert_eq!(plain.path.file_name().unwrap(), "素材_普通_图片.png");
    assert_eq!(fs::read(&plain.path).unwrap(), fs::read(&png).unwrap());
    let pro: Value = serde_json::from_slice(
        &fs::read(plain.path.parent().unwrap().join("source.json")).unwrap(),
    )
    .unwrap();
    assert_eq!(pro["scope"], "source-image");
    assert_eq!(pro["originalUnchanged"], true);
    let reference = prepare_reference(&png, &workspace, 2).unwrap();
    assert!(!reference.is_template);
    assert!(reference.path.is_file());
    let ase = fixture.join("Tools/PicaTemplate/output/yeguo_wing_f_compact.ase");
    let copied_original = root.join("plain.ase");
    fs::copy(&ase, &copied_original).unwrap();
    let ordinary = prepare(&copied_original, &workspace, None, None, 1, &mut engine).unwrap();
    assert_eq!(
        fs::read(&ordinary.path).unwrap(),
        fs::read(&copied_original).unwrap()
    );
    assert!(!ordinary.is_template);
    let mapped_input = root.join("mapped.ase");
    fs::copy(&ase, &mapped_input).unwrap();
    let mut mapping: Value =
        serde_json::from_slice(&fs::read(ase.with_extension("yeguo.json")).unwrap()).unwrap();
    mapping["canvas"] = json!({"width":240,"height":250});
    mapping["sex"] = json!("f");
    fs::write(
        mapped_input.with_extension("yeguo.json"),
        mapping.to_string(),
    )
    .unwrap();
    let mapped = prepare(&mapped_input, &workspace, None, None, 1, &mut engine).unwrap();
    assert!(mapped.is_template);
    assert_eq!(mapped.part.as_deref(), Some("wing"));
    assert_eq!(mapped.sex, 2);
    let atlas = root.join("f_wing001_fixture.png");
    fs::copy(fixture.join("input.png"), &atlas).unwrap();
    let imported = prepare(&atlas, &workspace, None, None, 1, &mut engine).unwrap();
    assert!(imported.is_template);
    assert_eq!(imported.part.as_deref(), Some("wing"));
    assert_eq!(imported.sex, 2);
    let expected: Value =
        serde_json::from_slice(&fs::read(fixture.join("output.yeguo.json")).unwrap()).unwrap();
    let got: Value =
        serde_json::from_slice(&fs::read(imported.path.with_extension("yeguo.json")).unwrap())
            .unwrap();
    assert_eq!(got, expected, "actual prior C# template manifest");
    assert_eq!(
        animation_code(Path::new("C:/m_hair001/f_wing002.png")).as_deref(),
        Some("f_wing002")
    );
    let fail = prepare(&png, &workspace, None, Some("hair"), 2, &mut engine).unwrap_err();
    assert_eq!(fail.kind(), io::ErrorKind::Unsupported);
    let r = json!({"plain_source_bytes_unchanged":true,"reference_ase":true,"raw_ase_bytes_unchanged":true,"mapped_ase_copy":true,"classified_static_manifest_exact":true,"unsupported_animation_fails_closed":true});
    println!("{r}");
    fs::remove_dir_all(root).unwrap();
}

#[test]
fn actual_cached_animation_reuses_validated_assembly_and_timing() {
    let root = std::env::temp_dir().join(format!(
        "yeguo-studio-prep-{}",
        uuid::Uuid::new_v4().simple()
    ));
    fs::create_dir_all(&root).unwrap();
    let fixture = PathBuf::from(
        r"F:\Rust\YeGuoRustBuild\parallel\ase_studio\evidence-template-003\csharp\case-021",
    );
    let app = root.join("app");
    let source = root.join("f_wing123.png");
    fs::copy(fixture.join("input.png"), &source).unwrap();
    let animation = yeguo_studio_asset_prep::animation::LocalAnimation {
        roots: vec![fixture.clone()],
        app: &app,
        source_root: &fixture,
    };
    let mut engine = TemplateEngine {
        app: &app,
        source_root: &fixture,
        actor: None,
        animation,
    };
    let copy = prepare(
        &source,
        &root.join("work"),
        None,
        Some("wing"),
        2,
        &mut engine,
    )
    .unwrap();
    assert!(copy.is_template);
    let actual: Value =
        serde_json::from_slice(&fs::read(copy.path.with_extension("yeguo.json")).unwrap()).unwrap();
    let expected: Value =
        serde_json::from_slice(&fs::read(fixture.join("output.yeguo.json")).unwrap()).unwrap();
    for field in [
        "animationMotion",
        "animationSourceFrames",
        "animationDurations",
        "smallCharacterSource",
    ] {
        assert_eq!(actual[field], expected[field], "metadata {field}");
    }
    let a = fs::read(&copy.path).unwrap();
    let b = fs::read(fixture.join("output.ase")).unwrap();
    assert_eq!(&a[6..8], &b[6..8]);
    assert_eq!(&a[6..8], &3_u16.to_le_bytes());
    // PNG compression may differ: compare the actual reconstructed atlas pixels.
    let folder = copy.path.parent().unwrap().join("AnimationSource");
    for i in 0..3 {
        let name = format!("{i:03}.png");
        let a = yeguo_raster::decode_image(&fs::read(folder.join(&name)).unwrap()).unwrap();
        let b = yeguo_raster::decode_image(
            &fs::read(fixture.join("AnimationSource").join(&name)).unwrap(),
        )
        .unwrap();
        assert_eq!(a, b, "frame {i}");
    }
    let r = json!({"cached_animation_frames":3,"timing_exact":true,"atlas_pixels_exact":3*700*840,"frame_order":actual["animationSourceFrames"]});
    println!("{r}");
    fs::remove_dir_all(root).unwrap();
}
