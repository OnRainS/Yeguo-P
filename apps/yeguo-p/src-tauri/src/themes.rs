//! Data-only JSON themes. No access to the outfit worker or game bridge.
use crate::dto::ExternalThemeFileDto;
use std::{fs, path::PathBuf};
use tauri::State;
pub struct ThemeDirectory(pub PathBuf);

#[tauri::command]
pub fn list_external_themes(
    root: State<'_, ThemeDirectory>,
) -> Result<Vec<ExternalThemeFileDto>, String> {
    let dir = &root.0;
    let _ = fs::create_dir_all(dir);
    let mut themes = Vec::new();
    if let Ok(entries) = fs::read_dir(dir) {
        for entry in entries.flatten() {
            let p = entry.path();
            if p.extension()
                .is_some_and(|e| e.eq_ignore_ascii_case("json"))
                && let Ok(content) = fs::read_to_string(&p)
            {
                themes.push(ExternalThemeFileDto {
                    filename: entry.file_name().to_string_lossy().into_owned(),
                    content,
                });
            }
        }
    }
    Ok(themes)
}

#[tauri::command]
pub fn install_external_theme(
    root: State<'_, ThemeDirectory>,
    filename: String,
    content: String,
) -> Result<(), String> {
    let dir = &root.0;
    let clean = filename
        .trim()
        .chars()
        .filter(|c| c.is_ascii_alphanumeric() || matches!(c, '-' | '_' | '.'))
        .collect::<String>();
    if clean.is_empty() {
        Err("无效的主题文件名".to_owned())
    } else if serde_json::from_str::<serde_json::Value>(&content).is_err() {
        Err("主题插件 JSON 格式无效".to_owned())
    } else {
        let final_name = if clean.ends_with(".json") {
            clean
        } else {
            format!("{clean}.json")
        };

        fs::create_dir_all(dir)
            .and_then(|()| fs::write(dir.join(final_name), content))
            .map_err(|e| e.to_string())
    }
}
