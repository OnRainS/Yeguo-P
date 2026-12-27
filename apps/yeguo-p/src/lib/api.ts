import { invoke } from "@tauri-apps/api/core";
import type {
  AppSnapshotDto,
  CatalogFilterDto,
  DecodedAseTemplateDto,
  DiyGarmentDto,
  ExternalThemeFileDto,
  GarmentDto,
  ImportSummaryDto,
  LightAppearanceStateDto,
  LightBridgeSnapshotDto,
  OfficialTemplateDto,
  RelatedOutfitDto,
  ResourceSummaryDto,
  ResourceSyncStateDto,
  SoftwareUpdateSnapshotDto,
  StudioProjectDto,
  StudioPublishRequestDto,
  StudioPublishResultDto,
  VisualReserveSummaryDto,
  WardrobeEntryDto,
  WardrobeImportResultDto,
} from "./types";

const isWindows =
  typeof navigator !== "undefined" && navigator.userAgent.includes("Windows");

const PROTOCOL_BASE = isWindows ? "http://yeguo.localhost" : "yeguo://localhost";

export function isTauriRuntime(): boolean {
  return typeof window !== "undefined" && "__TAURI_INTERNALS__" in window;
}

export function parseConflictMessage(err: unknown): string | null {
  const text = String(err ?? "");
  const idx = text.indexOf("CONFLICT::");
  if (idx < 0) return null;
  return text.slice(idx + "CONFLICT::".length).trim() || "存在同名文件，是否覆盖？";
}

export function thumbUrl(id: number, size = 0): string {
  if (size <= 0) {
    return `${PROTOCOL_BASE}/thumb/${id}?native=1`;
  }
  return `${PROTOCOL_BASE}/thumb/${id}?w=${size}&h=${size}`;
}

export const expressionUrl = (sex: number, face: number) =>
  `${PROTOCOL_BASE}/expression/${face}?sex=${sex}`;

export function previewUrl(
  small: boolean,
  direction: number,
  revision: number,
  elapsedMs = 0,
): string {
  const base = `${PROTOCOL_BASE}/preview?small=${small ? 1 : 0}&dir=${direction}&v=${revision}`;
  return elapsedMs > 0 ? `${base}&t=${elapsedMs}` : base;
}

export function wardrobeThumbUrl(id: string): string {
  return `${PROTOCOL_BASE}/wardrobe/${encodeURIComponent(id)}`;
}

export function setPreviewUrl(setType: number): string {
  return `${PROTOCOL_BASE}/set/${setType}`;
}

export function templatePreviewUrl(filename: string): string {
  return `${PROTOCOL_BASE}/template-preview/${encodeURIComponent(filename)}`;
}

export function projectPreviewUrl(projectDir: string, rev = 0): string {
  return `${PROTOCOL_BASE}/project-preview?dir=${encodeURIComponent(projectDir)}&v=${rev}`;
}

