import { SetsView } from "./SetsView";
import { memo, useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Check,
  Copy,
  Crown,
  Feather,
  Footprints,
  Gem,
  Glasses,
  Heart,
  Layers,
  LayoutGrid,
  List,
  PackageOpen,
  Paintbrush,
  Scissors,
  Search,
  Shirt,
  Sparkles,
  Trash2,
  Upload,
  VenetianMask,
  Wind,
  X,
} from "lucide-react";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { api, thumbUrl } from "@/lib/api";
import { cn } from "@/lib/cn";
import { prefetchImages } from "@/lib/imageLoader";
import { PaginationBar } from "@/components/PaginationBar";
import { ProgressiveCardImage } from "@/components/ProgressiveCardImage";
import {
  YgPopoverRoot, YgPopoverTrigger, YgPopoverContent,
  YgSelect,
  YgToggleGroup,
  YgToggleItem,
  YgTooltip,
} from "@/components/ui/Primitives";
import {
  PART_LABELS,
  PART_TABS,
  sexLabel,
  type GarmentDto,
  type NavTab,
  type OutfitDto,
  type SexFilter,
  type SortOrder,
} from "@/lib/types";

interface CatalogViewProps {
  refreshing: boolean;
  setsMode: boolean;
  diyOnly: boolean;
  diyIds: Set<number>;
  diyCount: number;
  onImportDiyFiles: (files: FileList | File[]) => Promise<void>;
  onOpenShowcaseImport: () => void;
  onDeleteDiy: (id: number, name: string) => Promise<void>;
  previewRevision: number;
  onApplySet: (setType: number, name: string) => void;
  active: boolean;
  favoritesOnly: boolean;
  enabledPlugins: Record<NavTab, boolean>;
  favoriteCount: number;
  onSelectTab: (tab: NavTab) => void;
  items: GarmentDto[];
  outfit: OutfitDto | null;
  equippedIds: Set<number>;
  loading: boolean;
  search: string;
  onSearchChange: (v: string) => void;
  part: string;
  onPartChange: (v: string) => void;
  sex: SexFilter;
  onSexChange: (v: SexFilter) => void;
  order: SortOrder;
  onOrderChange: (v: SortOrder) => void;
  onWear: (id: number) => void;
  onToggleFavorite: (id: number) => void;
  onImportToCanvas: (item: GarmentDto, mode: "static" | "animated") => void;
  onCopyText: (text: string, label: string) => void;
  searchInputRef: React.RefObject<HTMLInputElement | null>;
}

const SEX_SELECT_OPTIONS: Array<{ value: SexFilter; label: string }> = [
  { value: "all", label: "全部性别" },
  { value: "female", label: "女装" },
  { value: "male", label: "男装" },
  { value: "universal", label: "通用" },
];

const SORT_OPTIONS: Array<{ value: SortOrder; label: string }> = [
  { value: "idAsc", label: "默认排序" },
  { value: "idDesc", label: "最新编号" },
  { value: "nameAsc", label: "名称 A→Z" },
  { value: "nameDesc", label: "名称 Z→A" },
];

const PART_ICONS: Record<string, typeof Shirt> = {
  all: Layers,
  cset: Sparkles,
  hair: Scissors,
  clot: Shirt,
  pant: Footprints,
  coat: Wind,
  hats: Crown,
  bear: Gem,
  glas: Glasses,
  mask: VenetianMask,
  wing: Feather,
};

const SWATCHES = ["#24242b","#979ba4","#fff","#946442","#e4444d","#ff913d","#f8d64a","#4cac69","#45caca","#4a87e7","#9761cc","#ff91ba"];
const COLOR_OPTIONS = [
  { value: "all", label: "色系", swatch: "conic-gradient(#e4444d,#f8d64a,#4cac69,#45caca,#4a87e7,#9761cc,#ff91ba,#e4444d)" },
  ...Array.from("黑灰白棕红橙黄绿青蓝紫粉", (value, i) => ({value, label: value + "色", swatch: SWATCHES[i]})),
  { value: "unknown", label: "未识别" },
];

