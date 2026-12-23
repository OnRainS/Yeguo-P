#[cfg(windows)]
#[test]
fn delete_restores_directory_when_atomic_metadata_replace_is_denied() {
    use std::{fs, os::windows::fs::OpenOptionsExt};
    use yeguo_diy_core::Garment;
    let root =
        std::env::temp_dir().join(format!("ye-diy-rollback-{}", uuid::Uuid::new_v4().simple()));
    let data = root.join("data");
    let costumes = root.join("costumes");
    let original = costumes.join("f_hair800000");
    fs::create_dir_all(&original).unwrap();
    fs::write(original.join("source.png"), b"original fixture").unwrap();
    let item = Garment {
        id: 1_800_000_000,
        serial: 800_000,
        name: "locked metadata".into(),
        part: "hair".into(),
        sex: 2,
        ..Default::default()
    };
    yeguo_diy_files::save(&data, std::slice::from_ref(&item)).unwrap();
    let path = data.join("diy_garments.json");
    let before = fs::read(&path).unwrap();
    // Real Windows lock: permit reads but deny deletion/replacement during the entire transaction.
    let lock = fs::OpenOptions::new()
        .read(true)
        .share_mode(1)
        .open(&path)
        .unwrap();
    assert!(
        yeguo_diy_manage_batch::delete(&data, &costumes, item.id, "20261223190000000").is_err()
    );
    drop(lock);
    assert_eq!(fs::read(path).unwrap(), before);
    assert_eq!(
        fs::read(original.join("source.png")).unwrap(),
        b"original fixture"
    );
    assert!(data.join("diy_deleted_backups").is_dir());
    assert_eq!(
        fs::read_dir(data.join("diy_deleted_backups"))
            .unwrap()
            .count(),
        0
    );
    fs::remove_dir_all(root).unwrap();
}