export const api = {
  backendPlugins: () => invoke<Array<{ id: string; configured: boolean; enabled: boolean }>>("backend_plugins"),
  setBackendPlugin: (id: string, enabled: boolean) => invoke<void>("set_backend_plugin", { id, enabled }),
  catalogColors: () => invoke<{available: number[]; colors: Record<number, string>; icons: Record<string,string>}>("catalog_colors"),
  getSnapshot: () => invoke<AppSnapshotDto>("get_snapshot"),
  filterCatalog: (filter: CatalogFilterDto) =>
    invoke<GarmentDto[]>("filter_catalog", { filter }),
  wearGarment: (id: number) => invoke<AppSnapshotDto>("wear_garment", { id }),
  unequipSlot: (slotIndex: number) =>
    invoke<AppSnapshotDto>("unequip_slot", { slotIndex }),
  resetOutfit: () => invoke<AppSnapshotDto>("reset_outfit"),
  setModel: (sex: number, face: number) =>
    invoke<AppSnapshotDto>("set_model", { sex, face }),
  undoOutfit: () => invoke<AppSnapshotDto>("undo_outfit"),
  redoOutfit: () => invoke<AppSnapshotDto>("redo_outfit"),
  toggleFavorite: (id: number) => invoke<boolean>("toggle_favorite", { id }),
  listWardrobe: () => invoke<WardrobeEntryDto[]>("list_wardrobe"),
  saveWardrobe: (name: string, overwrite: boolean) =>
    invoke<WardrobeEntryDto>("save_wardrobe", { name, overwrite }),
  renameWardrobe: (id: string, name: string) =>
    invoke<void>("rename_wardrobe", { id, name }),
  deleteWardrobe: (id: string) => invoke<void>("delete_wardrobe", { id }),
  exportWardrobeJson: () => invoke<string>("export_wardrobe_json"),
  importWardrobeJson: (json: string) =>
    invoke<WardrobeImportResultDto>("import_wardrobe_json", { json }),
  applyWardrobe: (id: string) =>
    invoke<AppSnapshotDto>("apply_wardrobe", { id }),
  applyShareCode: (code: string) =>
    invoke<AppSnapshotDto>("apply_share_code", { code }),
  refreshCatalog: () => invoke<AppSnapshotDto>("refresh_catalog"),
  listRelatedOutfits: (showAll: boolean, search: string | null) =>
    invoke<RelatedOutfitDto[]>("list_related_outfits", { showAll, search }),
  applyRelatedOutfit: (setType: number) =>
    invoke<AppSnapshotDto>("apply_related_outfit", { setType }),
  listDiy: () => invoke<DiyGarmentDto[]>("list_diy"),
  renameDiy: (id: number, name: string) =>
    invoke<AppSnapshotDto>("rename_diy", { id, name }),
  deleteDiy: (id: number) => invoke<AppSnapshotDto>("delete_diy", { id }),
  importResources: (paths: string[]) =>
    invoke<ImportSummaryDto>("import_resources", { paths }),
  importResourceFiles: (
    files: Array<{ filename: string; bytesBase64: string }>,
  ) => invoke<ImportSummaryDto>("import_resource_files", { files }),
  listOverrides: () => invoke<string[]>("list_overrides"),
  restoreOverride: (code: string) =>
    invoke<AppSnapshotDto>("restore_override", { code }),
  getResourceSummary: () => invoke<ResourceSummaryDto>("get_resource_summary"),
  clearTempCache: () => invoke<number>("clear_temp_cache"),
  listStudioProjects: () => invoke<StudioProjectDto[]>("list_studio_projects"),
  createStudioProject: (name: string, part: string, sex: number) =>
    invoke<StudioProjectDto>("create_studio_project", { name, part, sex }),
  saveStudioCanvasPng: (
    projectDir: string,
    filename: string,
    bytes: number[],
    overwrite = false,
  ) =>
    invoke<string>("save_studio_canvas_png", {
      projectDir,
      filename,
      bytes,
      overwrite,
    }),
  openExternalEditor: (path: string) =>
    invoke<string>("open_external_editor", { path }),
  openFolder: (path: string) => invoke<void>("open_folder", { path }),
  savePreviewPng: (small: boolean, direction: number, elapsed: number) =>
    invoke<string>("save_preview_png", { small, direction, elapsed }),
  listExternalThemes: () =>
    invoke<ExternalThemeFileDto[]>("list_external_themes"),
  installExternalTheme: (filename: string, content: string) =>
    invoke<void>("install_external_theme", { filename, content }),
  listOfficialTemplates: () =>
    invoke<OfficialTemplateDto[]>("list_official_templates"),
  loadOfficialTemplate: (filename: string, mode?: "static" | "animated") =>
    invoke<DecodedAseTemplateDto>("load_official_template", { filename, mode }),
  loadStudioProject: (projectDir: string) =>
    invoke<DecodedAseTemplateDto>("load_studio_project", { projectDir }),
  importGarmentToStudio: (
    garmentId: number,
    mode?: "static" | "animated",
  ) =>
    invoke<DecodedAseTemplateDto>("import_garment_to_studio", {
      garmentId,
      mode,
    }),
  publishStudioGarment: (req: StudioPublishRequestDto) =>
    invoke<StudioPublishResultDto>("publish_studio_garment", { req }),
  getLightBridgeState: () =>
    invoke<LightBridgeSnapshotDto>("get_light_bridge_state"),
  lightBridgeReadAppearance: () =>
    invoke<LightAppearanceStateDto>("light_bridge_read_appearance"),
  lightBridgeApplyLocalOutfit: (slots: number[]) =>
    invoke<LightBridgeSnapshotDto>("light_bridge_apply_local_outfit", { slots }),
  lightBridgeRestoreOriginal: () =>
    invoke<LightBridgeSnapshotDto>("light_bridge_restore_original"),
  lightEmbedOpen: (url: string, x: number, y: number, w: number, h: number) =>
    invoke<void>("light_embed_open", { url, x, y, w, h }),
  lightEmbedBounds: (x: number, y: number, w: number, h: number) =>
    invoke<void>("light_embed_bounds", { x, y, w, h }),
  lightEmbedSetVisible: (visible: boolean) =>
    invoke<void>("light_embed_set_visible", { visible }),
  lightEmbedReload: () => invoke<void>("light_embed_reload"),
  lightEmbedClose: () => invoke<void>("light_embed_close"),
  getResourceSyncState: () =>
    invoke<ResourceSyncStateDto>("get_resource_sync_state"),
  cancelResourceSync: () => invoke<void>("cancel_resource_sync"),
  getVisualDomainsSummary: (refreshManifest = false) =>
    invoke<VisualReserveSummaryDto>("get_visual_domains_summary", {
      refreshManifest,
    }),
  startCostumeSync: (download: boolean, fullAudit: boolean) =>
    invoke<void>("start_costume_sync", { download, fullAudit }),
  startVisualSync: (domains: string[]) =>
    invoke<void>("start_visual_sync", { domains }),
  getSoftwareUpdateState: () =>
    invoke<SoftwareUpdateSnapshotDto>("get_software_update_state"),
  checkSoftwareUpdate: (manual = true) =>
    invoke<SoftwareUpdateSnapshotDto>("check_software_update", { manual }),
  applySoftwareUpdate: () => invoke<void>("apply_software_update"),
};
