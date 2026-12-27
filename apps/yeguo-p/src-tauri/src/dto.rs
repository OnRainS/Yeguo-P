use serde::{Deserialize, Serialize};
use yeguo_appearance::Outfit;
use yeguo_catalog::{SexFilter, SortOrder};
use yeguo_diy_core::PARTS;
use yeguo_p_catalog::Garment;
use yeguo_wardrobe::Entry;

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct GarmentDto {
    pub id: i32,
    pub serial: i32,
    pub sex: i32,
    pub part: String,
    pub name: String,
    pub unavailable: bool,
    pub unverified: bool,
    pub is_favorite: bool,
    pub is_equipped: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OutfitDto {
    pub slots: [i32; 10],
    pub sex: i32,
    pub face: i32,
    pub variants: [i32; 10],
}

impl From<&Outfit> for OutfitDto {
    fn from(o: &Outfit) -> Self {
        Self {
            slots: o.slots,
            sex: o.sex,
            face: o.face,
            variants: o.variants,
        }
    }
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct EquippedSlotDto {
    pub slot_index: usize,
    pub part: String,
    pub serial: i32,
    pub sex: i32,
    pub garment_id: Option<i32>,
    pub name: Option<String>,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StorageInfoDto {
    pub installation_root: String,
    pub active_data_root: String,
    pub resource_root: String,
    pub source_root: String,
    pub webview_cache_dir: String,
    pub logs_dir: String,
    pub plugins_dir: String,
    pub projects_dir: String,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct AppSnapshotDto {
    pub outfit: OutfitDto,
    pub equipped: Vec<EquippedSlotDto>,
    pub share_code: Option<String>,
    pub plain_code: Option<String>,
    pub total_garments: usize,
    pub favorite_count: usize,
    pub wardrobe_count: usize,
    pub diy_count: usize,
    pub preview_revision: u64,
    pub storage: StorageInfoDto,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct CatalogFilterDto {
    pub favorites_only: bool,
    pub part: Option<String>,
    pub search: Option<String>,
    pub sex: String,
    pub order: String,
}

impl CatalogFilterDto {
    pub fn sex_filter(&self) -> SexFilter {
        match self.sex.as_str() {
            "female" => SexFilter::Female,
            "male" => SexFilter::Male,
            "universal" => SexFilter::Universal,
            _ => SexFilter::All,
        }
    }

    pub fn sort_order(&self) -> SortOrder {
        match self.order.as_str() {
            "idDesc" => SortOrder::IdDescending,
            "nameAsc" => SortOrder::NameAscending,
            "nameDesc" => SortOrder::NameDescending,
            _ => SortOrder::IdAscending,
        }
    }
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct WardrobeEntryDto {
    pub id: String,
    pub name: String,
    pub outfit: OutfitDto,
    pub saved_at_utc: String,
    pub share_code: Option<String>,
}

impl From<&Entry> for WardrobeEntryDto {
    fn from(e: &Entry) -> Self {
        Self {
            id: e.id.clone(),
            name: e.name.clone(),
            outfit: OutfitDto::from(&e.outfit),
            saved_at_utc: e.saved_at_utc.clone(),
            share_code: e.outfit.share(true),
        }
    }
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct WardrobeImportResultDto {
    pub imported: usize,
    pub duplicates: usize,
    pub invalid: usize,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct RelatedOutfitDto {
    pub name: String,
    pub set_type: i32,
    pub slots: Vec<i32>,
    pub serials: Vec<i32>,
    pub sexes: Vec<i32>,
    pub ids: Vec<i32>,
    pub matched_count: usize,
    pub total_count: usize,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DiyGarmentDto {
    pub id: i32,
    pub serial: i32,
    pub sex: i32,
    pub part: String,
    pub name: String,
    pub yg_code: String,
    pub runtime_code: String,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImportSummaryDto {
    pub imported: usize,
    pub registered: usize,
    pub failed: usize,
    pub messages: Vec<String>,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ResourceSummaryDto {
    pub total_garments: usize,
    pub available_garments: usize,
    pub unavailable_garments: usize,
    pub unverified_garments: usize,
    pub diy_count: usize,
    pub override_count: usize,
    pub resources_bytes: u64,
    pub user_data_bytes: u64,
    pub cache_bytes: u64,
    pub logs_bytes: u64,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StudioProjectDto {
    pub name: String,
    pub path: String,
    pub part: String,
    pub sex: i32,
    pub modified_ms: u64,
}

#[cfg(feature = "themes")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ExternalThemeFileDto {
    pub filename: String,
    pub content: String,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OfficialTemplateDto {
    pub filename: String,
    pub part: String,
    pub sex: i32,
    pub label: String,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DecodedAseLayerDto {
    pub name: String,
    pub visible: bool,
    pub rgba: Vec<u8>,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DecodedAseFrameDto {
    pub duration_ms: u32,
    pub layers: Vec<DecodedAseLayerDto>,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DecodedAseTemplateDto {
    pub name: String,
    pub part: String,
    pub width: u32,
    pub height: u32,
    pub frames: Vec<DecodedAseFrameDto>,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct UploadedResourceFileDto {
    pub filename: String,
    pub bytes_base64: String,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StudioPublishLayerDto {
    pub name: String,
    pub visible: bool,
    pub rgba_base64: String,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StudioPublishRequestDto {
    pub name: String,
    pub part: String,
    pub sex: i32,
    pub width: u32,
    pub height: u32,
    pub layers: Vec<StudioPublishLayerDto>,
    pub generate_action_poses: bool,
    pub wear_immediately: bool,
    pub export_package: bool,
    #[serde(default)]
    pub overwrite: bool,
}

#[cfg(feature = "studio")]
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StudioPublishResultDto {
    pub snapshot: AppSnapshotDto,
    pub garment_id: i32,
    pub garment_name: String,
    pub package_path: Option<String>,
    pub generated_frames: u32,
    pub overwritten: bool,
    pub action_pose_note: Option<String>,
}

pub fn build_equipped_slots(outfit: &Outfit, catalog: &[Garment]) -> Vec<EquippedSlotDto> {
    let resolved = yeguo_p_catalog::resolve_equipped(outfit, catalog);
    PARTS
        .iter()
        .enumerate()
        .map(|(i, part)| {
            let g = resolved[i];
            EquippedSlotDto {
                slot_index: i,
                part: (*part).to_owned(),
                serial: outfit.slots[i],
                sex: outfit.variants[i],
                garment_id: g.map(|x| x.id),
                name: g.map(|x| x.name.clone()),
            }
        })
        .collect()
}

pub fn is_garment_equipped(outfit: &Outfit, g: &Garment) -> bool {
    let Some(slot_index) = PARTS.iter().position(|p| *p == g.part) else {
        return false;
    };
    if outfit.slots[slot_index] != g.serial {
        return false;
    }
    let worn_sex = if outfit.variants[slot_index] != 0 {
        outfit.variants[slot_index]
    } else {
        outfit.sex
    };
    g.sex == 0 || g.sex == worn_sex
}
