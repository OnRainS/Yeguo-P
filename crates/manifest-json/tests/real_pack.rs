use md5::{Digest, Md5};
use std::{
    fs,
    time::{SystemTime, UNIX_EPOCH},
};
use yeguo_resource_manifest_core::{CacheStatus, CostumeRecord, inspect};
use yeguo_resource_manifest_json::{FileCache, PackLookup};
use yeguo_resource_pack::PackStore;
#[test]
fn actual_pack_digest_and_override() {
    let tmp = std::env::temp_dir().join(format!(
        "yg-pack-manifest-{}-{}",
        std::process::id(),
        SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos()
    ));
    let store = PackStore::new(tmp.join("root"), tmp.join("temp"));
    let code = "m_hair001";
    let folder = store.costume_cache().join(code);
    fs::create_dir_all(&folder).unwrap();
    let bytes = b"archive bytes";
    fs::write(folder.join("asset.zip"), bytes).unwrap();
    fs::write(folder.join("catalog.png"), b"preview").unwrap();
    let hash = format!("{:x}", Md5::digest(bytes));
    let record = CostumeRecord {
        code: code.into(),
        part: "hair".into(),
        url: "https://web.picatown.com/release/res/actorCostume/hair.zip".into(),
        hash: hash.clone(),
        use_mask: false,
    };
    assert!(store.pack_directory(code, &folder, true).unwrap());
    assert_eq!(
        PackLookup::archive_md5(&store, code).unwrap().as_deref(),
        Some(hash.as_str())
    );
    let mut c = FileCache {
        code,
        portable_folder: &folder,
        archive: None,
        pack: &store,
    };
    assert_eq!(
        inspect(&record, &mut c, true).unwrap(),
        CacheStatus::Complete
    );
    let mut bad = record.clone();
    bad.hash = "a".repeat(32);
    assert_eq!(
        inspect(&bad, &mut c, true).unwrap(),
        CacheStatus::OutdatedArchive
    );
    fs::create_dir_all(&folder).unwrap();
    fs::write(folder.join("player_override.flag"), b"").unwrap();
    assert_eq!(
        inspect(&record, &mut c, true).unwrap(),
        CacheStatus::PlayerOverride
    );
    fs::remove_dir_all(tmp).unwrap();
}
