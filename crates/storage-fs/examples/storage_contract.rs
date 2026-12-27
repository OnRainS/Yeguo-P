use serde_json::json;
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_storage_fs::{
    atomic::{self, Config, ConfigError},
    core::{self, Preferences},
    managed, paths,
};
fn emit(name: &str, value: serde_json::Value) {
    println!("{name}|{value}")
}
fn get(p: &Path) -> Option<String> {
    fs::read_to_string(p)
        .ok()
        .map(|s| s.trim_start_matches('\u{feff}').into())
}
fn status<T>(r: Result<T, ConfigError>) -> (&'static str, Option<T>) {
    match r {
        Ok(v) => ("ok", Some(v)),
        Err(ConfigError::Damaged) => ("damaged", None),
        Err(ConfigError::Io(_)) => ("io", None),
    }
}
fn main() -> io::Result<()> {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    fs::create_dir_all(&root)?;
    let mut dirs: Vec<_> = fs::read_dir(root.join("configs"))?
        .map(|x| x.unwrap().path())
        .collect();
    dirs.sort();
    for dir in dirs {
        let name = dir.file_name().unwrap().to_string_lossy();
        let p = dir.join("config.json");
        #[cfg(windows)]
        let result = if name == "locked" {
            use std::os::windows::fs::OpenOptionsExt;
            let _hold = fs::OpenOptions::new().read(true).share_mode(0).open(&p)?;
            atomic::load::<Preferences>(&p, false)
        } else {
            atomic::load::<Preferences>(&p, name.ends_with("_allow"))
        };
        #[cfg(not(windows))]
        let result = atomic::load::<Preferences>(&p, name.ends_with("_allow"));
        let (status, value) = status(result);
        let corrupt = fs::read_dir(&dir)?
            .filter_map(Result::ok)
            .filter(|e| {
                e.file_name()
                    .to_string_lossy()
                    .starts_with("config.json.corrupt-")
            })
            .count();
        emit(
            &name,
            json!({"status":status,"value":value.map(|v|v.encode()),"main":get(&p),"bak":get(&atomic::suffixed(&p,".bak")),"corrupt":corrupt}),
        );
    }
    let write_root = root.join("write");
    fs::create_dir_all(&write_root)?;
    let f = write_root.join("file.txt");
    atomic::write(&f, "first", true)?;
    atomic::write(&f, "second", true)?;
    atomic::write(&f, "third", false)?;
    #[cfg(windows)]
    let locked = {
        use std::os::windows::fs::OpenOptionsExt;
        let _hold = fs::OpenOptions::new().read(true).share_mode(0).open(&f)?;
        if atomic::write(&f, "overwrite", true).is_err() {
            "io"
        } else {
            "ok"
        }
    };
    #[cfg(not(windows))]
    let locked = "unsupported";
    emit(
        "write",
        json!({"main":get(&f),"bak":get(&atomic::suffixed(&f,".bak")),"locked":locked,"tmp":fs::read_dir(&write_root)?.filter_map(Result::ok).filter(|e|e.path().extension().is_some_and(|x|x=="tmp")).count()}),
    );
    atomic::write_protocol(&f, "native")?;
    emit(
        "protocol",
        json!({"main":get(&f),"bak":get(&atomic::suffixed(&f,".bak"))}),
    );
    let dir = root.join("path");
    fs::create_dir_all(&dir)?;
    let install = dir.join("Install");
    let source = dir.join("Active");
    fs::create_dir_all(&install)?;
    fs::create_dir_all(&source)?;
    let target = dir.join("New");
    let full = dir.join("Full");
    fs::create_dir_all(&full)?;
    fs::write(full.join("x"), "x")?;
    let empty = dir.join("Empty");
    fs::create_dir_all(&empty)?;
    let disk = dir.ancestors().last().unwrap().to_owned();
    for (name, p) in [
        ("valid", target),
        ("empty", empty),
        ("overlap", source.join("Child")),
        ("program", install.join("Other")),
        ("default", install.join("UserData")),
        ("full", full),
        ("missing_parent", dir.join("Missing/X")),
        ("disk_root", disk),
    ] {
        emit(
            &format!("validate_{name}"),
            json!(paths::validate_destination(&p, &source, &install).is_ok()),
        );
    }
    for (name, p) in [
        ("valid", "Other"),
        ("exists", "Empty"),
        ("protected", "Active"),
        ("protected_desc", "Active/Child"),
        ("new_outside", "../Somewhere"),
    ] {
        emit(
            &format!("new_{name}"),
            json!(
                paths::new_destination(&dir, Path::new(p), &[source.clone(), install.clone()])
                    .is_ok()
            ),
        )
    }
    let actual_install = dir.join("OracleInstall");
    for (name, value) in [
        ("null", None),
        ("empty", Some(" ".to_owned())),
        ("sub", Some("UserData/Resources".into())),
        ("dot", Some("UserData/../Cache".into())),
        ("up", Some("../outside".into())),
        ("same", Some(".".into())),
        (
            "full",
            Some(dir.join("Other").to_string_lossy().into_owned()),
        ),
    ] {
        let p = core::resolve_pref(value.as_deref(), Path::new("fallback"), &actual_install);
        let value = if p == Path::new("fallback") {
            p
        } else if let Ok(x) = p.strip_prefix(&actual_install) {
            x.to_owned()
        } else if let Ok(x) = p.strip_prefix(&dir) {
            x.to_owned()
        } else {
            p
        };
        emit(&format!("resolve_{name}"), json!(value.to_string_lossy()));
    }
    let portable = dir.join("Portable");
    fs::create_dir_all(&portable)?;
    let cur = dir.join("OldHome/current");
    fs::create_dir_all(&cur)?;
    fs::write(cur.parent().unwrap().join("Update.exe"), "")?;
    fs::write(cur.join("sq.version"), "")?;
    let app_cur = dir.join("InstalledHome/App/current");
    fs::create_dir_all(&app_cur)?;
    fs::write(app_cur.parent().unwrap().join("Update.exe"), "")?;
    fs::write(app_cur.join("sq.version"), "")?;
    fs::write(dir.join("InstalledHome/.yeguo-install"), "")?;
    for (name, p) in [
        ("portable", portable),
        ("legacy", cur),
        ("installed", app_cur),
    ] {
        emit(
            &format!("install_{name}"),
            json!(
                paths::resolve_installation_root(&p)?
                    .file_name()
                    .unwrap()
                    .to_string_lossy()
            ),
        )
    }
    let cache = root.join("cache");
    fs::create_dir_all(&cache)?;
    for n in [
        "1-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        "2-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
        "0-cccccccccccccccccccccccccccccccc",
        "junk",
        "3-invalid",
    ] {
        fs::create_dir_all(cache.join(n))?;
        fs::write(cache.join(n).join("x"), "ABC")?;
    }
    emit("cache_size", json!(managed::size(&cache)));
    emit(
        "cache_removed",
        json!(managed::clear_temporary(&cache, |pid| pid == 2)),
    );
    let mut names: Vec<_> = fs::read_dir(&cache)?
        .filter_map(Result::ok)
        .map(|x| x.file_name().to_string_lossy().into_owned())
        .collect();
    names.sort();
    emit("cache_after", json!(names));
    use yeguo_storage_fs::migration::{self, EntryProof};
    let copy_src = root.join("copy_source");
    let copy_dst = root.join("copy_target");
    fs::create_dir_all(copy_src.join("Empty"))?;
    fs::create_dir_all(copy_src.join("Nested"))?;
    fs::write(copy_src.join("Nested/data.bin"), [0u8, 1, 255])?;
    fs::write(copy_src.join("name.txt"), "测试")?;
    let proof = migration::copy_verified(&copy_src, &copy_dst, |_, _| {})?;
    let values: std::collections::BTreeMap<_, _> = proof
        .iter()
        .map(|(p, v)| {
            (
                p.to_string_lossy().into_owned(),
                match v {
                    EntryProof::Directory => "directory".into(),
                    EntryProof::File(s) => s.clone(),
                },
            )
        })
        .collect();
    emit("copy_proof", json!(values));
    let linked = root.join("link-tree");
    emit(
        "link_validation",
        json!(paths::validate_destination(&linked.join("junction/New"), &source, &install).is_ok()),
    );
    emit(
        "link_copy",
        json!(migration::copy_verified(&linked, &root.join("unsafe-copy"), |_, _| {}).is_ok()),
    );
    emit("link_delete", json!(managed::delete_tree(&linked)?));
    emit(
        "link_target_untouched",
        json!(root.join("link-target/sentinel").is_file()),
    );
    let oracle_install = root.join("migration-install");
    fs::create_dir_all(&oracle_install)?;
    let deferred = std::env::args().nth(2).is_some_and(|s| s == "defer");
    for mode in ["success", "unmarked", "external"] {
        let old = root.join(format!("move-{mode}-old"));
        let dest = root.join(format!("move-{mode}-new"));
        fs::create_dir_all(old.join("Settings"))?;
        fs::write(old.join("item.txt"), "payload")?;
        if mode != "unmarked" {
            fs::write(old.join("Settings/portable-v1.ok"), "1")?;
        }
        let external = root.join("external-resources");
        if mode == "external" {
            fs::create_dir_all(&external)?;
            fs::write(external.join("asset"), "external")?;
            fs::write(
                old.join("Settings/storage.json"),
                json!({"ResourceRoot":external.to_string_lossy()}).to_string(),
            )?;
        }
        let loc = core::Location {
            active_root: Some(old.to_string_lossy().into()),
            pending_root: Some(dest.to_string_lossy().into()),
            message: None,
        };
        paths::write_pointer(&oracle_install, &loc).map_err(io::Error::other)?;
        migration::initialize(&oracle_install, deferred, |_, _| {})?;
        let loc = paths::read_pointer(&oracle_install).map_err(io::Error::other)?;
        emit(
            &format!("move_{mode}"),
            json!({"old_exists":old.is_dir(),"dest_exists":dest.is_dir(),"active_new":loc.active_root.as_deref()==Some(dest.to_string_lossy().as_ref()),"pending":loc.pending_root.is_some(),"external_exists":external.is_dir(),"copied":dest.join("item.txt").is_file(),"asset":dest.join("Resources/asset").is_file()}),
        );
    }
    Ok(())
}
