use std::{
    fs, io,
    path::PathBuf,
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
    },
    thread,
    time::Duration,
};
use uuid::Uuid;
use yeguo_import_bridge::{BackgroundMigration, NoDiy, Ready, ResourceImport};
use yeguo_import_fs::paths::ResourcePaths;
use yeguo_storage_fs::managed::{self, OfficialArchivePort};
fn fixture() -> (PathBuf, ResourcePaths) {
    let root = std::env::temp_dir().join(format!("yeguo-bridge-test-{}", Uuid::new_v4().simple()));
    fs::create_dir_all(&root).unwrap();
    let user = root.join("user");
    let paths = ResourcePaths::new(
        user.join("Resources"),
        user,
        root.join("source"),
        root.join("app"),
    );
    paths.ensure().unwrap();
    (root, paths)
}
#[test]
fn all_import_routes_await_background_migration() {
    let (root, paths) = fixture();
    let flag = Arc::new(AtomicBool::new(false));
    let moved = flag.clone();
    let task = thread::spawn(move || {
        thread::sleep(Duration::from_millis(35));
        moved.store(true, Ordering::Release);
        Ok(0)
    });
    let mut service = ResourceImport::new(
        paths.clone(),
        &root.join("temp"),
        BackgroundMigration::new(task),
        NoDiy,
    );
    let input = root.join("unknown.png");
    fs::write(&input, b"unmapped synthetic image").unwrap();
    let result = service.import(&[input], &[]).unwrap();
    assert!(flag.load(Ordering::Acquire));
    assert_eq!(result.imported, 1);
}
#[test]
fn failed_migration_fence_remains_closed() {
    let (root, paths) = fixture();
    let task = thread::spawn(|| Err(io::Error::other("synthetic migration failure")));
    let mut service = ResourceImport::new(
        paths.clone(),
        &root.join("temp"),
        BackgroundMigration::new(task),
        NoDiy,
    );
    let input = root.join("unknown.png");
    fs::write(&input, b"synthetic").unwrap();
    assert!(service.import(std::slice::from_ref(&input), &[]).is_err());
    assert!(service.import(&[input], &[]).is_err());
    assert_eq!(fs::read_dir(paths.imported()).unwrap().count(), 0);
}
#[test]
fn packed_archive_removal_respects_identity_digest_and_override() {
    let (root, paths) = fixture();
    let mut service = ResourceImport::new(paths.clone(), &root.join("temp"), Ready, NoDiy);
    let source = root.join("pack-source");
    fs::create_dir_all(&source).unwrap();
    fs::write(source.join("catalog.png"), "catalog").unwrap();
    fs::write(source.join("asset.zip"), "archive").unwrap();
    let digest = managed::md5_file(&source.join("asset.zip")).unwrap();
    for code in ["f_hair901", "f_hair902"] {
        assert!(
            service
                .pack
                .store
                .pack_directory(code, &source, false)
                .unwrap()
        )
    }
    assert!(
        !service
            .pack
            .remove_packed_archive("f_hair901", "00000000000000000000000000000000")
            .unwrap()
    );
    assert!(service.pack.store.contains_entry("f_hair901", "asset.zip"));
    assert!(
        service
            .pack
            .remove_packed_archive("f_hair901", &digest)
            .unwrap()
    );
    assert!(!service.pack.store.contains_entry("f_hair901", "asset.zip"));
    let marker = service
        .pack
        .store
        .read_entry("f_hair901", "official_archive_pruned.flag")
        .unwrap()
        .unwrap();
    assert_eq!(String::from_utf8(marker).unwrap(), digest);
    let target = paths.costume_cache().join("f_hair902");
    fs::create_dir(&target).unwrap();
    fs::write(target.join("player_override.flag"), "1").unwrap();
    assert!(
        !service
            .pack
            .remove_packed_archive("f_hair902", &digest)
            .unwrap()
    );
    fs::remove_file(target.join("player_override.flag")).unwrap();
    assert!(service.pack.store.contains_entry("f_hair902", "asset.zip"));
}
