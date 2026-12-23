use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_import_fs::{
    core::{self, Registration, RegistryRecord},
    import::{self, BundleResult, Manifest, Processor},
    overrides::{self, PackPort},
    paths::{self, ResourcePaths, StartupHooks},
};
use yeguo_storage_fs::core::{Layout, Preferences};
fn emit(name: &str, value: Value) {
    println!("{name}|{value}")
}
struct Pack(PathBuf);
impl PackPort for Pack {
    fn await_migration(&mut self) -> io::Result<()> {
        Ok(())
    }
    fn packed(&self, c: &str) -> bool {
        self.0.join(c).is_dir()
    }
    fn materialized_directory(&mut self, c: &str) -> io::Result<PathBuf> {
        Ok(self.0.join(c))
    }
    fn contains(&self, c: &str, f: &str) -> bool {
        self.0.join(c).join(f).is_file()
    }
}
struct Fake;
impl Processor for Fake {
    fn image(
        &mut self,
        _: &Path,
        code: &str,
        part: &str,
        out: &Path,
        mask: bool,
    ) -> io::Result<()> {
        fs::create_dir_all(out)?;
        fs::write(
            out.join("catalog.png"),
            format!("image:{code}:{part}:{mask}"),
        )
    }
    fn zip(&mut self, _: &Path, code: &str, part: &str, out: &Path, mask: bool) -> io::Result<()> {
        fs::create_dir_all(out)?;
        fs::write(out.join("catalog.png"), format!("zip:{code}:{part}:{mask}"))
    }
    fn diy_h5(
        &mut self,
        _: &Path,
        _: &Manifest,
        _: &ResourcePaths,
        _: &[RegistryRecord],
    ) -> io::Result<String> {
        Ok("test".into())
    }
    fn diy_bundle(
        &mut self,
        _: &Path,
        _: &ResourcePaths,
        _: &[RegistryRecord],
    ) -> io::Result<BundleResult> {
        Ok(BundleResult {
            imported: 2,
            skipped: 1,
            scanned: 3,
            messages: vec![],
        })
    }
}
struct Hooks;
impl StartupHooks for Hooks {
    fn clean_official_archives(&mut self, _: &ResourcePaths) -> io::Result<bool> {
        Ok(false)
    }
    fn start_background_pack_migration(&mut self, _: &ResourcePaths) {}
}
fn read_json(p: &Path) -> io::Result<Value> {
    serde_json::from_slice(&fs::read(p)?).map_err(io::Error::other)
}
fn main() -> io::Result<()> {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    let user = root.join("user");
    let source = root.join("source");
    let app = root.join("app");
    fs::create_dir_all(app.join("data"))?;
    fs::write(
        app.join("data/costume_names.json"),
        r#"{"10":"Official Hair"}"#,
    )?;
    let resource = ResourcePaths::new(
        user.join("Resources"),
        user.clone(),
        paths::resolve_source_root(&app, Some(&source))?,
        app,
    );
    let layout = Layout::new(user.clone());
    let native = paths::initialize_portable(
        &resource,
        &layout,
        &resource.app,
        &Preferences::default(),
        true,
        &mut Hooks,
    )?;
    emit(
        "initialize",
        json!({"marker":layout.migration_marker().is_file(),"native":native.join("portable-editor-v1.ok").is_file(),"root":resource.root.is_dir(),"sessions":resource.sessions().is_dir()}),
    );
    emit("source", json!(resource.source == source));
    emit(
        "asset_local",
        json!(
            resource.asset_path(Path::new("local.txt"))? == resource.root.join("Assets/local.txt")
        ),
    );
    emit(
        "asset_packaged",
        json!(
            resource.asset_path(Path::new("packaged.txt"))? == source.join("Assets/packaged.txt")
        ),
    );
    emit(
        "asset_missing",
        json!(
            resource.asset_path(Path::new("missing.txt"))?
                == resource.root.join("Assets/missing.txt")
        ),
    );
    for code in [
        "f_hair001",
        "M_CLOT123",
        "u_wing999",
        "f_hair01",
        "f_ying001",
        "x_hair001",
        "../f_hair001",
        "",
    ] {
        emit(&format!("valid_{code}"), json!(core::valid_code(code)))
    }
    for (name, code, part, id, sex, serial) in [
        ("unregistered", "f_hair001", "hair", None, None, None),
        ("wrongpart", "f_hair001", "clot", None, None, None),
        ("same", "f_hair001", "hair", Some(10), Some(2), Some(1)),
        ("partial", "f_hair001", "hair", Some(10), None, None),
        (
            "conflict_code",
            "f_hair001",
            "hair",
            Some(11),
            Some(2),
            Some(1),
        ),
        (
            "conflict_id",
            "f_clot002",
            "clot",
            Some(10),
            Some(2),
            Some(2),
        ),
        ("valid", "f_clot002", "clot", Some(20), Some(2), Some(2)),
        ("negative", "f_clot002", "clot", Some(-1), Some(2), Some(2)),
        ("wrongsex", "f_clot002", "clot", Some(20), Some(1), Some(2)),
    ] {
        emit(
            &format!("registration_{name}"),
            json!(
                overrides::validate_registration(
                    &resource,
                    code,
                    part,
                    Registration { id, sex, serial }
                )
                .is_ok()
            ),
        );
    }
    let mut pack = Pack(resource.root.join("packed"));
    overrides::prepare(&resource, &mut pack, "f_hair001")?;
    overrides::prepare(&resource, &mut pack, "f_mask005")?;
    let backups = resource.root.join("official_backups");
    emit(
        "backup_loose",
        json!(fs::read_to_string(backups.join("f_hair001/catalog.png"))?),
    );
    emit(
        "backup_pack",
        json!({"catalog":fs::read_to_string(backups.join("f_mask005/catalog.png"))?,"marker":backups.join("f_mask005/.pack-materialized").is_file()}),
    );
    let mut files: Vec<_> = fs::read_dir(root.join("inputs"))?
        .filter_map(Result::ok)
        .map(|e| e.path())
        .filter(|p| p.file_name().is_some_and(|n| n != "plain-ref.png"))
        .collect();
    files.sort();
    emit(
        "conflicts",
        json!(
            import::preview_conflicts(&resource, &pack, &files)
                .into_iter()
                .map(|(c, _)| c)
                .collect::<Vec<_>>()
        ),
    );
    let result = import::import_files(&resource, &mut pack, &mut Fake, &files, &[])?;
    emit(
        "import_counts",
        json!({"imported":result.imported,"registered":result.registered,"failed":result.failed}),
    );
    emit("messages", json!(result.messages));
    emit("overrides", json!(overrides::list(&resource)?));
    for code in ["f_hair001", "f_clot002", "f_wing003", "f_pant004"] {
        emit(
            &format!("catalog_{code}"),
            json!(fs::read_to_string(resource.costume_cache().join(code).join("catalog.png")).ok()),
        );
    }
    emit(
        "index_import",
        read_json(&resource.data_file(Path::new(overrides::INDEX))?)?,
    );
    emit(
        "names_import",
        read_json(&resource.data_file(Path::new(overrides::NAMES))?)?,
    );
    overrides::restore(&resource, "f_hair001")?;
    overrides::restore(&resource, "f_clot002")?;
    emit(
        "restore_hair",
        json!(fs::read_to_string(
            resource.costume_cache().join("f_hair001/catalog.png")
        )?),
    );
    emit(
        "restore_clot",
        json!(!resource.costume_cache().join("f_clot002").is_dir()),
    );
    emit("overrides_after", json!(overrides::list(&resource)?));
    emit(
        "index_after",
        read_json(&resource.data_file(Path::new(overrides::INDEX))?)?,
    );
    emit(
        "names_after",
        read_json(&resource.data_file(Path::new(overrides::NAMES))?)?,
    );
    let legacy = root.join("legacy");
    let seed = root.join("seed");
    paths::seed_portable(&seed, &legacy)?;
    emit("seed", json!(fs::read_to_string(seed.join("nested/x"))?));
    let restored = root.join("restored");
    fs::create_dir_all(&restored)?;
    emit(
        "restore_missing",
        json!(paths::try_restore_costume(&legacy, &restored, "f_hair001")),
    );
    fs::write(restored.join("f_hair001/catalog.png"), "local")?;
    emit(
        "restore_no_overwrite",
        json!(
            paths::try_restore_costume(&legacy, &restored, "f_hair001")
                && fs::read_to_string(restored.join("f_hair001/catalog.png"))? == "local"
        ),
    );
    let sessions = root.join("session-test");
    emit(
        "session_cleanup",
        json!(paths::cleanup_sessions(&sessions, |pid| pid == 2)),
    );
    let mut remain: Vec<_> = fs::read_dir(sessions)?
        .filter_map(Result::ok)
        .map(|e| e.file_name().to_string_lossy().into_owned())
        .collect();
    remain.sort();
    emit("session_remaining", json!(remain));
    Ok(())
}
