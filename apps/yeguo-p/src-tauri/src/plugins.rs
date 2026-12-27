//! Static composition root. Only compiled handlers can be registered.
#[cfg(feature = "sync")]
use crate::resource_sync;
#[cfg(feature = "themes")]
use crate::themes;
use crate::{colors, commands, plugin_store::PluginStore, software_update};
#[cfg(feature = "game")]
use crate::{light_bridge, light_embed, private_bridge};
use std::{
    panic::{AssertUnwindSafe, catch_unwind},
    path::PathBuf,
    sync::RwLock,
};
use tauri::{AppHandle, Manager, State, ipc::Invoke};
use yeguo_plugin_core::{Manifest, Registry};

#[cfg(feature = "game")]
pub struct GameRoot(pub PathBuf);

pub struct Host {
    registry: RwLock<Registry>,
    store: PluginStore,
}
// A module cannot acquire another module's privileged grant by editing its manifest.
fn grants(id: &str) -> &'static [&'static str] {
    match id {
        "sets" => &["catalog.read"],
        "studio" => &["data.write", "process.editor"],
        "light" => &["process.cef", "bridge.local"],
        "resources" => &["data.write", "network.resources"],
        "favorites" | "wardrobe" | "diy" | "themes" | "export" => &["data.write"],
        _ => &[],
    }
}

fn run_handler(handler: impl Fn(Invoke<tauri::Wry>) -> bool, invoke: Invoke<tauri::Wry>) -> bool {
    handler(invoke)
}

