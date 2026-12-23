use super::*;
fn fixture() -> (Temp, PackStore) {
    let root = Temp(
        std::env::current_dir()
            .unwrap()
            .join("tmp")
            .join(format!("case-{}", Uuid::new_v4().simple())),
    );
    fs::create_dir_all(&root.0).unwrap();
    let store = PackStore::new(root.0.join("root"), root.0.join("tmp"));
    (root, store)
}
#[test]
fn safe_paths_and_unicode_uri() {
    for n in [
        "../a", "a/..", "a//b", "/x", "a:b", "a\\b", "CON.png", "foo.", "foo ", "a\\..\\b", "NUL",
    ] {
        assert!(!safe_entry(n), "{n}")
    }
    for n in [
        "a/b.png",
        "name with space.png",
        "hash#q.png",
        "\u{4e2d}\u{56fd}.png",
    ] {
        assert_eq!(
            parse_costume_uri(&costume_uri("M_HAIR001", n)),
            Some(("m_hair001".into(), n.into()))
        );
    }
    for u in [
        "ygcostume://m_hair001/..%2Fbad",
        "ygcostume://m_hair001/%2Fbad",
        "ygcostume://m_hair001/a%3Astream",
        "ygcostume://m_hair001/a?x",
        "ygcostume://m_hair001/a%5Cx",
    ] {
        assert!(parse_costume_uri(u).is_none(), "{u}")
    }
}
#[test]
fn failed_commit_and_override_do_not_replace() {
    let (_r, s) = fixture();
    let code = "m_hair012";
    s.commit_generated_pack(
        code,
        &mut io::Cursor::new(b"source"),
        "hash",
        &[
            ("catalog.png".into(), b"catalog".to_vec()),
            ("layer.png".into(), b"layer".to_vec()),
        ],
    )
    .unwrap();
    let original = fs::read(s.pack_path(code).unwrap()).unwrap();
    assert!(
        s.commit_generated_pack(
            code,
            &mut io::Cursor::new(b"bad"),
            "x",
            &[
                ("catalog.png".into(), b"catalog".to_vec()),
                ("../outside".into(), b"bad".to_vec())
            ]
        )
        .is_err()
    );
    assert_eq!(fs::read(s.pack_path(code).unwrap()).unwrap(), original);
    assert!(!s.remove_entry(code, "asset.zip", Some("bad")).unwrap());
    assert_eq!(fs::read(s.pack_path(code).unwrap()).unwrap(), original);
    let cached = s.materialize_file(code, "layer.png").unwrap().unwrap();
    assert!(cached.is_file());
    let loose = s.costume_cache().join(code);
    fs::create_dir_all(&loose).unwrap();
    fs::write(loose.join("player_override.flag"), "1").unwrap();
    assert!(s.materialize_file(code, "layer.png").unwrap().is_none()); // old C# stale cache bug intentionally corrected
    assert!(
        s.commit_generated_pack(
            code,
            &mut io::Cursor::new(b"other"),
            "x",
            &[("catalog.png".into(), b"x".to_vec())]
        )
        .is_err()
    );
    assert_eq!(fs::read(s.pack_path(code).unwrap()).unwrap(), original);
}
#[test]
fn malicious_zip_cannot_escape_extraction_root() {
    let (_r, s) = fixture();
    let code = "m_hair013";
    fs::create_dir_all(s.pack_root()).unwrap();
    let path = s.pack_path(code).unwrap();
    let mut z = ZipWriter::new(File::create_new(path).unwrap());
    z.start_file("catalog.png", opt(true)).unwrap();
    z.write_all(b"ok").unwrap();
    z.start_file("../outside.txt", opt(true)).unwrap();
    z.write_all(b"bad").unwrap();
    drop(z.finish().unwrap());
    assert!(!s.contains_entry(code, "../outside.txt"));
    assert!(s.materialize_directory(code).is_err());
    assert!(!s.materialized_root.join("outside.txt").is_file());
    assert!(
        !s.cache_root(code)
            .unwrap()
            .join(".pack-materialized")
            .is_file()
    );
}
#[test]
fn migration_keeps_failed_source_and_override() {
    let (_r, s) = fixture();
    let a = s.costume_cache().join("f_coat001");
    let b = s.costume_cache().join("u_wing001");
    let c = s.costume_cache().join("m_hats001");
    for p in [&a, &b, &c] {
        fs::create_dir_all(p).unwrap()
    }
    fs::write(a.join("catalog.png"), "good").unwrap();
    fs::write(b.join("bad.txt"), "no catalog").unwrap();
    fs::write(c.join("catalog.png"), "override").unwrap();
    fs::write(c.join("player_override.flag"), "1").unwrap();
    assert_eq!(s.migrate_legacy_cache("stamp", |_, _, _| {}).unwrap(), 1);
    assert!(!a.exists());
    assert!(b.is_dir());
    assert!(c.is_dir());
    assert!(!s.data().join("costume_pack_migration_v1.ok").exists());
}
#[test]
fn large_generated_pack_disk_path() {
    let (_r, s) = fixture();
    let code = "m_hair014";
    let input = vec![7u8; 5 * 1024 * 1024];
    let t = s
        .commit_generated_pack(
            code,
            &mut io::Cursor::new(&input),
            "stamp",
            &[("catalog.png".into(), vec![1, 2, 3])],
        )
        .unwrap();
    assert!(t.total_ms.is_finite() && t.total_ms >= t.rename_ms);
    assert_eq!(s.read_entry(code, "asset.zip").unwrap().unwrap(), input);
}
