use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_import_fs::{
    core::RegistryRecord,
    import::{self, BundleResult, Manifest, Processor},
    overrides::{self, PackPort},
    paths::ResourcePaths,
};
struct NoPack;
impl PackPort for NoPack {
    fn await_migration(&mut self) -> io::Result<()> {
        Ok(())
    }
    fn packed(&self, _: &str) -> bool {
        false
    }
    fn contains(&self, _: &str, _: &str) -> bool {
        false
    }
    fn materialized_directory(&mut self, _: &str) -> io::Result<PathBuf> {
        unreachable!()
    }
}
struct FailProcessor;
impl Processor for FailProcessor {
    fn image(&mut self, _: &Path, _: &str, _: &str, out: &Path, _: bool) -> io::Result<()> {
        fs::write(out.join("catalog.png"), "partial")?;
        Err(io::Error::other("simulated codec failure"))
    }
    fn zip(&mut self, _: &Path, _: &str, _: &str, _: &Path, _: bool) -> io::Result<()> {
        unreachable!()
    }
    fn diy_h5(
        &mut self,
        _: &Path,
        _: &Manifest,
        _: &ResourcePaths,
        _: &[RegistryRecord],
    ) -> io::Result<String> {
        unreachable!()
    }
    fn diy_bundle(
        &mut self,
        _: &Path,
        _: &ResourcePaths,
        _: &[RegistryRecord],
    ) -> io::Result<BundleResult> {
        unreachable!()
    }
}
fn fixture() -> (PathBuf, ResourcePaths) {
    let root =
        std::env::temp_dir().join(format!("yeguo-import-negative-{}", Uuid::new_v4().simple()));
    fs::create_dir_all(&root).unwrap();
    let p = ResourcePaths::new(
        root.join("res"),
        root.join("runtime"),
        root.join("source"),
        root.join("app"),
    );
    p.ensure().unwrap();
    fs::write(p.data().join("h5_costume_index.json"),r#"{"count":1,"items":[{"type":10,"part":"hair","sex":2,"serial":1,"logical":"official","url":""}]}"#).unwrap();
    fs::write(p.data().join("costume_names.json"), r#"{"10":"name"}"#).unwrap();
    let original = p.costume_cache().join("f_hair001");
    fs::create_dir_all(&original).unwrap();
    fs::write(original.join("catalog.png"), "official").unwrap();
    (root, p)
}
#[test]
fn codec_failure_preserves_existing_official_and_backup() {
    let (root, p) = fixture();
    let input = root.join("f_hair001.png");
    fs::write(&input, "synthetic").unwrap();
    let result = import::import_files(&p, &mut NoPack, &mut FailProcessor, &[input], &[]).unwrap();
    assert_eq!((result.imported, result.failed), (0, 1));
    let target = p.costume_cache().join("f_hair001");
    assert_eq!(
        fs::read_to_string(target.join("catalog.png")).unwrap(),
        "official"
    );
    assert!(!target.join("player_override.flag").exists());
    assert_eq!(
        fs::read_to_string(p.root.join("official_backups/f_hair001/catalog.png")).unwrap(),
        "official"
    );
    assert_eq!(fs::read_dir(p.costume_cache()).unwrap().count(), 1);
}
#[test]
fn malformed_registration_and_external_manifest_fail_before_codec() {
    let (root, p) = fixture();
    let input = root.join("input");
    fs::create_dir(&input).unwrap();
    fs::write(root.join("outside.png"), "private synthetic sentinel").unwrap();
    let ext = input.join("outside.json");
    fs::write(
        &ext,
        r#"{"image":"../outside.png","code":"f_hair001","part":"hair"}"#,
    )
    .unwrap();
    fs::write(input.join("x.png"), "x").unwrap();
    let bad = input.join("bad.json");
    fs::write(
        &bad,
        r#"{"image":"x.png","code":"f_hair001","part":"hair","type":"invalid"}"#,
    )
    .unwrap();
    let result =
        import::import_files(&p, &mut NoPack, &mut FailProcessor, &[ext, bad], &[]).unwrap();
    assert_eq!(result.failed, 2);
    assert!(!p.root.join("official_backups/f_hair001").exists());
    assert_eq!(
        fs::read_to_string(root.join("outside.png")).unwrap(),
        "private synthetic sentinel"
    );
}
#[test]
fn corrupt_names_restore_rolls_back_override() {
    let (_root, p) = fixture();
    overrides::prepare(&p, &mut NoPack, "f_hair001").unwrap();
    let target = p.costume_cache().join("f_hair001");
    fs::write(target.join("catalog.png"), "player").unwrap();
    fs::write(target.join("player_override.flag"), "1").unwrap();
    let index = fs::read(p.data().join("h5_costume_index.json")).unwrap();
    fs::write(p.data().join("costume_names.json"), "{").unwrap();
    assert!(overrides::restore(&p, "f_hair001").is_err());
    assert_eq!(
        fs::read_to_string(target.join("catalog.png")).unwrap(),
        "player"
    );
    assert!(target.join("player_override.flag").exists());
    assert_eq!(
        index,
        fs::read(p.data().join("h5_costume_index.json")).unwrap()
    );
    assert_eq!(
        fs::read_to_string(p.root.join("official_backups/f_hair001/catalog.png")).unwrap(),
        "official"
    );
}
#[test]
fn oversized_selected_file_rejected_before_copy() {
    let (root, p) = fixture();
    let input = root.join("f_hair001.png");
    let f = fs::File::create(&input).unwrap();
    f.set_len(64 * 1024 * 1024 + 1).unwrap();
    drop(f);
    let result = import::import_files(
        &p,
        &mut NoPack,
        &mut FailProcessor,
        std::slice::from_ref(&input),
        &[],
    )
    .unwrap();
    assert_eq!(result.failed, 1);
    assert_eq!(fs::read_dir(p.imported()).unwrap().count(), 0);
    fs::remove_file(input).unwrap();
}