function ColorPicker({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  const [open, setOpen] = useState(false);
  const current = COLOR_OPTIONS.find(option => option.value === value) ?? COLOR_OPTIONS[0];
  const active = value !== "all";
  return (
    <div className="flex items-center">
      <YgPopoverRoot open={open} onOpenChange={setOpen}>
        <YgPopoverTrigger asChild>
          <button
            type="button"
            aria-label="按服装主色筛选"
            title={current.label}
            className={cn(
              "flex h-8.5 cursor-pointer items-center gap-1.5 rounded-lg px-2 text-xs whitespace-nowrap transition-colors",
              active
                ? "bg-accent-soft font-medium text-accent"
                : "text-secondary hover:bg-subtle hover:text-foreground",
            )}
          >
            <span className="size-3.5 rounded-full border border-black/15" style={{background: current.swatch}}/>
            <span>{current.label}</span>
          </button>
        </YgPopoverTrigger>
        <YgPopoverContent align="center" className="grid grid-cols-4 gap-2">
          {COLOR_OPTIONS.slice(1,-1).map(option => (
            <button key={option.value} title={option.label} aria-label={option.label} aria-pressed={value === option.value}
              className="size-8 cursor-pointer rounded-full border border-black/15 hover:ring-2 hover:ring-accent/50 aria-pressed:ring-2 aria-pressed:ring-accent aria-pressed:ring-offset-2"
              style={{background: option.swatch}} onClick={() => { onChange(option.value); setOpen(false); }} />
          ))}
          {["all", "unknown"].map(key => (
            <button key={key} aria-pressed={value === key} className="col-span-2 cursor-pointer rounded-lg py-1.5 text-xs hover:bg-subtle aria-pressed:bg-accent-soft"
              onClick={() => { onChange(key); setOpen(false); }}>{key === "all" ? "全部色系" : "未识别"}</button>
          ))}
        </YgPopoverContent>
      </YgPopoverRoot>
      {active && (
        <button
          type="button"
          onClick={() => onChange("all")}
          aria-label="清除色系筛选"
          title="清除色系筛选"
          className="-ml-1 flex size-6 cursor-pointer items-center justify-center rounded-md text-muted transition-colors hover:bg-subtle hover:text-foreground"
        >
          <X className="size-3" />
        </button>
      )}
    </div>
  );
}

const PART_INDEX: Record<string, number> = {
  cset: 0,
  hair: 1,
  clot: 2,
  pant: 3,
  coat: 4,
  hats: 5,
  bear: 6,
  glas: 7,
  mask: 8,
  wing: 9,
};

const GRID_CARD_MIN_W = 96;
const GRID_CARD_TARGET_H = 98;
const GRID_GAP = 8;
const LIST_ROW_H = 54;
const LIST_GAP = 6;

export function CatalogView({
  refreshing, setsMode, diyOnly, diyIds, diyCount, onImportDiyFiles, onOpenShowcaseImport, onDeleteDiy, previewRevision, onApplySet,
  active,
  favoritesOnly,
  enabledPlugins,
  favoriteCount,
  onSelectTab,
  items,
  equippedIds,
  loading,
  search,
  onSearchChange,
  part,
  onPartChange,
  sex,
  onSexChange,
  order,
  onOrderChange,
  onWear,
  onToggleFavorite,
  onImportToCanvas,
  onCopyText,
  searchInputRef,
}: CatalogViewProps) {
  const reducedMotion = useReducedMotion();
  const viewportRef = useRef<HTMLDivElement | null>(null);
  const [viewMode, setViewMode] = useState<"grid" | "list">("grid");
  const [dragOverDiy, setDragOverDiy] = useState(false);
  const diyInputRef = useRef<HTMLInputElement | null>(null);
  const [grid, setGrid] = useState({
    cols: 5,
    rows: 4,
    rowHeight: 132,
    colWidth: 130,
  });
  const [page, setPage] = useState(1);
  const [direction, setDirection] = useState<1 | -1>(1);
  const [pageInput, setPageInput] = useState("1");
  const [hideUnavailable, setHideUnavailable] = useState(true);
  const [ctxMenu, setCtxMenu] = useState<{
    x: number;
    y: number;
    item: GarmentDto;
  } | null>(null);

  const searchTrimmed = search.trim();
  const showPersistentLabels = searchTrimmed.length > 0;

  const [samples, setSamples] = useState<Record<string, string>>({});
  const [color, setColor] = useState("all");
  const [colors, setColors] = useState<Record<number, string> | null>(null);
  const [colorFailed, setColorFailed] = useState(false);
  const [available, setAvailable] = useState<Set<number> | null>(null);
  const [setSearch, setSetSearch] = useState("");
  const [setPart, setSetPart] = useState("all");
  const [showAll, setShowAll] = useState(true);
  const query = setsMode ? setSearch : search;
  const changeQuery = setsMode ? setSetSearch : onSearchChange;
  const category = setsMode ? setPart : part;
  const changePart = setsMode ? setSetPart : onPartChange;
  const hasItems = items.length > 0 || setsMode;
  useEffect(() => {
    if (refreshing) {
      setColors(null);
      setAvailable(null);
      setColorFailed(false);
      return;
    }
    if (!hasItems || colors || colorFailed) return;
    let cancelled = false;
    const timer = window.setTimeout(() => {
      api.catalogColors()
        .then(result => {
          if (cancelled) return;
          setAvailable(new Set(result.available));
          setColors(result.colors);
          setSamples(result.icons);
        })
        .catch(() => { if (!cancelled) setColorFailed(true); });
    }, 320);
    return () => { cancelled = true; window.clearTimeout(timer); };
  }, [hasItems, colors, colorFailed, refreshing]);

  const visibleItems = useMemo(() => items.filter(g =>
    (!diyOnly || diyIds.has(g.id)) &&
    (diyOnly || !hideUnavailable || !g.unavailable) &&
    (color === "all" || (colors && (colors[g.id] ?? "unknown") === color))
  ), [items, diyOnly, diyIds, hideUnavailable, colors, color]);

  useEffect(() => {
    const el = viewportRef.current;
    if (!el) return;
    const measure = (w: number, h: number) => {
      if (w <= 0 || h <= 0) return;
      if (viewMode === "list") {
        const cols = w >= 600 ? 2 : 1;
        const rows = Math.max(
          3,
          Math.floor((h + LIST_GAP) / (LIST_ROW_H + LIST_GAP)),
        );
        const rawRowH = Math.floor((h - (rows - 1) * LIST_GAP) / rows);
        const rowHeight = Math.max(48, Math.min(62, rawRowH));
        const colWidth = Math.floor((w - (cols - 1) * LIST_GAP) / cols);
        setGrid((prev) =>
          prev.cols === cols &&
          prev.rows === rows &&
          prev.rowHeight === rowHeight &&
          prev.colWidth === colWidth
            ? prev
            : { cols, rows, rowHeight, colWidth },
        );
      } else {
        const cols = Math.max(
          3,
          Math.floor((w + GRID_GAP) / (GRID_CARD_MIN_W + GRID_GAP)),
        );
        const rows = Math.max(
          2,
          Math.floor((h + GRID_GAP) / ((h < 390 ? 86 : GRID_CARD_TARGET_H) + GRID_GAP)),
        );
        const rawRowH = Math.floor((h - (rows - 1) * GRID_GAP) / rows);
        const rowHeight = Math.max(82, Math.min(126, rawRowH));
        const colWidth = Math.floor((w - (cols - 1) * GRID_GAP) / cols);
        setGrid((prev) =>
          prev.cols === cols &&
          prev.rows === rows &&
          prev.rowHeight === rowHeight &&
          prev.colWidth === colWidth
            ? prev
            : { cols, rows, rowHeight, colWidth },
        );
      }
    };
    measure(el.clientWidth, el.clientHeight);
    const observer = new ResizeObserver((entries) => {
      for (const entry of entries) {
        measure(entry.contentRect.width, entry.contentRect.height);
      }
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, [viewMode]);

  const pageSize = grid.cols * grid.rows;
  const totalPages = Math.max(1, Math.ceil(visibleItems.length / pageSize));
  const safePage = Math.min(page, totalPages);

  useEffect(() => {
    setPage(1);
    setDirection(1);
    setPageInput("1");
  }, [favoritesOnly, part, sex, order, search, hideUnavailable, color, viewMode]);

  useEffect(() => {
    setPageInput(String(safePage));
  }, [safePage]);

  useEffect(() => {
    if (!ctxMenu) return;
    const close = () => setCtxMenu(null);
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") close();
    };
    window.addEventListener("click", close);
    window.addEventListener("keydown", onKey);
    return () => {
      window.removeEventListener("click", close);
      window.removeEventListener("keydown", onKey);
    };
  }, [ctxMenu]);

  const pageStart = (safePage - 1) * pageSize;
  const pageItems = useMemo(
    () => visibleItems.slice(pageStart, pageStart + pageSize),
    [visibleItems, pageStart, pageSize],
  );

  // Per-page AbortController cancels stale fetches immediately on rapid paging
  const [pageAbort, setPageAbort] = useState<AbortController>(
    () => new AbortController(),
  );
  const pageKey = `${favoritesOnly ? "fav" : "all"}-${viewMode}-${color}-${part}-${sex}-${order}-${hideUnavailable ? 1 : 0}-${search}:${safePage}`;

  useEffect(() => {
    const controller = new AbortController();
    setPageAbort(controller);

    const prefetchAbort = new AbortController();
    const timer = window.setTimeout(() => {
      if (!active || visibleItems.length === 0) return;
      const nextStart = safePage * pageSize;
      const prevStart = (safePage - 2) * pageSize;
      const urls: string[] = [];
      if (nextStart < visibleItems.length) {
        for (const item of visibleItems.slice(nextStart, nextStart + pageSize)) {
          urls.push(thumbUrl(item.id, 0));
        }
      }
      if (prevStart >= 0) {
        for (const item of visibleItems.slice(prevStart, prevStart + pageSize)) {
          urls.push(thumbUrl(item.id, 0));
        }
      }
      prefetchImages(urls, prefetchAbort.signal);
    }, 140);

    return () => {
      window.clearTimeout(timer);
      controller.abort();
      prefetchAbort.abort();
    };
  }, [pageKey, active, visibleItems, safePage, pageSize]);

  const goToPage = useCallback(
    (next: number) => {
      const clamped = Math.max(1, Math.min(totalPages, next));
      setPage((prev) => {
        if (clamped !== prev) {
          setDirection(clamped > prev ? 1 : -1);
        }
        return clamped;
      });
      setPageInput(String(clamped));
    },
    [totalPages],
  );

  const slideOffset = reducedMotion ? 0 : 8;
  const subTabs: Array<{ id: NavTab; label: string; count?: number }> = [
    { id: "catalog", label: "单品" },
    ...(enabledPlugins.sets ? [{ id: "sets" as const, label: "套装" }] : []),
    ...(enabledPlugins.favorites
      ? [{ id: "favorites" as const, label: "收藏", count: favoriteCount }]
      : []),
    ...(enabledPlugins.diy
      ? [{ id: "diy" as const, label: "自制", count: diyCount }]
      : []),
  ];

  const cardSpriteBox = useMemo(
    () => ({
      maxW: Math.max(60, grid.colWidth - 12),
      maxH: Math.max(
        60,
        grid.rowHeight - (showPersistentLabels ? 28 : 12),
      ),
      maxScale: 1,
    }),
    [grid.colWidth, grid.rowHeight, showPersistentLabels],
  );

  return (
    <section className="bento-card flex h-full min-w-0 flex-1 overflow-hidden rounded-[24px]">
      {/* Slim Left Pure Garment Category Rail (desktop >= 1080px) */}
      <aside
        className="hidden w-[124px] shrink-0 flex-col justify-between border-r border-line/65 bg-subtle/22 px-2 py-2.5 min-[1080px]:flex select-none"
        aria-label="服装部位分类"
      >
        <div
          className="scrollbar-none flex min-h-0 flex-1 flex-col gap-0.5 overflow-y-auto pr-0.5"
          style={{ overscrollBehavior: "contain" }}
        >
          {PART_TABS.map((tab) => {
            const Icon = PART_ICONS[tab.id] ?? Layers;
            const isSelected = category === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                aria-current={isSelected ? "true" : undefined}
                onClick={() => changePart(tab.id)}
                className={cn(
                  "relative flex h-10 w-full shrink-0 cursor-pointer items-center gap-2.5 rounded-[12px] px-2 text-[13px] transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-accent active:scale-[0.97]",
                  isSelected
                    ? "font-semibold text-accent"
                    : "font-medium text-secondary hover:bg-subtle/80 hover:text-foreground",
                )}
              >
                {isSelected && (
                  <motion.span
                    layoutId="catalog-part-pill"
                    transition={{ type: "spring", duration: 0.26, bounce: 0 }}
                    className="absolute inset-0 rounded-[12px] bg-accent-soft"
                  />
                )}
                {tab.id !== "all" && samples[tab.id] ? (
                  <span className="relative z-10 flex size-8 shrink-0 items-center justify-center">
                    <img
                      className="pixelated max-h-8 max-w-8 object-contain saturate-[.78]"
                      src={samples[tab.id]}
                      alt=""
                    />
                  </span>
                ) : (
                  <span className="relative z-10 flex size-8 shrink-0 items-center justify-center">
                    <Icon
                      className={cn(
                        "size-4.5 shrink-0",
                        isSelected ? "text-accent" : "text-muted",
                      )}
                      strokeWidth={isSelected ? 2 : 1.7}
                      aria-hidden="true"
                    />
                  </span>
                )}
                <span className="relative z-10 min-w-0 flex-1 truncate text-start">
                  {tab.label}
                </span>
              </button>
            );
          })}
        </div>

      </aside>

      {/* Main Catalog Area */}
      <div className="flex h-full min-w-0 flex-1 flex-col px-4 pt-3 pb-2.5 min-[1180px]:px-5 min-[1180px]:pt-3.5 min-[1180px]:pb-3">
        {/* Minimalist Single-Row Reference-1 Toolbar */}
        <header className="shrink-0 space-y-2 pb-2.5">
          <div className="flex flex-wrap items-center gap-1.5">
            {/* Contextual sub-tabs inside 图鉴 */}
            <div
              className="flex h-8.5 shrink-0 items-center gap-0.5 rounded-[11px] bg-subtle p-0.5"
              role="tablist"
              aria-label="图鉴视图切换"
            >
              {subTabs.map((t) => {
                const isCurrent =
                  (t.id === "sets" && setsMode) ||
                  (t.id === "diy" && diyOnly) ||
                  (t.id === "catalog" && !setsMode && !favoritesOnly && !diyOnly) ||
                  (t.id === "favorites" && favoritesOnly);
                return (
                  <button
                    key={t.id}
                    type="button"
                    role="tab"
                    aria-selected={isCurrent}
                    onClick={() => onSelectTab(t.id)}
                    className={cn(
                      "flex h-full cursor-pointer items-center gap-1 rounded-[9px] px-2 text-[12px] whitespace-nowrap transition-colors duration-150",
                      isCurrent
                        ? "bg-surface font-semibold text-foreground shadow-[0_1px_3px_rgba(15,23,42,0.08)]"
                        : "font-medium text-secondary hover:text-foreground",
                    )}
                  >
                    <span>{t.label}</span>
                    {typeof t.count === "number" && t.count > 0 && (
                      <span className="text-[10.5px] tabular-nums text-muted">
                        {t.count}
                      </span>
                    )}
                  </button>
                );
              })}
            </div>

            {/* Clean pill search */}
            <div className="relative min-w-[108px] flex-1 max-w-[260px]">
              <Search
                className="pointer-events-none absolute top-1/2 left-3 size-3.5 -translate-y-1/2 text-muted"
                strokeWidth={1.75}
              />
              <input
                ref={searchInputRef}
                type="text"
                value={query}
                onChange={(e) => changeQuery(e.target.value)}
                placeholder={setsMode ? "搜索套装" : "名称 / 编号"}
                aria-label={setsMode ? "搜索套装" : "搜索服装"}
                className="h-8.5 w-full rounded-[10px] border border-transparent bg-subtle/85 pr-7 pl-8.5 text-[12.5px] text-foreground placeholder:text-muted transition-colors focus:border-line-strong focus:bg-surface focus:outline-none"
              />
              {query && (
                <button
                  type="button"
                  onClick={() => changeQuery("")}
                  aria-label="清空搜索"
                  className="absolute top-1/2 right-2 flex size-5 -translate-y-1/2 cursor-pointer items-center justify-center rounded-full text-muted hover:bg-subtle hover:text-foreground"
                >
                  <X className="size-3" />
                </button>
              )}
            </div>

            {/* Calm Radix Select Dropdowns (Sex & Sort — Reference 1 restraint) */}
            {setsMode ? (
              <YgSelect value={showAll ? "all" : "match"} onValueChange={v => setShowAll(v === "all")}
                options={[{value:"all", label:"全部套装"},{value:"match", label:"匹配穿搭"}]}
                ariaLabel="套装范围" className="h-8.5 rounded-[9px] border-transparent px-1.5 hover:bg-subtle" />
            ) : <YgSelect
              value={sex}
              onValueChange={(v) => onSexChange(v as SexFilter)}
              options={SEX_SELECT_OPTIONS}
              ariaLabel="性别筛选"
              className="h-8.5 rounded-[9px] border-transparent bg-transparent px-1.5 hover:bg-subtle"
            />}

            <ColorPicker value={color} onChange={value => { setColorFailed(false); setColor(value); }} />

            {!setsMode && <YgSelect
              value={order}
              onValueChange={(v) => onOrderChange(v as SortOrder)}
              options={SORT_OPTIONS}
              ariaLabel="排序方式"
              className="h-8.5 rounded-[9px] border-transparent bg-transparent px-1.5 hover:bg-subtle"
            />}

            {!diyOnly && (
              <YgTooltip
                content={
                  setsMode ? "只显示所有部件都有本地资源的套装" : hideUnavailable
                    ? "仅显示有本地资源的服装（点击显示全部）"
                    : "显示全部索引（点击隐藏无资源项）"
                }
                side="bottom"
              >
                <button
                  type="button"
                  onClick={() => setHideUnavailable((v) => !v)}
                  aria-label="有资源"
                  aria-pressed={hideUnavailable}
                  className={cn(
                    "flex",
                    "h-8.5 shrink-0 cursor-pointer items-center gap-1.5 rounded-lg px-1.5 text-[11.5px] font-medium whitespace-nowrap transition-colors duration-150 active:scale-[0.96]",
                    hideUnavailable
                      ? "bg-accent-soft text-accent"
                      : "text-muted hover:bg-subtle hover:text-foreground",
                  )}
                >
                  <span className={cn("grid size-3.5 place-items-center rounded border", hideUnavailable ? "border-accent bg-accent text-accent-fg" : "border-muted")}>{hideUnavailable && <Check className="size-3" />}</span>
                  <span className={setsMode ? undefined : "hidden min-[1180px]:inline"}>有资源</span>
                </button>
              </YgTooltip>
            )}

            {diyOnly && (
              <>
                <input
                  ref={diyInputRef}
                  type="file"
                  multiple
                  accept=".png,.zip"
                  onChange={(e) => {
                    if (e.target.files && e.target.files.length > 0) {
                      void onImportDiyFiles(e.target.files);
                    }
                    e.target.value = "";
                  }}
                  className="hidden"
                />
                <button
                  type="button"
                  onClick={() => diyInputRef.current?.click()}
                  className="flex h-8.5 shrink-0 cursor-pointer items-center gap-1.5 rounded-[10px] bg-subtle px-2.5 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 active:scale-[0.96]"
                >
                  <Upload className="size-3.5" />
                  <span>导入素材</span>
                </button>
                <button
                  type="button"
                  onClick={onOpenShowcaseImport}
                  className="flex h-8.5 shrink-0 cursor-pointer items-center gap-1.5 rounded-[10px] bg-accent px-2.5 text-[12px] font-medium text-accent-fg transition-opacity hover:opacity-92 active:scale-[0.96]"
                >
                  <Scissors className="size-3.5" />
                  <span>同人切图</span>
                </button>
              </>
            )}

            {/* Grid / List ToggleGroup */}
            {!setsMode && <YgToggleGroup
              value={viewMode}
              onValueChange={(v) => setViewMode(v as "grid" | "list")}
              ariaLabel="视图模式"
              className="ml-auto h-8.5"
            >
              <YgToggleItem
                value="grid"
                ariaLabel="图标网格视图"
                title="图标网格视图（悬停或搜索时显示名称）"
                className="w-7.5 px-0"
              >
                <LayoutGrid className="size-3.5" strokeWidth={1.85} />
              </YgToggleItem>
              <YgToggleItem
                value="list"
                ariaLabel="详细列表视图"
                title="详细列表视图（常驻名称与编号）"
                className="w-7.5 px-0"
              >
                <List className="size-3.5" strokeWidth={1.85} />
              </YgToggleItem>
            </YgToggleGroup>}
          </div>

          {/* Compact horizontal part strip on < 1080px small windows */}
          <div className="scrollbar-none flex items-center gap-1 overflow-x-auto min-[1080px]:hidden">
            {PART_TABS.map((tab) => (
              <button
                key={tab.id}
                type="button"
                onClick={() => changePart(tab.id)}
                className={cn(
                  "h-7 shrink-0 cursor-pointer rounded-full px-2.5 text-[11.5px] whitespace-nowrap transition-colors",
                  category === tab.id
                    ? "bg-accent font-medium text-accent-fg"
                    : "font-medium text-secondary hover:bg-subtle hover:text-foreground",
                )}
              >
                {tab.label}
              </button>
            ))}
          </div>
        </header>

        <div className={setsMode ? "flex min-h-0 flex-1 flex-col" : "hidden"}>
          <SetsView active={setsMode} previewRevision={previewRevision} equippedIds={equippedIds} onApplySet={onApplySet}
            showAll={showAll} search={setSearch} slot={PART_INDEX[setPart]}
            available={available} hideUnavailable={hideUnavailable} colors={colors} color={color} failed={colorFailed}/>
        </div>
        <div className={setsMode ? "hidden" : "flex min-h-0 flex-1 flex-col"}>
        <div
          ref={viewportRef}
          onDragOver={(e) => {
            if (!diyOnly) return;
            e.preventDefault();
            setDragOverDiy(true);
          }}
          onDragLeave={() => setDragOverDiy(false)}
          onDrop={(e) => {
            if (!diyOnly) return;
            e.preventDefault();
            setDragOverDiy(false);
            if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
              void onImportDiyFiles(e.dataTransfer.files);
            }
          }}
          className={cn(
            "relative min-h-0 flex-1 overflow-hidden rounded-[16px] transition-colors",
            dragOverDiy && "ring-2 ring-accent/60 bg-accent-soft/25",
          )}
        >
          {pageItems.length === 0 ? (
            <div className="flex h-full min-h-[220px] flex-col items-center justify-center gap-2.5 text-center">
              <div className="flex size-11 items-center justify-center rounded-full bg-subtle text-muted">
                <PackageOpen className="size-5" strokeWidth={1.5} />
              </div>
              <p className="text-[13.5px] font-medium text-foreground">
                {loading
                  ? "正在加载服装图鉴…"
                  : color !== "all"
                    ? colorFailed ? "主色识别失败，请重新选择色系" : !colors ? "正在识别本地服装主色…" : "没有符合筛选条件的服装"
                  : diyOnly && part !== "all" && diyCount > 0
                    ? `当前部位「${PART_LABELS[part] ?? part}」下没有自制服装`
                  : diyOnly
                    ? "还没有自制服装，可直接拖入 PNG / ZIP 或在「创作」发布"
                  : favoritesOnly
                    ? "还没有收藏任何服装"
                    : search
                      ? "未找到匹配的服装"
                      : "未检测到本地服装资源"}
              </p>
              {diyOnly && part !== "all" && diyCount > 0 && (
                <button
                  type="button"
                  onClick={() => onPartChange("all")}
                  className="cursor-pointer rounded-xl bg-accent-soft px-3 py-1.5 text-[12px] font-medium text-accent transition-colors hover:bg-accent/20"
                >
                  查看全部自制 ({diyCount})
                </button>
              )}
            </div>
          ) : (
            <AnimatePresence
              mode="popLayout"
              initial={false}
              custom={direction}
            >
              <motion.div
                key={pageKey}
                custom={direction}
                initial={{ opacity: 0, x: direction * slideOffset }}
                animate={{
                  opacity: 1,
                  x: 0,
                  transition: {
                    duration: reducedMotion ? 0.1 : 0.16,
                    ease: [0.2, 0, 0, 1],
                  },
                }}
                exit={{
                  opacity: 0,
                  x: -direction * slideOffset,
                  transition: {
                    duration: 0.1,
                    ease: "easeOut",
                  },
                }}
                className="grid w-full"
                style={{
                  gridTemplateColumns: `repeat(${grid.cols}, minmax(0, 1fr))`,
                  gap: `${viewMode === "list" ? LIST_GAP : GRID_GAP}px`,
                }}
              >
                {pageItems.map((item) =>
                  viewMode === "list" ? (
                    <GarmentListRow
                      key={item.id}
                      item={item}
                      rowHeight={grid.rowHeight}
                      equipped={equippedIds.has(item.id)}
                      abortSignal={pageAbort.signal}
                      searchQuery={searchTrimmed}
                      onWear={onWear}
                      onToggleFavorite={onToggleFavorite}
                      onContextMenu={(e, target) => {
                        e.preventDefault();
                        setCtxMenu({
                          x: Math.min(e.clientX, window.innerWidth - 188),
                          y: Math.min(e.clientY, window.innerHeight - 180),
                          item: target,
                        });
                      }}
                    />
                  ) : (
                    <GarmentCard
                      key={item.id}
                      item={item}
                      rowHeight={grid.rowHeight}
                      spriteBox={cardSpriteBox}
                      equipped={equippedIds.has(item.id)}
                      abortSignal={pageAbort.signal}
                      showLabel={showPersistentLabels}
                      searchQuery={searchTrimmed}
                      onWear={onWear}
                      onToggleFavorite={onToggleFavorite}
                      onContextMenu={(e, target) => {
                        e.preventDefault();
                        setCtxMenu({
                          x: Math.min(e.clientX, window.innerWidth - 188),
                          y: Math.min(e.clientY, window.innerHeight - 180),
                          item: target,
                        });
                      }}
                    />
                  ),
                )}
              </motion.div>
            </AnimatePresence>
          )}
        </div>

        <PaginationBar
          page={safePage}
          totalPages={totalPages}
          pageInput={pageInput}
          onPageInputChange={setPageInput}
          onGoToPage={goToPage}
          keyboardActive={active}
          rangeText={`共 ${visibleItems.length.toLocaleString()} 项`}
        />
        </div>
      </div>

      {/* Right-click context menu */}
      {ctxMenu && (
        <div
          style={{ left: ctxMenu.x, top: ctxMenu.y }}
          onClick={(e) => e.stopPropagation()}
          className="bento-card yg-radix-pop fixed z-50 w-[188px] rounded-[16px] border border-line p-1.5"
        >
          <div className="truncate px-2.5 py-1 text-[11px] font-medium text-muted">
            {ctxMenu.item.name}
          </div>
          <button
            type="button"
            onClick={() => {
              onWear(ctxMenu.item.id);
              setCtxMenu(null);
            }}
            className="flex w-full cursor-pointer items-center gap-2 rounded-[10px] px-2.5 py-1.5 text-[12.5px] text-foreground transition-colors hover:bg-subtle"
          >
            <Shirt className="size-3.5 shrink-0 text-secondary" />
            <span>
              {equippedIds.has(ctxMenu.item.id)
                ? "卸下服装"
                : "试穿服装"}
            </span>
          </button>
          <button
            type="button"
            onClick={() => {
              onImportToCanvas(ctxMenu.item, "static");
              setCtxMenu(null);
            }}
            className="flex w-full cursor-pointer items-center gap-2 rounded-[10px] px-2.5 py-1.5 text-[12.5px] font-medium text-accent transition-colors hover:bg-accent-soft"
          >
            <Paintbrush className="size-3.5 shrink-0" />
            <span>导入画布（静态首帧）</span>
          </button>
          <button
            type="button"
            onClick={() => {
              onImportToCanvas(ctxMenu.item, "animated");
              setCtxMenu(null);
            }}
            className="flex w-full cursor-pointer items-center gap-2 rounded-[10px] px-2.5 py-1.5 text-[12.5px] text-foreground transition-colors hover:bg-subtle"
          >
            <Paintbrush className="size-3.5 shrink-0 text-secondary" />
            <span>导入画布（完整动画）</span>
          </button>
          <button
            type="button"
            onClick={() => {
              onToggleFavorite(ctxMenu.item.id);
              setCtxMenu(null);
            }}
            className="flex w-full cursor-pointer items-center gap-2 rounded-[10px] px-2.5 py-1.5 text-[12.5px] text-foreground transition-colors hover:bg-subtle"
          >
            <Heart className="size-3.5 shrink-0 text-secondary" />
            <span>{ctxMenu.item.isFavorite ? "取消收藏" : "加入收藏"}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              onCopyText(
                `${ctxMenu.item.name} (#${ctxMenu.item.serial})`,
                "服装信息",
              );
              setCtxMenu(null);
            }}
            className="flex w-full cursor-pointer items-center gap-2 rounded-[10px] px-2.5 py-1.5 text-[12.5px] text-foreground transition-colors hover:bg-subtle"
          >
            <Copy className="size-3.5 shrink-0 text-secondary" />
            <span>复制名称与编号</span>
          </button>
          {diyIds.has(ctxMenu.item.id) && (
            <button
              type="button"
              onClick={() => {
                const target = ctxMenu.item;
                setCtxMenu(null);
                void onDeleteDiy(target.id, target.name);
              }}
              className="flex w-full cursor-pointer items-center gap-2 rounded-[10px] px-2.5 py-1.5 text-[12.5px] text-red-500 transition-colors hover:bg-red-500/10"
            >
              <Trash2 className="size-3.5 shrink-0" />
              <span>删除自制服装</span>
            </button>
          )}
        </div>
      )}
    </section>
  );
}

