use std::{fs, io::Cursor, path::PathBuf};
use yeguo_resource_pack::{PackStore, address::*};
fn emit(t: &str, b: bool) {
    println!("{t}={b}")
}
fn txt(s: &PackStore, c: &str, n: &str) -> String {
    String::from_utf8(s.read_entry(c, n).unwrap().unwrap()).unwrap()
}
fn main() {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    let s = PackStore::new(root.join("root"), root.join("temp"));
    if std::env::args().nth(2).is_some() {
        for code in s.packed_codes().unwrap() {
            for name in [
                "catalog.png",
                "source_hash.txt",
                "official_archive_pruned.flag",
                "asset.zip",
                "b.png",
            ] {
                match s.read_entry(&code, name).unwrap() {
                    Some(bytes) => println!("{code}/{name}={}", String::from_utf8_lossy(&bytes)),
                    None => println!("{code}/{name}=MISSING"),
                }
            }
        }
        return;
    }
    let c = "m_hair001";
    let loose = s.costume_cache().join(c);
    fs::create_dir_all(loose.join("sub")).unwrap();
    fs::write(loose.join("catalog.png"), "CAT").unwrap();
    fs::write(loose.join("a.png"), "A").unwrap();
    fs::write(loose.join("sub/b.txt"), "B").unwrap();
    for sex in ["m", "f", "u", "x", "M"] {
        for part in ["hair", "coat", "wing", "ying", "bogus"] {
            for digits in ["001", "000", "01", "1234", "12a", ""] {
                let x = format!("{sex}_{part}{digits}");
                emit(&format!("code:{x}"), valid_code(&x));
            }
        }
    }
    for n in [
        "catalog.png",
        "a/b.png",
        "name with space.png",
        "hash#q.png",
        "\u{4e2d}\u{56fd}.png",
        "a\\b.png",
    ] {
        let u = costume_uri(c, n);
        println!("uri={u}");
        let (a, b) = parse_costume_uri(&u).unwrap();
        println!("parse={a}|{b}");
    }
    emit("pack", s.pack_directory(c, &loose, false).unwrap());
    emit("packed", s.is_packed(c));
    emit("packedcatalog", s.has_packed_catalog(c));
    let mut layers = s.preview_layers(c).unwrap();
    layers.sort();
    println!("layers={}", layers.join(","));
    println!("codes={}", s.packed_codes().unwrap().join(","));
    fs::remove_dir_all(&loose).unwrap();
    emit("contains", s.contains_entry(c, "sub/b.txt"));
    println!("packedread={}", txt(&s, c, "sub/b.txt"));
    emit("missing", !s.contains_entry(c, "missing"));
    let f = s.materialize_file(c, "a.png").unwrap().unwrap();
    println!("materialized={}", fs::read_to_string(f).unwrap());
    let dir = s.materialize_directory(c).unwrap();
    emit("mark", dir.join(".pack-materialized").is_file());
    println!(
        "materializeddir={}",
        fs::read_to_string(dir.join("sub/b.txt")).unwrap()
    );
    fs::create_dir_all(&loose).unwrap();
    fs::write(loose.join("a.png"), "LOOSE").unwrap();
    println!("loosepriority={}", txt(&s, c, "a.png"));
    fs::write(loose.join("player_override.flag"), "1").unwrap();
    emit("overridecatalog", s.has_packed_catalog(c));
    emit("overrideblock", !s.contains_entry(c, "catalog.png"));
    emit(
        "overridepackblock",
        !s.pack_directory(c, &loose, false).unwrap(),
    );
    emit("overridedir", s.materialize_directory(c).unwrap() == loose);
    emit(
        "overridegeneratedblock",
        s.commit_generated_pack(
            c,
            &mut Cursor::new(b"ZIP"),
            "hash",
            &[("catalog.png".into(), b"CAT".to_vec())],
        )
        .is_err(),
    );
    fs::remove_dir_all(&loose).unwrap();
    let h = "4348f938bbddd8475e967ccb47ecb234"; // MD5 of ZIP (computed below independently in script)
    s.commit_generated_pack(
        c,
        &mut Cursor::new(b"ZIP"),
        h,
        &[
            ("catalog.png".into(), b"NEW".to_vec()),
            ("b.png".into(), b"B".to_vec()),
        ],
    )
    .unwrap();
    println!("generated={}", txt(&s, c, "catalog.png"));
    println!("generatedzip={}", txt(&s, c, "asset.zip"));
    println!("generatedhash={}", txt(&s, c, "source_hash.txt"));
    emit(
        "badprune",
        !s.remove_entry(c, "asset.zip", Some("bad")).unwrap(),
    );
    let digest = {
        use md5::{Digest, Md5};
        format!("{:x}", Md5::digest(b"ZIP"))
    };
    emit(
        "prune",
        s.remove_entry(c, "asset.zip", Some(&digest)).unwrap(),
    );
    emit("archgone", !s.contains_entry(c, "asset.zip"));
    println!("prunemarker={}", txt(&s, c, "official_archive_pruned.flag"));
    emit("remove", s.remove_entry(c, "b.png", None).unwrap());
    emit("removed", !s.contains_entry(c, "b.png"));
    let d1 = s.costume_cache().join("f_coat002");
    let d2 = s.costume_cache().join("u_wing003");
    for d in [&d1, &d2] {
        fs::create_dir_all(d).unwrap();
        fs::write(d.join("catalog.png"), "CAT").unwrap()
    }
    fs::write(d2.join("player_override.flag"), "1").unwrap();
    println!(
        "migrate={}",
        s.migrate_legacy_cache("stamp", |_, _, _| {}).unwrap()
    );
    emit("migratedremoved", !d1.exists());
    emit("migratedoverride", d2.exists());
    emit(
        "migrationmark",
        s.data().join("costume_pack_migration_v1.ok").exists(),
    );
    println!(
        "migrateagain={}",
        s.migrate_legacy_cache("stamp2", |_, _, _| {}).unwrap()
    );
    println!("finalcodes={}", s.packed_codes().unwrap().join(","));
}
