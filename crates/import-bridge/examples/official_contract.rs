use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_import_bridge::{NoDiy, Ready, ResourceImport};
use yeguo_import_fs::{overrides::RestoreOutcome, paths::ResourcePaths};
fn emit(n: &str, v: Value) {
    println!("{n}|{v}")
}
fn copy_tree(source: &Path, dest: &Path) -> io::Result<()> {
    if !source.is_dir() {
        return Ok(());
    }
    fs::create_dir_all(dest)?;
    for e in fs::read_dir(source)? {
        let e = e?;
        let p = e.path();
        let target = dest.join(e.file_name());
        if p.is_dir() {
            copy_tree(&p, &target)?;
        } else {
            fs::copy(p, target)?;
        }
    }
    Ok(())
}
fn snap(root: &Path, paths: &ResourcePaths, phase: &str) -> io::Result<()> {
    let dir = root.join(format!("snap-{phase}"));
    fs::create_dir_all(&dir)?;
    copy_tree(&paths.costume_cache(), &dir.join("cache"))?;
    copy_tree(&paths.root.join("official_backups"), &dir.join("backups"))
}
fn read_json(p: &Path) -> io::Result<Value> {
    serde_json::from_slice(&fs::read(p)?).map_err(io::Error::other)
}
fn main() -> io::Result<()> {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    let user = root.join("user");
    let app = root.join("app");
    fs::create_dir_all(app.join("data"))?;
    fs::write(
        app.join("data/costume_names.json"),
        r#"{"10":"Official Hair","20":"Official Clot"}"#,
    )?;
    let paths = ResourcePaths::new(user.join("Resources"), user, root.join("source"), app);
    paths.ensure()?;
    let mut service = ResourceImport::new(paths.clone(), &root.join("temp"), Ready, NoDiy);
    let code = "f_clot002";
    emit(
        "pack_created",
        json!(
            service
                .pack
                .store
                .pack_directory(code, &root.join("pack-source"), false)?
        ),
    );
    let pack = service.pack.store.pack_path(code)?;
    let initial = fs::read(&pack)?;
    snap(&root, &paths, "before")?;
    let input = root.join("inputs");
    let files = [
        "01_f_hair001.png",
        "02_f_clot002.zip",
        "03_new.json",
        "04_preview.zip",
        "05_relabel.json",
        "06_unmapped.png",
    ]
    .map(|n| input.join(n));
    emit(
        "conflicts",
        json!(
            service
                .conflicts(&files)
                .into_iter()
                .map(|(c, _)| c)
                .collect::<Vec<_>>()
        ),
    );
    let result = service.import(&files, &[])?;
    emit(
        "import",
        json!({"imported":result.imported,"registered":result.registered,"failed":result.failed}),
    );
    emit("success_messages", json!(result.messages));
    emit("overrides", json!(service.overrides()?));
    emit(
        "index_import",
        read_json(&paths.data_file(Path::new("h5_costume_index.json"))?)?,
    );
    emit(
        "names_import",
        read_json(&paths.data_file(Path::new("costume_names.json"))?)?,
    );
    emit("pack_unchanged", json!(fs::read(&pack)? == initial));
    emit(
        "override_priority",
        json!(
            service.pack.store.read_entry(code, "catalog.png")?
                == Some(fs::read(
                    paths.costume_cache().join(code).join("catalog.png")
                )?)
        ),
    );
    snap(&root, &paths, "import")?;
    let bad = [
        "07_f_hair001_bad.png",
        "08_conflict.json",
        "09_f_clot002_bad.zip",
    ]
    .map(|n| input.join(n));
    let failed = service.import(&bad, &[])?;
    emit(
        "bad",
        json!({"imported":failed.imported,"registered":failed.registered,"failed":failed.failed}),
    );
    snap(&root, &paths, "after_fail")?;
    for c in ["f_hair001", "f_clot002", "f_wing003", "f_hats004"] {
        emit(
            &format!("restore_{c}"),
            json!(service.restore(c)? == RestoreOutcome::OfficialBackup),
        )
    }
    emit("overrides_after", json!(service.overrides()?));
    emit(
        "index_after",
        read_json(&paths.data_file(Path::new("h5_costume_index.json"))?)?,
    );
    emit(
        "names_after",
        read_json(&paths.data_file(Path::new("costume_names.json"))?)?,
    );
    emit(
        "pack_unchanged_after_restore",
        json!(fs::read(&pack)? == initial),
    );
    emit(
        "archive_count",
        json!(fs::read_dir(paths.root.join("removed_overrides"))?.count()),
    );
    snap(&root, &paths, "restore")?;
    Ok(())
}