macro_rules! modules {
    ($( $(#[$attr:meta])*  $id:literal $(requires [$($dep:literal),*])? [$($permission:literal),*] [$($uri:literal),*] {
        $($module:ident :: $cmd:ident),+ $(,)?
    })*) => {
        static MANIFESTS:&[Manifest]=&[$(
            $(#[$attr])*
            Manifest{id:$id,version:1,api:1,requires:&[$($($dep),*)?],permissions:&[$($permission),*],
                capabilities:&[$(stringify!($cmd),)+$($uri),*]},
        )*];
        fn route(owner:&str,invoke:Invoke<tauri::Wry>)->bool {
            match owner {
                $(
                    $(#[$attr])*
                    $id=>run_handler(tauri::generate_handler![$($module::$cmd),+],invoke),
                )*
                _=>false,
            }
        }
    }
}

modules! {
    "favorites" ["data.write"] [] {commands::toggle_favorite}
    "sets" ["catalog.read"] ["preview.set"] {
        commands::list_related_outfits,commands::apply_related_outfit
    }
    "wardrobe" ["data.write"] ["preview.wardrobe"] {
        commands::list_wardrobe,commands::save_wardrobe,commands::rename_wardrobe,
        commands::delete_wardrobe,commands::export_wardrobe_json,commands::import_wardrobe_json,
        commands::apply_wardrobe
    }
    "diy" ["data.write"] [] {
        commands::list_diy,commands::rename_diy,commands::delete_diy,commands::import_resources,
        commands::import_resource_files,commands::list_overrides,commands::restore_override
    }
    #[cfg(feature = "studio")]
    "studio" ["data.write","process.editor"] ["preview.project","preview.template"] {
        commands::list_studio_projects,commands::create_studio_project,commands::save_studio_canvas_png,
        commands::open_external_editor,commands::list_official_templates,commands::load_official_template,
        commands::load_studio_project,commands::import_garment_to_studio,commands::publish_studio_garment
    }
    "export" ["data.write"] [] {commands::save_preview_png}
    #[cfg(feature = "themes")]
    "themes" ["data.write"] [] {themes::list_external_themes,themes::install_external_theme}
    #[cfg(feature="game")]
    "light" ["process.cef","bridge.local"] [] {
        light_bridge::get_light_bridge_state,light_bridge::light_bridge_read_appearance,
        light_bridge::light_bridge_apply_local_outfit,light_bridge::light_bridge_restore_original,
        light_embed::light_embed_open,light_embed::light_embed_bounds,light_embed::light_embed_set_visible,
        light_embed::light_embed_reload,light_embed::light_embed_close
    }
    #[cfg(not(feature="sync"))]
    "resources" ["data.write"] [] {commands::get_resource_summary,commands::clear_temp_cache}
    #[cfg(feature="sync")]
    "resources" ["data.write","network.resources"] [] {
        commands::get_resource_summary,commands::clear_temp_cache,
        resource_sync::get_resource_sync_state,resource_sync::cancel_resource_sync,
        resource_sync::get_visual_domains_summary,resource_sync::start_costume_sync,resource_sync::start_visual_sync
    }
}

impl Host {
    pub fn open(settings: PathBuf) -> Result<Self, String> {
        let store = PluginStore::new(settings);
        let mut registry = Registry::new(MANIFESTS, grants)?;
        match store.load() {
            Ok(Some(states)) => registry.restore(|id| states.get(id) != Some(&false)),
            Ok(None) => {}
            Err(err) => {
                eprintln!("{err}");
                registry.restore(|_| false);
            }
        }
        Ok(Self {
            registry: RwLock::new(registry),
            store,
        })
    }
    pub fn check(&self, cap: &str) -> Result<(), String> {
        self.registry
            .read()
            .map_err(|_| "plugin registry unavailable")?
            .authorize(cap)
    }
    fn change(
        &self,
        id: &str,
        enabled: bool,
        transition: impl FnOnce() -> Result<(), String>,
    ) -> Result<(), String> {
        let mut current = self
            .registry
            .write()
            .map_err(|_| "plugin registry unavailable")?;
        let changed = current.enabled(id) != enabled;
        current.set_enabled_with(id, enabled, |_, _| {
            let mut flags = self.store.load()?.unwrap_or_default();
            flags.insert(id.to_owned(), enabled);
            self.store.save(&flags)
        })?;
        // Revoke admission before cleanup. A failed save must never stop a live module.
        if changed {
            catch_unwind(AssertUnwindSafe(transition))
                .map_err(|_| format!("{id}: state committed but cleanup panicked"))??;
        }
        Ok(())
    }
}

#[tauri::command]
fn backend_plugins(host: State<'_, Host>) -> Result<Vec<serde_json::Value>, String> {
    let registry = host
        .registry
        .read()
        .map_err(|_| "plugin registry unavailable")?;
    let saved = host.store.load()?;
    Ok(MANIFESTS.iter().map(|m|serde_json::json!({
        "id":m.id,"api":m.api,"version":m.version,"requires":m.requires,
        "permissions":m.permissions,"capabilities":m.capabilities,
        "enabled":registry.enabled(m.id),"configured":saved.as_ref().is_some_and(|s|s.contains_key(m.id))
    })).collect())
}

#[tauri::command]
fn set_backend_plugin(
    host: State<'_, Host>,
    app: AppHandle,
    id: String,
    enabled: bool,
) -> Result<(), String> {
    host.change(&id, enabled, || {
        let _ = &app;
        #[cfg(feature = "game")]
        if id == "light" && !enabled && app.try_state::<light_embed::LightEmbedState>().is_some() {
            light_embed::light_embed_close(app.clone())?;
        }
        #[cfg(feature = "sync")]
        if id == "resources" && !enabled {
            app.state::<resource_sync::ResourceSyncManager>().cancel();
        }
        Ok(())
    })
}

#[cfg(feature = "game")]
fn mount_game(app: &AppHandle) {
    static MOUNT: std::sync::Mutex<()> = std::sync::Mutex::new(());
    let _guard = MOUNT.lock().unwrap_or_else(|err| err.into_inner());
    let root = app.state::<GameRoot>();
    if app
        .try_state::<private_bridge::PrivateBridgeRuntime>()
        .is_none()
    {
        app.manage(private_bridge::PrivateBridgeRuntime::try_load(&root.0));
    }
    if app.try_state::<light_embed::LightEmbedState>().is_none() {
        app.manage(light_embed::LightEmbedState::initialize(app.clone()));
    }
}

pub fn dispatch(invoke: Invoke<tauri::Wry>) -> bool {
    let resolver = invoke.resolver.clone();
    let result = catch_unwind(AssertUnwindSafe(|| -> Result<bool, String> {
        let app = invoke.message.webview_ref().app_handle().clone();
        let host = app.state::<Host>();
        let cmd = invoke.message.command();
        let registry = host
            .registry
            .read()
            .map_err(|_| "plugin registry unavailable")?;
        if let Some(owner) = registry.owner(cmd) {
            registry.authorize(cmd)?;
            #[cfg(feature = "game")]
            if owner == "light" {
                mount_game(&app);
            }
            return Ok(route(owner, invoke));
        }
        drop(registry);
        Ok(run_handler(
            tauri::generate_handler![
                backend_plugins,
                set_backend_plugin,
                commands::get_snapshot,
                commands::filter_catalog,
                colors::catalog_colors,
                commands::wear_garment,
                commands::unequip_slot,
                commands::reset_outfit,
                commands::set_model,
                commands::undo_outfit,
                commands::redo_outfit,
                commands::apply_share_code,
                commands::refresh_catalog,
                commands::open_folder,
                software_update::get_software_update_state,
                software_update::check_software_update,
                software_update::apply_software_update
            ],
            invoke,
        ))
    }));
    match result {
        Ok(Ok(found)) => found,
        Ok(Err(err)) => {
            resolver.reject(err);
            true
        }
        Err(_) => {
            resolver.reject("plugin dispatch failed");
            true
        }
    }
}

#[cfg(all(test, windows))]
mod tests {
    use super::*;
    use std::fs;

    #[test]
    fn actual_modules_revoke_restore_and_preserve_unrelated_state() {
        let dir = PathBuf::from(r"F:\Rust\YeGuoRustBuild\target-ui")
            .join(format!("plugin-host-{}", std::process::id()));
        fs::create_dir(&dir).unwrap();
        let file = dir.join("backend-plugins.json");
        fs::write(&file, r#"{"schema":1,"states":{"future":false}}"#).unwrap();
        let host = Host::open(dir.clone()).unwrap();
        for m in MANIFESTS {
            host.change(m.id, false, || Ok(())).unwrap();
            host.change(m.id, false, || panic!("redundant cleanup"))
                .unwrap();
            let restarted = Host::open(dir.clone()).unwrap();
            for other in MANIFESTS {
                for cap in other.capabilities {
                    assert_eq!(restarted.check(cap).is_ok(), other.id != m.id, "{cap}");
                }
            }
            host.change(m.id, true, || Ok(())).unwrap();
            for cap in m.capabilities {
                host.check(cap).unwrap();
            }
        }
        assert!(!host.store.load().unwrap().unwrap()["future"]);
        fs::write(&file, "invalid").unwrap();
        assert!(
            host.change("sets", false, || panic!("must not run"))
                .is_err()
        );
        host.check("preview.set").unwrap();
        assert!(
            Host::open(dir.clone())
                .unwrap()
                .check("preview.set")
                .is_err()
        );
        assert_eq!(fs::read_to_string(&file).unwrap(), "invalid");
        fs::remove_file(file).unwrap();
        fs::remove_dir(dir).unwrap();
    }

    #[test]
    fn privileged_permissions_are_scoped() {
        assert!(
            Registry::new(
                &[Manifest {
                    id: "themes",
                    version: 1,
                    api: 1,
                    requires: &[],
                    capabilities: &["install"],
                    permissions: &["process.cef"],
                }],
                grants
            )
            .is_err()
        );
    }
}
