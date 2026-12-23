//! Bootstrap coordination; storage policy remains in its existing adapters.
//! The host owns platform globals, the UI and actual update installation.
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_import_fs::paths::{self as resource_paths, ResourcePaths, StartupHooks};
use yeguo_storage_fs::{
    core::{Layout, resolve_pref},
    migration, paths as storage_paths,
};
pub mod diagnostics;
#[derive(Debug, Clone)]
pub struct Context {
    pub installation: PathBuf,
    pub layout: Layout,
    pub paths: ResourcePaths,
    pub scratch: PathBuf,
    pub native_editor: PathBuf,
}
impl Context {
    /// Apply to child process launch configuration, never mutate the shared process environment.
    pub fn child_environment(&self) -> [(&'static str, &Path); 3] {
        [
            ("TEMP", &self.scratch),
            ("TMP", &self.scratch),
            ("YEGUO_NATIVE_USER_DIR", &self.native_editor),
        ]
    }
}
pub struct Request<'a> {
    pub app: &'a Path,
    pub asset_override: Option<&'a Path>,
    pub other_instances_running: bool,
}
pub trait Host {
    fn progress(&mut self, percent: u32, stage: &'static str);
    fn start_logging(&mut self);
    /// Native implementations may bind an isolated child/process context; no global mutation required.
    fn scratch_ready(&mut self, scratch: &Path) -> io::Result<()>;
    fn run(&mut self, context: &Context) -> io::Result<()>;
    fn apply_update_after_exit(&mut self) -> io::Result<()>;
    fn complete(&mut self);
}
/// Match the original sequencing. Re-read the pointer only after the migration commits.
pub fn prepare(
    req: Request<'_>,
    host: &mut impl Host,
    hooks: &mut impl StartupHooks,
) -> io::Result<Context> {
    prepare_inner(req, host, hooks, &mut None)
}
fn prepare_inner(
    req: Request<'_>,
    host: &mut impl Host,
    hooks: &mut impl StartupHooks,
    log_dir: &mut Option<PathBuf>,
) -> io::Result<Context> {
    let installation = storage_paths::resolve_installation_root(req.app)?;
    migration::initialize(&installation, req.other_instances_running, |done, total| {
        let v = 5 + 35_u64.saturating_mul(done as u64) / (total.max(1) as u64);
        host.progress(v.min(100) as u32, "data_migration");
    })?;
    let pointer = storage_paths::read_pointer(&installation).map_err(io::Error::other)?;
    let active = storage_paths::active_root(&installation, &pointer);
    let scratch = active.join("Cache/Runtime");
    storage_paths::reject_link_ancestors(&scratch)?;
    fs::create_dir_all(&scratch)?;
    host.scratch_ready(&scratch)?;
    host.start_logging();
    host.progress(5, "local_resources");
    let source = resource_paths::resolve_source_root(req.app, req.asset_override)?;
    let layout = Layout::new(active);
    let prefs = storage_paths::load_preferences(&layout).map_err(io::Error::other)?;
    let root = resolve_pref(
        prefs.resource_root.as_deref(),
        &layout.resources(),
        &installation,
    );
    let runtime = resolve_pref(prefs.runtime_root.as_deref(), &layout.root, &installation);
    *log_dir = Some(runtime.join("Logs"));
    storage_paths::reject_link_ancestors(&root)?;
    storage_paths::reject_link_ancestors(&runtime)?;
    let paths = ResourcePaths::new(root, runtime, source, req.app.to_owned());
    let native_editor = resource_paths::initialize_portable(
        &paths,
        &layout,
        &installation,
        &prefs,
        !req.other_instances_running,
        hooks,
    )?;
    host.progress(45, "drawing_engine");
    Ok(Context {
        installation,
        layout,
        paths,
        scratch,
        native_editor,
    })
}
/// Fail closed: no post-exit update if the application did not finish successfully.
pub fn run(
    req: Request<'_>,
    host: &mut impl Host,
    hooks: &mut impl StartupHooks,
) -> io::Result<Context> {
    let mut log_dir = None;
    let context = match prepare_inner(req, host, hooks, &mut log_dir) {
        Ok(c) => c,
        Err(e) => {
            host.complete();
            if let Some(logs) = log_dir {
                let _ = diagnostics::write_crash(
                    &logs,
                    "Startup/Main",
                    &e.to_string(),
                    env!("CARGO_PKG_VERSION"),
                );
            }
            return Err(e);
        }
    };
    let outcome = host
        .run(&context)
        .and_then(|()| host.apply_update_after_exit());
    match outcome {
        Ok(()) => Ok(context),
        Err(e) => {
            host.complete();
            let _ = diagnostics::write_crash(
                &context.paths.logs(),
                "Startup/Main",
                &e.to_string(),
                env!("CARGO_PKG_VERSION"),
            );
            Err(e)
        }
    }
}
