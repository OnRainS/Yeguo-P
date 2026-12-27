#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

fn main() {
    // Handle Velopack lifecycle hooks (--veloapp-install / --veloapp-updated / --veloapp-obsolete / --veloapp-uninstall)
    // immediately so Setup.exe and Update.exe never launch the full GUI during install/uninstall.
    if std::env::args()
        .skip(1)
        .any(|arg| arg.starts_with("--veloapp-"))
    {
        return;
    }
    yeguo_p_tauri_lib::run();
}
