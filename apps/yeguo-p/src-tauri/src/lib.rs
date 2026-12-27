mod colors;
mod commands;
mod dto;
#[cfg(feature = "game")]
mod light_bridge;
#[cfg(feature = "game")]
mod light_embed;
mod plugin_store;
mod plugins;
#[cfg(feature = "game")]
mod private_bridge;
mod protocol;
#[cfg(feature = "sync")]
mod resource_sync;
mod software_update;
#[cfg(feature = "themes")]
mod themes;
mod worker;

use tauri::{LogicalPosition, LogicalSize, Manager, WebviewBuilder, WebviewUrl, WindowBuilder};

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let builder = tauri::Builder::default()
        .register_uri_scheme_protocol("yeguo", protocol::handle_yeguo_protocol);
    #[cfg(feature = "game")]
    let builder = builder.on_window_event(|window, event| match event {
        tauri::WindowEvent::Moved(pos) => {
            light_embed::sync_window_move(window.app_handle(), Some((pos.x, pos.y)));
        }
        tauri::WindowEvent::Resized(_) => {
            light_embed::sync_window_move(window.app_handle(), None);
        }
        _ => {}
    });
    builder
        .setup(|app| {
            let (context, webview_cache_dir) =
                worker::bootstrap_context().map_err(Box::<dyn std::error::Error>::from)?;

            #[cfg(feature = "themes")]
            app.manage(themes::ThemeDirectory(context.layout.root.join("Plugins").join("Themes")));
            app.manage(plugins::Host::open(context.layout.settings())?);
            app.manage(software_update::SoftwareUpdateManager::new(
                context.layout.settings(),
            ));
            #[cfg(feature = "game")]
            app.manage(plugins::GameRoot(context.installation.clone()));
            app.manage(protocol::FaceRoots([
                context.paths.source.clone(),
                context.paths.app.clone(),
            ]));
            #[cfg(feature = "sync")]
            app.manage(resource_sync::ResourceSyncManager::new(
                context.paths.clone(),
            ));
            let app_worker = worker::AppWorker::spawn(context, webview_cache_dir.clone())
                .map_err(|e| Box::<dyn std::error::Error>::from(std::io::Error::other(e)))?;

            app.manage(app_worker);

            let update_app = app.handle().clone();
            std::thread::spawn(move || {
                std::thread::sleep(std::time::Duration::from_secs(3));
                let _ = update_app
                    .state::<software_update::SoftwareUpdateManager>()
                    .trigger_check(update_app.clone(), false);
            });

            let window = WindowBuilder::new(app, "main")
                .title("YeGuo P")
                .decorations(false)
                .shadow(true)
                .inner_size(1280.0, 820.0)
                .min_inner_size(960.0, 640.0)
                .center()
                .build()?;

            window.add_child(
                WebviewBuilder::new("main", WebviewUrl::App("index.html".into()))
                    .data_directory(webview_cache_dir)
                    .auto_resize(),
                LogicalPosition::new(0.0, 0.0),
                LogicalSize::new(1280.0, 820.0),
            )?;

            Ok(())
        })
        .invoke_handler(plugins::dispatch)
        .run(tauri::generate_context!())
        .expect("error while running YeGuo P");
}
