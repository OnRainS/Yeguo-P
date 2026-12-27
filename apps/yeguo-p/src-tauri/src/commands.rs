#[cfg(feature = "studio")]
use crate::dto::{DecodedAseTemplateDto, OfficialTemplateDto, StudioProjectDto};
use tauri::State;

use crate::{
    dto::{
        AppSnapshotDto, CatalogFilterDto, DiyGarmentDto, GarmentDto, ImportSummaryDto,
        RelatedOutfitDto, ResourceSummaryDto, WardrobeEntryDto, WardrobeImportResultDto,
    },
    worker::AppWorker,
};

#[tauri::command]
pub async fn get_snapshot(worker: State<'_, AppWorker>) -> Result<AppSnapshotDto, String> {
    let w = worker.inner().clone();
    tauri::async_runtime::spawn_blocking(move || w.snapshot())
        .await
        .map_err(|e| e.to_string())?
}

#[tauri::command]
pub async fn filter_catalog(
    worker: State<'_, AppWorker>,
    plugins: State<'_, crate::plugins::Host>,
    filter: CatalogFilterDto,
) -> Result<Vec<GarmentDto>, String> {
    if filter.favorites_only {
        plugins.check("toggle_favorite")?;
    }
    let w = worker.inner().clone();
    tauri::async_runtime::spawn_blocking(move || w.filter_catalog(filter))
        .await
        .map_err(|e| e.to_string())?
}

#[tauri::command]
pub fn wear_garment(worker: State<'_, AppWorker>, id: i32) -> Result<AppSnapshotDto, String> {
    worker.wear(id)
}

#[tauri::command]
pub fn unequip_slot(
    worker: State<'_, AppWorker>,
    slot_index: usize,
) -> Result<AppSnapshotDto, String> {
    worker.unequip_slot(slot_index)
}

#[tauri::command]
pub fn reset_outfit(worker: State<'_, AppWorker>) -> Result<AppSnapshotDto, String> {
    worker.reset_outfit()
}

#[tauri::command]
pub fn set_model(
    worker: State<'_, AppWorker>,
    sex: i32,
    face: i32,
) -> Result<AppSnapshotDto, String> {
    worker.set_model(sex, face)
}

#[tauri::command]
pub fn undo_outfit(worker: State<'_, AppWorker>) -> Result<AppSnapshotDto, String> {
    worker.undo()
}

#[tauri::command]
pub fn redo_outfit(worker: State<'_, AppWorker>) -> Result<AppSnapshotDto, String> {
    worker.redo()
}

#[tauri::command]
pub fn toggle_favorite(worker: State<'_, AppWorker>, id: i32) -> Result<bool, String> {
    worker.toggle_favorite(id)
}

#[tauri::command]
pub fn list_wardrobe(worker: State<'_, AppWorker>) -> Result<Vec<WardrobeEntryDto>, String> {
    worker.wardrobe_list()
}

#[tauri::command]
pub fn save_wardrobe(
    worker: State<'_, AppWorker>,
    name: String,
    overwrite: bool,
) -> Result<WardrobeEntryDto, String> {
    worker.save_wardrobe(name, overwrite)
}

#[tauri::command]
pub fn rename_wardrobe(
    worker: State<'_, AppWorker>,
    id: String,
    name: String,
) -> Result<(), String> {
    worker.rename_wardrobe(id, name)
}

#[tauri::command]
pub fn delete_wardrobe(worker: State<'_, AppWorker>, id: String) -> Result<(), String> {
    worker.delete_wardrobe(id)
}

#[tauri::command]
pub fn export_wardrobe_json(worker: State<'_, AppWorker>) -> Result<String, String> {
    worker.export_wardrobe_json()
}

#[tauri::command]
pub fn import_wardrobe_json(
    worker: State<'_, AppWorker>,
    json: String,
) -> Result<WardrobeImportResultDto, String> {
    worker.import_wardrobe_json(json)
}

#[tauri::command]
pub fn apply_wardrobe(worker: State<'_, AppWorker>, id: String) -> Result<AppSnapshotDto, String> {
    worker.apply_wardrobe(id)
}

#[tauri::command]
pub fn apply_share_code(
    worker: State<'_, AppWorker>,
    code: String,
) -> Result<AppSnapshotDto, String> {
    worker.apply_share_code(code)
}

#[tauri::command]
pub async fn refresh_catalog(worker: State<'_, AppWorker>) -> Result<AppSnapshotDto, String> {
    let w = worker.inner().clone();
    tauri::async_runtime::spawn_blocking(move || w.refresh_catalog())
        .await
        .map_err(|e| e.to_string())?
}

