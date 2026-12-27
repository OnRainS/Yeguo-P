export interface GarmentDto {
  id: number;
  serial: number;
  sex: number;
  part: string;
  name: string;
  unavailable: boolean;
  unverified: boolean;
  isFavorite: boolean;
  isEquipped: boolean;
}

export interface OutfitDto {
  slots: number[];
  sex: number;
  face: number;
  variants: number[];
}

export interface EquippedSlotDto {
  slotIndex: number;
  part: string;
  serial: number;
  sex: number;
  garmentId: number | null;
  name: string | null;
}

export interface StorageInfoDto {
  installationRoot: string;
  activeDataRoot: string;
  resourceRoot: string;
  sourceRoot: string;
  webviewCacheDir: string;
  logsDir: string;
  pluginsDir: string;
  projectsDir: string;
}

export interface AppSnapshotDto {
  outfit: OutfitDto;
  equipped: EquippedSlotDto[];
  shareCode: string | null;
  plainCode: string | null;
  totalGarments: number;
  favoriteCount: number;
  wardrobeCount: number;
  diyCount: number;
  previewRevision: number;
  storage: StorageInfoDto;
}

export type SexFilter = "all" | "female" | "male" | "universal";
export type SortOrder = "idAsc" | "idDesc" | "nameAsc" | "nameDesc";

export interface CatalogFilterDto {
  favoritesOnly: boolean;
  part: string | null;
  search: string | null;
  sex: SexFilter;
  order: SortOrder;
}

export interface WardrobeEntryDto {
  id: string;
  name: string;
  outfit: OutfitDto;
  savedAtUtc: string;
  shareCode: string | null;
}

export interface WardrobeImportResultDto {
  imported: number;
  duplicates: number;
  invalid: number;
}

export interface RelatedOutfitDto {
  name: string;
  setType: number;
  slots: number[];
  serials: number[];
  sexes: number[];
  ids: number[];
  matchedCount: number;
  totalCount: number;
}

export interface DiyGarmentDto {
  id: number;
  serial: number;
  sex: number;
  part: string;
  name: string;
  ygCode: string;
  runtimeCode: string;
}

export interface ImportSummaryDto {
  imported: number;
  registered: number;
  failed: number;
  messages: string[];
}

export interface ResourceSummaryDto {
  totalGarments: number;
  availableGarments: number;
  unavailableGarments: number;
  unverifiedGarments: number;
  diyCount: number;
  overrideCount: number;
  resourcesBytes: number;
  userDataBytes: number;
  cacheBytes: number;
  logsBytes: number;
}

export interface ResourceSyncStateDto {
  running: boolean;
  kind: string;
  message: string;
  completed: number;
  total: number;
  downloaded: number;
  failed: number;
  done: boolean;
  error: string | null;
}

export interface VisualDomainSummaryDto {
  domain: string;
  label: string;
  cached: number;
  total: number;
}

export interface VisualReserveSummaryDto {
  manifestReady: boolean;
  hasFurniConfig: boolean;
  hasPropConfig: boolean;
  totalCached: number;
  totalAvailable: number;
  domains: VisualDomainSummaryDto[];
}

export interface StudioProjectDto {
  name: string;
  path: string;
  part: string;
  sex: number;
  modifiedMs: number;
}

export interface ExternalThemeFileDto {
  filename: string;
  content: string;
}

export interface OfficialTemplateDto {
  filename: string;
  part: string;
  sex: number;
  label: string;
}

export interface DecodedAseLayerDto {
  name: string;
  visible: boolean;
  rgba: number[];
}

export interface DecodedAseFrameDto {
  durationMs: number;
  layers: DecodedAseLayerDto[];
}

export interface DecodedAseTemplateDto {
  name: string;
  part: string;
  width: number;
  height: number;
  frames: DecodedAseFrameDto[];
}

export interface LightServerDto {
  id: string;
  label: string;
  url: string;
}

export interface LightStatusDto {
  executablePath: string | null;
  servers: LightServerDto[];
  privateBridgeState: string;
  lightDataDir: string;
  ruffleAvailable: boolean;
  ruffleVersion: string;
  ruffleUrl: string | null;
}

export interface StudioPublishLayerDto {
  name: string;
  visible: boolean;
  rgbaBase64: string;
}

export interface StudioPublishRequestDto {
  name: string;
  part: string;
  sex: number;
  width: number;
  height: number;
  layers: StudioPublishLayerDto[];
  generateActionPoses: boolean;
  wearImmediately: boolean;
  exportPackage: boolean;
  overwrite?: boolean;
}

export interface StudioPublishResultDto {
  snapshot: AppSnapshotDto;
  garmentId: number;
  garmentName: string;
  packagePath: string | null;
  generatedFrames: number;
  overwritten: boolean;
  actionPoseNote: string | null;
}

export interface LightDressEntryDto {
  name: string;
  shareCode: string;
}

export interface BridgeErrorDto {
  code: string;
  message: string;
  recoverable: boolean;
}

export interface BridgeHandlerSelectionDto {
  cookie: string;
  resource: string;
  response: string;
}

export interface BridgeEventRecordDto {
  timestampMs: number;
  event: {
    type: string;
    session?: string;
    host?: string;
    channel?: string | null;
    code?: string;
  };
}

export interface LightAppearanceStateDto {
  actorId: number;
  generation: number;
  originalSlots: number[];
  effectiveSlots: number[];
}

export interface LightBridgeSnapshotDto {
  connectionGeneration: number;
  running: boolean;
  canApplyLocalOutfit: boolean;
  actorId: number | null;
  actorName: string | null;
  originalSlots: number[] | null;
  effectiveSlots: number[] | null;
  lastError: BridgeErrorDto | null;
}

export interface SoftwareUpdateSnapshotDto {
  currentVersion: string;
  installed: boolean;
  stage:
    | "idle"
    | "checking"
    | "downloading"
    | "ready"
    | "current"
    | "failed"
    | "unmanaged";
  latest: string | null;
  progress: number;
  error: string | null;
  canApply: boolean;
  downloadUrl: string | null;
}

export type NavTab =
  | "catalog"
  | "sets"
  | "favorites"
  | "wardrobe"
  | "diy"
  | "studio"
  | "light"
  | "resources"
  | "guide"
  | "appearance"
  | "plugins"
  | "settings";

export const PART_TABS: Array<{ id: string; label: string }> = [
  { id: "all", label: "全部" },
  { id: "cset", label: "套装" },
  { id: "hair", label: "发型" },
  { id: "clot", label: "上衣" },
  { id: "pant", label: "下装" },
  { id: "coat", label: "外套" },
  { id: "hats", label: "帽子" },
  { id: "bear", label: "饰品" },
  { id: "glas", label: "眼镜" },
  { id: "mask", label: "面具" },
  { id: "wing", label: "翅膀" },
];

export const PART_LABELS: Record<string, string> = Object.fromEntries(
  PART_TABS.map((p) => [p.id, p.label]),
);

export function sexLabel(sex: number): string {
  if (sex === 1) return "男";
  if (sex === 2) return "女";
  return "通用";
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024)
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}
