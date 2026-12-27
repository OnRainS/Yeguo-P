use serde_json::{Value, json};
use std::{
    env, fs, io,
    path::{Path, PathBuf},
};
use yeguo_app_bootstrap::{Context, Host, Request, diagnostics, run};
use yeguo_import_fs::paths::{ResourcePaths, StartupHooks};
#[derive(Default)]
struct FixtureHost {
    root: PathBuf,
    events: Vec<String>,
    state: Option<Value>,
}
impl Host for FixtureHost {
    fn progress(&mut self, n: u32, _: &'static str) {
        self.events.push(format!("progress:{n}"))
    }
    fn start_logging(&mut self) {
        self.events.push("logging".into())
    }
    fn scratch_ready(&mut self, _: &Path) -> io::Result<()> {
        Ok(())
    }
    fn complete(&mut self) {
        self.events.push("complete".into())
    }
    fn run(&mut self, c: &Context) -> io::Result<()> {
        self.events.push("host".into());
        let rel = |p: &Path| {
            p.strip_prefix(&self.root)
                .unwrap()
                .to_string_lossy()
                .replace('\\', "/")
        };
        let dirs = c
            .layout
            .directories()
            .into_iter()
            .chain([
                c.paths.root.clone(),
                c.paths.costume_cache(),
                c.paths.imported(),
                c.paths.data(),
                c.paths.sessions(),
            ])
            .all(|p| p.is_dir());
        self.state = Some(
            json!({"install":rel(&c.installation),"active":rel(&c.layout.root),"resource":rel(&c.paths.root),"runtime":rel(&c.paths.runtime),"source":rel(&c.paths.source),"temp":rel(&c.scratch),"tmp":rel(&c.scratch),"native":rel(&c.native_editor),"migration_marker":c.layout.migration_marker().is_file(),"native_marker":c.native_editor.join("portable-editor-v1.ok").is_file(),"dirs":dirs,"data":c.paths.data().join("fixture.dat").is_file(),"recovery":c.native_editor.join("sessions/20261224-031200-12/pid").is_file()}),
        );
        Ok(())
    }
    fn apply_update_after_exit(&mut self) -> io::Result<()> {
        self.events.push("update".into());
        Ok(())
    }
}
struct Hooks;
impl StartupHooks for Hooks {
    fn clean_official_archives(&mut self, _: &ResourcePaths) -> io::Result<bool> {
        panic!("outside fixture")
    }
    fn start_background_pack_migration(&mut self, _: &ResourcePaths) {}
}
fn main() -> io::Result<()> {
    let a = env::args().skip(1).collect::<Vec<_>>();
    let root = PathBuf::from(&a[0]);
    let app = root.join(&a[1]);
    if a[2] == "log" {
        let dir = app.join("UserData/Logs");
        fs::create_dir_all(&dir)?;
        let p = dir.join("errors.log");
        let old = dir.join("errors.log.old");
        fs::write(&p, vec![0u8; 2 * 1024 * 1024])?;
        fs::write(&old, "old-before")?;
        assert!(diagnostics::write_crash(&dir, "first", "one", "fixture"));
        let exact = fs::read_to_string(&old)? == "old-before";
        let len = fs::metadata(&p)?.len();
        assert!(diagnostics::write_crash(&dir, "second", "two", "fixture"));
        let rotated = fs::metadata(&old)?.len() == len;
        std::thread::scope(|s| {
            for i in 0..32 {
                let dir = &dir;
                s.spawn(move || {
                    assert!(diagnostics::write_crash(
                        dir,
                        "parallel",
                        &i.to_string(),
                        "fixture"
                    ))
                });
            }
        });
        let cur = fs::read_to_string(p)?;
        let old = fs::read_to_string(old)?;
        println!(
            "{}",
            json!({"exact":exact,"rotated":rotated,"count":cur.matches("parallel |").count(),"second":cur.contains("second |")&&cur.contains("two"),"firstOld":old.contains("one")})
        );
        return Ok(());
    }
    let mut host = FixtureHost {
        root: root.clone(),
        ..Default::default()
    };
    let override_dir = root.join("asset_override");
    let req = Request {
        app: &app,
        asset_override: Some(&override_dir),
        other_instances_running: false,
    };
    run(req, &mut host, &mut Hooks)?;
    println!("{}", json!({"state":host.state,"events":host.events}));
    Ok(())
}