#[tauri::command]
pub async fn list_related_outfits(
    worker: State<'_, AppWorker>,
    show_all: bool,
    search: Option<String>,
) -> Result<Vec<RelatedOutfitDto>, String> {
    let w = worker.inner().clone();
    tauri::async_runtime::spawn_blocking(move || w.list_related_outfits(show_all, search))
        .await
        .map_err(|e| e.to_string())?
}

#[tauri::command]
pub fn apply_related_outfit(
    worker: State<'_, AppWorker>,
    set_type: i32,
) -> Result<AppSnapshotDto, String> {
    worker.apply_related_outfit(set_type)
}

#[tauri::command]
pub fn list_diy(worker: State<'_, AppWorker>) -> Result<Vec<DiyGarmentDto>, String> {
    worker.list_diy()
}

#[tauri::command]
pub fn rename_diy(
    worker: State<'_, AppWorker>,
    id: i32,
    name: String,
) -> Result<AppSnapshotDto, String> {
    worker.rename_diy(id, name)
}

#[tauri::command]
pub fn delete_diy(worker: State<'_, AppWorker>, id: i32) -> Result<AppSnapshotDto, String> {
    worker.delete_diy(id)
}

#[tauri::command]
pub fn import_resources(
    worker: State<'_, AppWorker>,
    paths: Vec<String>,
) -> Result<ImportSummaryDto, String> {
    worker.import_resources(paths)
}

#[tauri::command]
pub fn import_resource_files(
    worker: State<'_, AppWorker>,
    files: Vec<crate::dto::UploadedResourceFileDto>,
) -> Result<ImportSummaryDto, String> {
    worker.import_resource_files(files)
}

#[tauri::command]
pub fn list_overrides(worker: State<'_, AppWorker>) -> Result<Vec<String>, String> {
    worker.list_overrides()
}

#[tauri::command]
pub fn restore_override(
    worker: State<'_, AppWorker>,
    code: String,
) -> Result<AppSnapshotDto, String> {
    worker.restore_override(code)
}

#[tauri::command]
pub fn get_resource_summary(worker: State<'_, AppWorker>) -> Result<ResourceSummaryDto, String> {
    worker.resource_summary()
}

#[tauri::command]
pub fn clear_temp_cache(worker: State<'_, AppWorker>) -> Result<u64, String> {
    worker.clear_temp_cache()
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn list_studio_projects(worker: State<'_, AppWorker>) -> Result<Vec<StudioProjectDto>, String> {
    worker.list_studio_projects()
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn create_studio_project(
    worker: State<'_, AppWorker>,
    name: String,
    part: String,
    sex: i32,
) -> Result<StudioProjectDto, String> {
    worker.create_studio_project(name, part, sex)
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn save_studio_canvas_png(
    worker: State<'_, AppWorker>,
    project_dir: String,
    filename: String,
    bytes: Vec<u8>,
    overwrite: Option<bool>,
) -> Result<String, String> {
    worker.save_studio_canvas_png(project_dir, filename, bytes, overwrite.unwrap_or(false))
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn open_external_editor(worker: State<'_, AppWorker>, path: String) -> Result<String, String> {
    worker.open_external_editor(path)
}

#[tauri::command]
pub fn open_folder(worker: State<'_, AppWorker>, path: String) -> Result<(), String> {
    worker.open_folder(path)
}

#[tauri::command]
pub fn save_preview_png(
    worker: State<'_, AppWorker>,
    small: bool,
    direction: i32,
    elapsed: i64,
) -> Result<String, String> {
    worker.save_preview_png(small, direction, elapsed)
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn list_official_templates(
    worker: State<'_, AppWorker>,
) -> Result<Vec<OfficialTemplateDto>, String> {
    worker.list_official_templates()
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn load_official_template(
    worker: State<'_, AppWorker>,
    filename: String,
    mode: Option<String>,
) -> Result<DecodedAseTemplateDto, String> {
    worker.load_official_template(filename, mode)
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn load_studio_project(
    worker: State<'_, AppWorker>,
    project_dir: String,
) -> Result<DecodedAseTemplateDto, String> {
    worker.load_studio_project(project_dir)
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn import_garment_to_studio(
    worker: State<'_, AppWorker>,
    garment_id: i32,
    mode: Option<String>,
) -> Result<DecodedAseTemplateDto, String> {
    worker.import_garment_to_studio(garment_id, mode)
}

#[cfg(feature = "studio")]
#[tauri::command]
pub fn publish_studio_garment(
    worker: State<'_, AppWorker>,
    req: crate::dto::StudioPublishRequestDto,
) -> Result<crate::dto::StudioPublishResultDto, String> {
    worker.publish_studio_garment(req)
}
