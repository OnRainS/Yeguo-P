use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_app_bootstrap::{Context, Host, Request, diagnostics, run};
use yeguo_import_fs::paths::{ResourcePaths, StartupHooks};
struct Fixture(PathBuf);
impl Fixture {
    fn new() -> Self {
        let root = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("tmp")
            .join(uuid::Uuid::new_v4().simple().to_string());
        fs::create_dir_all(&root).unwrap();
        Self(root)
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
#[derive(Default)]
struct H {
    events: Vec<&'static str>,
    fail_host: bool,
    fail_update: bool,
}
impl Host for H {
    fn progress(&mut self, _: u32, _: &'static str) {}
    fn start_logging(&mut self) {
        self.events.push("logging")
    }
    fn scratch_ready(&mut self, _: &Path) -> io::Result<()> {
        self.events.push("scratch");
        Ok(())
    }
    fn run(&mut self, _: &Context) -> io::Result<()> {
        self.events.push("run");
        if self.fail_host {
            Err(io::Error::other("fixture host failure"))
        } else {
            Ok(())
        }
    }
    fn apply_update_after_exit(&mut self) -> io::Result<()> {
        self.events.push("update");
        if self.fail_update {
            Err(io::Error::other("fixture update failure"))
        } else {
            Ok(())
        }
    }
    fn complete(&mut self) {
        self.events.push("complete")
    }
}
#[derive(Default)]
struct Hooks {
    started: bool,
}
impl StartupHooks for Hooks {
    fn clean_official_archives(&mut self, _: &ResourcePaths) -> io::Result<bool> {
        panic!("not authorized")
    }
    fn start_background_pack_migration(&mut self, _: &ResourcePaths) {
        self.started = true;
    }
}
fn req(f: &Fixture) -> Request<'_> {
    Request {
        app: &f.0,
        asset_override: None,
        other_instances_running: false,
    }
}
#[test]
fn invalid_pointer_is_fatal_without_host_or_update() {
    let f = Fixture::new();
    fs::write(f.0.join("UserData.location.json"), "{").unwrap();
    let mut h = H::default();
    let mut hooks = Hooks::default();
    assert!(run(req(&f), &mut h, &mut hooks).is_err());
    assert_eq!(h.events, ["complete"]);
    assert!(!hooks.started);
}
#[test]
fn host_error_remains_fatal_and_is_logged() {
    let f = Fixture::new();
    let mut h = H {
        fail_host: true,
        ..Default::default()
    };
    let mut hooks = Hooks::default();
    let err = run(req(&f), &mut h, &mut hooks).unwrap_err();
    assert!(err.to_string().contains("fixture host failure"));
    assert_eq!(h.events, ["scratch", "logging", "run", "complete"]);
    assert!(hooks.started);
    assert!(
        fs::read_to_string(f.0.join("UserData/Logs/errors.log"))
            .unwrap()
            .contains("fixture host failure")
    );
}
#[test]
fn post_exit_update_error_is_fatal_and_logged() {
    let f = Fixture::new();
    let mut h = H {
        fail_update: true,
        ..Default::default()
    };
    let mut hooks = Hooks::default();
    assert!(run(req(&f), &mut h, &mut hooks).is_err());
    assert_eq!(
        h.events,
        ["scratch", "logging", "run", "update", "complete"]
    );
}
#[test]
fn blocked_logs_do_not_mask_original_error() {
    let f = Fixture::new();
    let file = f.0.join("x");
    fs::write(&file, "unchanged").unwrap();
    assert!(!diagnostics::write_crash(
        &file, "test", "problem", "fixture"
    ));
    assert_eq!(fs::read_to_string(file).unwrap(), "unchanged");
}
