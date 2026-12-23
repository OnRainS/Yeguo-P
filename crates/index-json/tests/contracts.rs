use serde_json::json;
use std::{fs, path::PathBuf};
use yeguo_resource_index_core::*;
use yeguo_resource_index_json::*;
fn root(name: &str) -> PathBuf {
    let p = std::env::temp_dir().join("yeguo-index-tests").join(format!(
        "{name}-{}-{}",
        std::process::id(),
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap()
            .as_nanos()
    ));
    fs::create_dir_all(&p).unwrap();
    p
}
#[test]
fn names_respect_utf16_limit_and_replacement() {
    let v = [
        json!({"Type":1,"Name":"😀".repeat(40)}),
        json!({"Type":2,"Name":"😀".repeat(41)}),
        json!({"type":3,"name":"a\u{fffd}b"}),
        json!({"id":4,"name":"  kept  "}),
    ];
    let n = parse_official_names(&v).unwrap();
    assert_eq!(n.len(), 2);
    assert_eq!(n["4"], "kept");
}
#[test]
fn index_preserves_player_only_and_name_precedence() {
    let m = Manifest::parse(
        "config/costumeConfig.json,h\nactorCostume/a/m_hair001.zip,abc\nactorCostume/b/m_hair001.zip,def",
    );
    let c = build_catalog(&[json!({"part":"hair","serial":1,"sex":1,"type":7})], &m).unwrap();
    assert!(c.items[0]["url"].as_str().unwrap().contains("/a/abc_"));
    let old = [
        json!({"type":7,"logical":"old","name":"old"}),
        json!({"type":9,"logical":"player:x","name":"player","unknown":123}),
    ];
    let merged = merge_index(
        c,
        "resource_list_x.txt",
        Some(&old),
        &[("7".into(), "bundled".into())].into(),
        &[("7".into(), "user".into())].into(),
        &[("7".into(), "remote".into())].into(),
    )
    .unwrap();
    assert_eq!(merged.index["items"][0]["name"], "remote");
    assert_eq!(merged.index["items"][1]["unknown"], 123);
}
#[test]
fn config_bad_download_preserves_old_files() {
    let p = root("config");
    let c = p.join("config.json");
    let h = p.join("hash.txt");
    fs::write(&c, "[1]").unwrap();
    fs::write(&h, "old").unwrap();
    let mut port = ConfigFiles {
        config: c.clone(),
        hash: h.clone(),
        fetch: |_: &str| Ok("bad".into()),
        cancelled: || false,
    };
    assert_eq!(
        load_config(&mut port, "new"),
        Err(TaskError::Failed(RetryError::InvalidData))
    );
    assert_eq!(fs::read_to_string(c).unwrap(), "[1]");
    assert_eq!(fs::read_to_string(h).unwrap(), "old");
    fs::remove_dir_all(p).unwrap();
}
#[test]
fn config_utf8_bom_cached_hash_and_array() {
    let p = root("config-bom");
    let c = p.join("config.json");
    let h = p.join("hash.txt");
    fs::write(&c, b"\xef\xbb\xbf[1]").unwrap();
    fs::write(&h, b"\xef\xbb\xbfHASH").unwrap();
    let mut port = ConfigFiles {
        config: c,
        hash: h,
        fetch: |_: &str| panic!("valid cache must skip fetch"),
        cancelled: || false,
    };
    assert_eq!(load_config(&mut port, "hash").unwrap(), "[1]");
    fs::remove_dir_all(p).unwrap();
}