function HighlightName({
  text,
  query,
}: {
  text: string;
  query: string;
}) {
  if (!query) return <>{text}</>;
  const idx = text.toLowerCase().indexOf(query.toLowerCase());
  if (idx < 0) return <>{text}</>;
  return (
    <>
      {text.slice(0, idx)}
      <span className="rounded-sm bg-accent-soft font-bold text-accent">
        {text.slice(idx, idx + query.length)}
      </span>
      {text.slice(idx + query.length)}
    </>
  );
}

interface GarmentCardProps {
  item: GarmentDto;
  rowHeight: number;
  spriteBox: { maxW: number; maxH: number; maxScale?: number };
  equipped: boolean;
  abortSignal: AbortSignal;
  showLabel: boolean;
  searchQuery: string;
  onWear: (id: number) => void;
  onToggleFavorite: (id: number) => void;
  onContextMenu: (e: React.MouseEvent, item: GarmentDto) => void;
}

const GarmentCard = memo(function GarmentCard({
  item,
  rowHeight,
  spriteBox,
  equipped,
  abortSignal,
  showLabel,
  searchQuery,
  onWear,
  onToggleFavorite,
  onContextMenu,
}: GarmentCardProps) {
  const hold = useRef<number | undefined>(undefined);
  const held = useRef(false);
  const cancelHold = () => window.clearTimeout(hold.current);
  useEffect(() => cancelHold, []);
  return (
    <div
      aria-label={item.name}
      role="button"
      tabIndex={0}
      onPointerDown={e => {
        held.current = false;
        if (e.pointerType !== "touch" || (e.target as Element).closest("button")) return;
        const target = e.currentTarget;
        hold.current = window.setTimeout(() => {
          held.current = true;
          target.focus();
          target.dispatchEvent(new MouseEvent("contextmenu", {
            bubbles: true, cancelable: true, clientX: e.clientX, clientY: e.clientY,
          }));
        }, 480);
      }}
      onPointerCancel={cancelHold}
      onPointerUp={cancelHold}
      onPointerLeave={cancelHold}
      onClick={() => { if (!held.current) onWear(item.id); }}
      onContextMenu={(e) => onContextMenu(e, item)}
      onKeyDown={(e) => {
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault();
          onWear(item.id);
        }
      }}
      style={{ height: `${rowHeight}px` }}
      className={cn(
        "group relative flex min-w-0 cursor-pointer flex-col items-center justify-center rounded-[14px] p-1.5 transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-accent active:scale-[0.97]",
        equipped
          ? "bg-accent-soft/85 ring-1.5 ring-inset ring-accent/55"
          : "bg-subtle/55 hover:bg-subtle",
      )}
    >
      {/* Catalog sprite rendered at exact uniform integer pixel scale (1× / 2×) */}
      <div className="relative flex w-full flex-1 items-center justify-center overflow-hidden">
        <ProgressiveCardImage
          src={thumbUrl(item.id, 0)}
          alt={item.name}
          abortSignal={abortSignal}
          fallbackText={item.unavailable ? "无资源" : "暂无图"}
          allowRetry={!item.unavailable}
          integerScaleBox={spriteBox}
          imgClassName="transition-transform duration-150 ease-out group-hover:-translate-y-0.5"
          skeletonClassName="size-10 rounded-full"
        />

        {equipped && (
          <span
            className="absolute top-0 right-0 flex size-5 items-center justify-center rounded-full bg-accent text-accent-fg shadow-xs"
            title="已穿戴"
          >
            <Check className="size-3" strokeWidth={2.6} />
          </span>
        )}

        <button
          type="button"
          onClick={(e) => {
            e.stopPropagation();
            onToggleFavorite(item.id);
          }}
          aria-label={item.isFavorite ? "取消收藏" : "加入收藏"}
          aria-pressed={item.isFavorite}
          className={cn(
            "absolute top-0 left-0 flex size-5.5 cursor-pointer items-center justify-center rounded-full transition-opacity duration-150",
            item.isFavorite
              ? "text-rose-500 opacity-100"
              : "text-muted opacity-0 group-hover:opacity-100 hover:text-foreground focus-visible:opacity-100",
          )}
        >
          <Heart
            className="size-3.5"
            strokeWidth={1.75}
            fill={item.isFavorite ? "currentColor" : "none"}
          />
        </button>
      </div>

      {/* Smart Adaptive Label:
          - Searching: always visible below sprite with match highlight
          - Browsing: pure gallery look; floating frosted pill appears cleanly on hover/focus (0px CLS) */}
      {showLabel ? (
        <div
          className="mt-1 w-full truncate px-0.5 text-center text-[11px] leading-snug font-medium text-foreground/90"
          title={`${item.name} (#${item.serial})`}
        >
          <HighlightName text={item.name} query={searchQuery} />
        </div>
      ) : (
        <div
          className="pointer-events-none absolute inset-x-1.5 bottom-1.5 flex justify-center opacity-0 transition-opacity duration-150 group-hover:opacity-100 group-focus-visible:opacity-100"
        >
          <span className="glass-pill max-w-full truncate rounded-full px-2 py-0.5 text-[10.5px] font-medium text-foreground">
            {item.name}
          </span>
        </div>
      )}
    </div>
  );
});

const GarmentListRow = memo(function GarmentListRow({
  item,
  rowHeight,
  equipped,
  abortSignal,
  searchQuery,
  onWear,
  onToggleFavorite,
  onContextMenu,
}: {
  item: GarmentDto;
  rowHeight: number;
  equipped: boolean;
  abortSignal: AbortSignal;
  searchQuery: string;
  onWear: (id: number) => void;
  onToggleFavorite: (id: number) => void;
  onContextMenu: (e: React.MouseEvent, item: GarmentDto) => void;
}) {
  return (
    <div
      aria-label={item.name}
      role="button"
      tabIndex={0}
      onClick={() => onWear(item.id)}
      onContextMenu={(e) => onContextMenu(e, item)}
      onKeyDown={(e) => {
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault();
          onWear(item.id);
        }
      }}
      style={{ height: `${rowHeight}px` }}
      className={cn(
        "group flex min-w-0 cursor-pointer items-center gap-2.5 rounded-[14px] px-2.5 transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-accent active:scale-[0.985]",
        equipped
          ? "bg-accent-soft ring-1 ring-inset ring-accent/40"
          : "bg-subtle/35 hover:bg-subtle/80",
      )}
    >
      <div className="flex size-10 shrink-0 items-center justify-center overflow-hidden">
        <ProgressiveCardImage
          src={thumbUrl(item.id, 0)}
          alt={item.name}
          abortSignal={abortSignal}
          fallbackText="无"
          allowRetry={!item.unavailable}
          integerScaleBox={{ maxW: 38, maxH: 38, maxScale: 1 }}
          skeletonClassName="size-8 rounded-full"
        />
      </div>

      <div className="min-w-0 flex-1">
        <div
          className={cn(
            "truncate text-[12.5px] font-medium",
            equipped ? "font-semibold text-accent" : "text-foreground",
          )}
        >
          <HighlightName text={item.name} query={searchQuery} />
        </div>
        <div className="mt-0.5 flex items-center gap-1.5 text-[10.5px] text-muted tabular-nums">
          <span>{PART_LABELS[item.part] ?? item.part}</span>
          <span>·</span>
          <span>{sexLabel(item.sex)}</span>
          <span>·</span>
          <span className="font-mono">#{item.serial}</span>
        </div>
      </div>

      {equipped && (
        <span className="flex size-4.5 shrink-0 items-center justify-center rounded-full bg-accent text-accent-fg">
          <Check className="size-2.5" strokeWidth={2.6} />
        </span>
      )}

      <button
        type="button"
        onClick={(e) => {
          e.stopPropagation();
          onToggleFavorite(item.id);
        }}
        aria-label={item.isFavorite ? "取消收藏" : "加入收藏"}
        className={cn(
          "flex size-6 shrink-0 cursor-pointer items-center justify-center rounded-full transition-colors",
          item.isFavorite
            ? "text-rose-500"
            : "text-muted opacity-50 group-hover:opacity-100 hover:text-foreground",
        )}
      >
        <Heart
          className="size-3.5"
          strokeWidth={1.75}
          fill={item.isFavorite ? "currentColor" : "none"}
        />
      </button>
    </div>
  );
});
