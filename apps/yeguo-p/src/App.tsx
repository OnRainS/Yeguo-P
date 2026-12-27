import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { AnimatePresence, MotionConfig, motion } from "motion/react";
import { CatalogView } from "@/components/CatalogView";
import { ChangelogModal } from "@/components/ChangelogModal";
import { LightLauncherView } from "@/components/LightLauncherView";
import { MoreModal, type MoreSection } from "@/components/MoreModal";
import { PreviewStage } from "@/components/PreviewStage";
import { ShowcaseImportModal } from "@/components/ShowcaseImportModal";

import { StudioView } from "@/components/StudioView";
import { TopNav, type PrimaryNavGroup } from "@/components/TopNav";
import { YgDialog, YgTooltipProvider } from "@/components/ui/Primitives";
import { WardrobeView } from "@/components/WardrobeView";
import { api, isTauriRuntime, parseConflictMessage } from "@/lib/api";
import {
  CURRENT_CHANGELOG_VERSION,
  SEEN_VERSION_STORAGE_KEY,
} from "@/lib/changelog";
import type {
  AppSnapshotDto,
  DecodedAseTemplateDto,
  GarmentDto,
  NavTab,
  SexFilter,
  SortOrder,
  WardrobeEntryDto,
} from "@/lib/types";
import { FEATURE_PLUGINS } from "@/plugins/registry";
import {
  BUILTIN_THEMES,
  DEFAULT_THEME_ID,
  applyThemePlugin,
  parseExternalThemes,
} from "@/plugins/themes";
import type { ThemePlugin } from "@/plugins/types";

const PLUGIN_STORAGE_KEY = "yeguo-enabled-plugins-v1";
const THEME_STORAGE_KEY = "yeguo-active-theme-v3";
const SCHEME_STORAGE_KEY = "yeguo-color-scheme-v3";

function loadInitialPluginState(): Record<NavTab, boolean> {
  const defaults = Object.fromEntries(
    FEATURE_PLUGINS.map((p) => [p.id, p.defaultEnabled]),
  ) as Record<NavTab, boolean>;
  try {
    const raw = localStorage.getItem(PLUGIN_STORAGE_KEY);
    if (!raw) return defaults;
    const saved = JSON.parse(raw) as Partial<Record<NavTab, boolean>>;
    for (const p of FEATURE_PLUGINS) {
      if (p.removable && typeof saved[p.id] === "boolean") {
        defaults[p.id] = saved[p.id]!;
      }
    }
  } catch {
    // ignore corrupted local storage
  }
  return defaults;
}

export function App() {
  const [enabledPlugins, setEnabledPlugins] = useState<Record<NavTab, boolean>>(
    loadInitialPluginState,
  );
  const [externalThemes, setExternalThemes] = useState<ThemePlugin[]>([]);
  const [activeThemeId, setActiveThemeId] = useState<string>(() => {
    return localStorage.getItem(THEME_STORAGE_KEY) || DEFAULT_THEME_ID;
  });
  const [scheme, setScheme] = useState<"light" | "dark" | "system">(() => {
    const saved = localStorage.getItem(SCHEME_STORAGE_KEY);
    return saved === "dark" || saved === "system" ? saved : "light";
  });
  const [systemDark, setSystemDark] = useState(() => matchMedia("(prefers-color-scheme: dark)").matches);
  useEffect(() => {
    const media = matchMedia("(prefers-color-scheme: dark)");
    const update = () => setSystemDark(media.matches);
    media.addEventListener("change", update);
    return () => media.removeEventListener("change", update);
  }, []);
  const colorScheme = scheme === "system" ? (systemDark ? "dark" : "light") : scheme;
  const [previewTheme, setPreviewTheme] = useState<ThemePlugin | null>(null);
  const allThemes = useMemo(
    () => [...BUILTIN_THEMES, ...externalThemes],
    [externalThemes],
  );
  const activeTheme = useMemo(
    () =>
      allThemes.find((t) => t.id === activeThemeId) ??
      BUILTIN_THEMES.find((t) => t.id === DEFAULT_THEME_ID) ??
      BUILTIN_THEMES[0],
    [allThemes, activeThemeId],
  );

  const [activeTab, setActiveTab] = useState<NavTab>("catalog");
  const [moreOpen, setMoreOpen] = useState(false);
  const [moreSection, setMoreSection] = useState<MoreSection>("appearance");
  const lastCatalogTabRef = useRef<NavTab>("catalog");
  const lastWardrobeTabRef = useRef<NavTab>("wardrobe");

  const [snapshot, setSnapshot] = useState<AppSnapshotDto | null>(null);
  const [lastWornIdBySlot, setLastWornIdBySlot] = useState<Record<number, number>>({});
  const [items, setItems] = useState<GarmentDto[]>([]);
  const [diyIds, setDiyIds] = useState<Set<number>>(() => new Set());
  const [wardrobe, setWardrobe] = useState<WardrobeEntryDto[]>([]);
  const [loadingCatalog, setLoadingCatalog] = useState(false);
  const [refreshing, setRefreshing] = useState(false);

  const [search, setSearch] = useState("");
  const [part, setPart] = useState("all");
  const [sex, setSex] = useState<SexFilter>("all");
  const [order, setOrder] = useState<SortOrder>("idAsc");
  const [pendingCanvasGarment, setPendingCanvasGarment] = useState<{
    garment: GarmentDto;
    mode: "static" | "animated";
  } | null>(null);
  const [pendingStudioTemplate, setPendingStudioTemplate] = useState<{
    title: string;
    part: string;
    sex: number;
    template: DecodedAseTemplateDto;
  } | null>(null);
  const [showcaseImportOpen, setShowcaseImportOpen] = useState(false);
  const [gameImmersive, setGameImmersive] = useState(false);
  const [changelogOpen, setChangelogOpen] = useState(false);
  const [changelogJustUpdated, setChangelogJustUpdated] = useState(false);
  const [overwriteConfirm, setOverwriteConfirm] = useState<{
    message: string;
    onConfirm: () => Promise<void>;
  } | null>(null);

  // Show "What's New" once right after upgrading to a new version
  useEffect(() => {
    try {
      const seen = localStorage.getItem(SEEN_VERSION_STORAGE_KEY);
      if (seen !== CURRENT_CHANGELOG_VERSION) {
        const timer = window.setTimeout(() => {
          setChangelogJustUpdated(true);
          setChangelogOpen(true);
        }, 420);
        return () => window.clearTimeout(timer);
      }
    } catch {
      // ignore storage access issues
    }
  }, []);

  const handleChangelogOpenChange = useCallback((open: boolean) => {
    setChangelogOpen(open);
    if (!open) {
      setChangelogJustUpdated(false);
      try {
        localStorage.setItem(SEEN_VERSION_STORAGE_KEY, CURRENT_CHANGELOG_VERSION);
      } catch {
        // ignore storage errors
      }
    }
  }, []);

  const [toast, setToast] = useState<{
    message: string;
    actionLabel?: string;
    onAction?: () => void;
  } | null>(null);
  const toastTimerRef = useRef<number | null>(null);
  const searchInputRef = useRef<HTMLInputElement | null>(null);

  const handleSelectTab = useCallback((tab: NavTab) => {
    if (
      tab === "catalog" ||
      tab === "sets" ||
      tab === "favorites" ||
      tab === "diy"
    ) {
      lastCatalogTabRef.current = tab;
    } else if (tab === "wardrobe") {
      lastWardrobeTabRef.current = tab;
    }
    setActiveTab(tab);
  }, []);

  const handleSelectGroup = useCallback(
    (group: PrimaryNavGroup) => {
      if (group === "catalog") {
        const candidate = lastCatalogTabRef.current;
        if (candidate === "sets" && !enabledPlugins.sets) {
          setActiveTab("catalog");
        } else if (candidate === "favorites" && !enabledPlugins.favorites) {
          setActiveTab("catalog");
        } else if (candidate === "diy" && !enabledPlugins.diy) {
          setActiveTab("catalog");
        } else {
          setActiveTab(candidate);
        }
      } else if (group === "wardrobe") {
        setActiveTab(enabledPlugins.wardrobe ? "wardrobe" : "catalog");
      } else if (group === "studio") {
        setActiveTab("studio");
      } else if (group === "light") {
        setActiveTab("light");
      }
    },
    [enabledPlugins],
  );

  const showToast = useCallback(
    (msg: string, action?: { label: string; onClick: () => void }) => {
      setToast({
        message: msg,
        actionLabel: action?.label,
        onAction: action?.onClick,
      });
      if (toastTimerRef.current) {
        window.clearTimeout(toastTimerRef.current);
      }
      toastTimerRef.current = window.setTimeout(
        () => {
          setToast(null);
        },
        action ? 4200 : 2200,
      );
    },
    [],
  );

  const displayedTheme =
    moreOpen && moreSection === "appearance" && previewTheme
      ? previewTheme
      : activeTheme;
  useEffect(() => {
    applyThemePlugin(displayedTheme, colorScheme);
  }, [displayedTheme, colorScheme]);
  useEffect(() => {
    if (!moreOpen || moreSection !== "appearance") setPreviewTheme(null);
  }, [moreOpen, moreSection]);
  useEffect(() => {
    localStorage.setItem(THEME_STORAGE_KEY, activeThemeId);
    localStorage.setItem(SCHEME_STORAGE_KEY, scheme);
  }, [activeThemeId, scheme]);

  useEffect(() => {
    localStorage.setItem(PLUGIN_STORAGE_KEY, JSON.stringify(enabledPlugins));
  }, [enabledPlugins]);

  const loadExternalThemes = useCallback(async () => {
    if (!isTauriRuntime()) return;
    try {
      const files = await api.listExternalThemes();
      setExternalThemes(parseExternalThemes(files));
    } catch {
      // non-fatal
    }
  }, []);

  const loadSnapshot = useCallback(async () => {
    if (!isTauriRuntime()) return;
    try {
      const snap = await api.getSnapshot();
      setSnapshot(snap);
    } catch (e) {
      showToast(`初始化失败：${String(e)}`);
    }
  }, [showToast]);

  const loadCatalog = useCallback(async () => {
    if (!isTauriRuntime()) return;
    setLoadingCatalog(true);
    try {
      const rows = await api.filterCatalog({
        favoritesOnly: activeTab === "favorites",
        part: part === "all" ? null : part,
        search: search.trim() ? search : null,
        sex,
        order,
      });
      setItems(rows);
    } catch (e) {
      showToast(`加载图鉴失败：${String(e)}`);
    } finally {
      setLoadingCatalog(false);
    }
  }, [activeTab, part, search, sex, order, showToast]);

  const loadWardrobe = useCallback(async () => {
    if (!isTauriRuntime()) return;
    try {
      const list = await api.listWardrobe();
      setWardrobe(list);
    } catch (e) {
      showToast(`加载衣柜失败：${String(e)}`);
    }
  }, [showToast]);

  const loadDiyIds = useCallback(async () => {
    if (!isTauriRuntime()) return;
    try {
      const list = await api.listDiy();
      setDiyIds(new Set(list.map((d) => d.id)));
    } catch {
      // non-fatal
    }
  }, []);

  useEffect(() => {
    void loadSnapshot();
    void loadExternalThemes();
    void loadDiyIds();
  }, [loadSnapshot, loadExternalThemes, loadDiyIds]);

  useEffect(() => {
    void loadDiyIds();
  }, [snapshot?.diyCount, loadDiyIds]);

  useEffect(() => {
    if (
      activeTab === "catalog" ||
      activeTab === "favorites" ||
      activeTab === "diy"
    ) {
      const timer = window.setTimeout(() => {
        void loadCatalog();
      }, search ? 90 : 0);
      return () => window.clearTimeout(timer);
    }
    if (activeTab === "wardrobe") {
      void loadWardrobe();
    }
  }, [activeTab, loadCatalog, loadWardrobe, search]);

  const applySnapOnly = useCallback(
    async (promise: Promise<AppSnapshotDto>) => {
      try {
        const next = await promise;
        setSnapshot(next);
      } catch (e) {
        showToast(String(e));
      }
    },
    [showToast],
  );

  // The native host owns capability state. Import legacy opt-outs only once.
  const pluginBusy = useRef(isTauriRuntime());
  useEffect(() => {
    if (!isTauriRuntime()) return;
    let disposed = false;
    const sync = async () => {
      const legacy = loadInitialPluginState();
      const modules = await api.backendPlugins();
      for (const { id, removable } of FEATURE_PLUGINS) {
        if (disposed) return;
        if (!removable || id === "guide") continue;
        const entry = modules.find((m) => m.id === id);
        if (entry && !entry.configured && !legacy[id]) {
          await api.setBackendPlugin(id, false);
        } else {
          legacy[id] = entry?.enabled ?? false;
        }
      }
      if (!disposed) setEnabledPlugins(legacy);
    };
    void sync().catch((err) => {
      if (!disposed) showToast(String(err));
    }).finally(() => {
      if (!disposed) pluginBusy.current = false;
    });
    return () => { disposed = true; };
  }, [showToast]);

  const handleTogglePlugin = useCallback(
    async (id: NavTab) => {
      if (pluginBusy.current) return;
      pluginBusy.current = true;
      try {
        const enabled = !enabledPlugins[id];
        if (isTauriRuntime() && id !== "guide") await api.setBackendPlugin(id, enabled);
        if (!enabled && activeTab === id) setActiveTab("catalog");
        setEnabledPlugins((prev) => ({ ...prev, [id]: enabled }));
      } catch (err) {
        showToast(String(err));
      } finally {
        pluginBusy.current = false;
      }
    },
    [activeTab, enabledPlugins, showToast],
  );

  const handleWear = useCallback(
    (id: number) => {
      const target = items.find((g) => g.id === id);
      const slotIdx = target
        ? [
            "cset",
            "hair",
            "clot",
            "pant",
            "coat",
            "hats",
            "bear",
            "glas",
            "mask",
            "wing",
          ].indexOf(target.part)
        : -1;
      void api
        .wearGarment(id)
        .then((next) => {
          if (slotIdx >= 0) {
            setLastWornIdBySlot((prev) => ({ ...prev, [slotIdx]: id }));
          }
          setSnapshot(next);
        })
        .catch((e) => showToast(String(e)));
    },
    [items, showToast],
  );

  const equippedIds = useMemo(() => {
    const set = new Set<number>();
    if (!snapshot) return set;
    for (const slot of snapshot.equipped) {
      if (slot.serial <= 0) continue;
      const preferredId = lastWornIdBySlot[slot.slotIndex];
      const preferred =
        preferredId !== undefined
          ? items.find((g) => g.id === preferredId)
          : undefined;
      const wornSex = slot.sex !== 0 ? slot.sex : snapshot.outfit.sex;
      if (
        preferred &&
        preferred.part === slot.part &&
        preferred.serial === slot.serial &&
        (preferred.sex === 0 || preferred.sex === wornSex)
      ) {
        set.add(preferred.id);
      } else if (slot.garmentId !== null) {
        set.add(slot.garmentId);
      }
    }
    return set;
  }, [snapshot, lastWornIdBySlot, items]);

  const handleUnequipSlot = useCallback(
    (slotIndex: number) => {
      setLastWornIdBySlot((prev) => {
        if (!(slotIndex in prev)) return prev;
        const next = { ...prev };
        delete next[slotIndex];
        return next;
      });
      void applySnapOnly(api.unequipSlot(slotIndex));
    },
    [applySnapOnly],
  );

  const handleReset = useCallback(
    () => {
      setLastWornIdBySlot({});
      void applySnapOnly(api.resetOutfit());
    },
    [applySnapOnly],
  );

  const handleSetModel = useCallback(
    (nextSex: number, nextFace: number) =>
      void applySnapOnly(api.setModel(nextSex, nextFace)),
    [applySnapOnly],
  );

  const handleUndo = useCallback(
    () => void applySnapOnly(api.undoOutfit()),
    [applySnapOnly],
  );

  const handleRedo = useCallback(
    () => void applySnapOnly(api.redoOutfit()),
    [applySnapOnly],
  );

  const handleToggleFavorite = useCallback(
    async (id: number) => {
      try {
        const added = await api.toggleFavorite(id);
        setItems((prev) =>
          activeTab === "favorites" && !added
            ? prev.filter((item) => item.id !== id)
            : prev.map((item) =>
                item.id === id ? { ...item, isFavorite: added } : item,
              ),
        );
        void loadSnapshot();
      } catch (e) {
        showToast(String(e));
      }
    },
    [activeTab, loadSnapshot, showToast],
  );

  const handleSaveWardrobe = useCallback(
    async (name: string, overwrite = false) => {
      try {
        await api.saveWardrobe(name, overwrite);
        showToast(`${overwrite ? "已覆盖" : "已保存"}「${name}」到衣柜`);
        void loadSnapshot();
        void loadWardrobe();
      } catch (e) {
        const conflict = parseConflictMessage(e);
        if (conflict && !overwrite) {
          setOverwriteConfirm({
            message: conflict,
            onConfirm: async () => {
              setOverwriteConfirm(null);
              await handleSaveWardrobe(name, true);
            },
          });
        } else {
          showToast(`保存失败：${String(e)}`);
        }
      }
    },
    [loadSnapshot, loadWardrobe, showToast],
  );

  const handleRenameWardrobe = useCallback(
    async (id: string, name: string) => {
      try {
        await api.renameWardrobe(id, name);
        await loadWardrobe();
        showToast(`已重命名为「${name}」`);
      } catch (e) {
        showToast(String(e));
      }
    },
    [loadWardrobe, showToast],
  );

  const handleDeleteWardrobe = useCallback(
    async (id: string, name: string) => {
      try {
        await api.deleteWardrobe(id);
        await loadWardrobe();
        void loadSnapshot();
        showToast(`已删除「${name}」`);
      } catch (e) {
        showToast(String(e));
      }
    },
    [loadSnapshot, loadWardrobe, showToast],
  );

  const handleExportWardrobeJson = useCallback(async () => {
    try {
      const json = await api.exportWardrobeJson();
      await navigator.clipboard.writeText(json);
      showToast("已将全部衣柜方案 JSON 复制到剪贴板");
    } catch (e) {
      showToast(`导出失败：${String(e)}`);
    }
  }, [showToast]);

  const handleImportWardrobeJson = useCallback(
    async (json: string) => {
      try {
        const res = await api.importWardrobeJson(json);
        await loadWardrobe();
        void loadSnapshot();
        showToast(
          `导入完成：新增 ${res.imported}，重复 ${res.duplicates}，无效 ${res.invalid}`,
        );
      } catch (e) {
        showToast(`导入失败：${String(e)}`);
      }
    },
    [loadSnapshot, loadWardrobe, showToast],
  );

  const handleApplyWardrobe = useCallback(
    (id: string) => {
      setLastWornIdBySlot({});
      void applySnapOnly(api.applyWardrobe(id));
      showToast("已应用衣柜穿搭");
    },
    [applySnapOnly, showToast],
  );

  const handleApplySet = useCallback(
    (setType: number, _name: string) => {
      setLastWornIdBySlot({});
      void applySnapOnly(api.applyRelatedOutfit(setType));
    },
    [applySnapOnly],
  );

  const handleApplyShareCode = useCallback(
    async (code: string) => {
      setLastWornIdBySlot({});
      await applySnapOnly(api.applyShareCode(code));
      showToast("已导入穿搭码");
    },
    [applySnapOnly, showToast],
  );

  const handleImportDiyFiles = useCallback(
    async (fileList: FileList | File[]) => {
      const arr = Array.from(fileList);
      if (arr.length === 0) return;
      try {
        const payload = await Promise.all(
          arr.map(async (f) => {
            const buf = new Uint8Array(await f.arrayBuffer());
            let bin = "";
            const chunk = 0x8000;
            for (let i = 0; i < buf.length; i += chunk) {
              bin += String.fromCharCode(
                ...buf.subarray(i, Math.min(i + chunk, buf.length)),
              );
            }
            return { filename: f.name, bytesBase64: btoa(bin) };
          }),
        );
        const res = await api.importResourceFiles(payload);
        await loadSnapshot();
        await loadDiyIds();
        await loadCatalog();
        showToast(
          res.imported + res.registered > 0
            ? `已导入 ${res.imported + res.registered} 件素材`
            : res.messages[0] || "未识别到可导入的服装素材",
        );
      } catch (e) {
        showToast(`导入失败：${String(e)}`);
      }
    },
    [loadCatalog, loadDiyIds, loadSnapshot, showToast],
  );

  const handleDeleteDiy = useCallback(
    async (id: number, name: string) => {
      try {
        const next = await api.deleteDiy(id);
        setLastWornIdBySlot((prev) => {
          const updated = { ...prev };
          for (const [slotKey, wornId] of Object.entries(updated)) {
            if (wornId === id) {
              delete updated[Number(slotKey)];
            }
          }
          return updated;
        });
        setSnapshot(next);
        await loadDiyIds();
        await loadCatalog();
        showToast(`已删除自制「${name}」`);
      } catch (e) {
        showToast(`删除失败：${String(e)}`);
      }
    },
    [loadCatalog, loadDiyIds, showToast],
  );

  const handleRefreshCatalog = useCallback(async () => {
    setRefreshing(true);
    try {
      const next = await api.refreshCatalog();
      setSnapshot(next);
      await loadCatalog();
      showToast("资源索引已刷新");
    } catch (e) {
      showToast(`刷新失败：${String(e)}`);
    } finally {
      setRefreshing(false);
    }
  }, [loadCatalog, showToast]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      const inInput =
        target?.tagName === "INPUT" ||
        target?.tagName === "TEXTAREA" ||
        target?.isContentEditable;

      if (e.key === "/" && !inInput) {
        e.preventDefault();
        if (activeTab !== "catalog" && activeTab !== "favorites" && activeTab !== "sets") {
          handleSelectTab("catalog");
        }
        window.setTimeout(() => searchInputRef.current?.focus(), 0);
        return;
      }

      if ((e.ctrlKey || e.metaKey) && !inInput && activeTab !== "studio") {
        if (e.key.toLowerCase() === "z" && !e.shiftKey) {
          e.preventDefault();
          handleUndo();
        } else if (
          e.key.toLowerCase() === "y" ||
          (e.key.toLowerCase() === "z" && e.shiftKey)
        ) {
          e.preventDefault();
          handleRedo();
        }
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [activeTab, handleSelectTab, handleUndo, handleRedo]);

  const isImmersiveGame = activeTab === "light" && gameImmersive;
  const showPreviewStage = !isImmersiveGame;

  return (
    <MotionConfig
      reducedMotion="user"
      transition={{ type: "spring", duration: 0.28, bounce: 0 }}
    >
      <YgTooltipProvider>
        <div className="flex h-screen w-full flex-col overflow-hidden bg-canvas text-foreground">
          {!isImmersiveGame && (
            <TopNav
              activeTab={activeTab}
              moreOpen={moreOpen}
              enabledPlugins={enabledPlugins}
              onSelectGroup={handleSelectGroup}
              onOpenMore={() => setMoreOpen(true)}
            />
          )}

          <div
            className={
              isImmersiveGame
                ? "flex min-h-0 flex-1 overflow-hidden p-0"
                : activeTab === "light"
                  ? "flex min-h-0 flex-1 gap-3 overflow-hidden px-3 pt-1.5 pb-3"
                  : "flex min-h-0 flex-1 gap-3.5 overflow-hidden px-4 pt-1.5 pb-3.5 min-[1180px]:gap-4 min-[1180px]:px-5 min-[1180px]:pb-4"
            }
          >
            <main className="flex min-w-0 flex-1 overflow-hidden">
              {/* Keep CatalogView mounted so switching back is instant (< 5ms) */}
              <div
                className={
                  activeTab === "catalog" ||
                  activeTab === "favorites" ||
                  activeTab === "sets" ||
                  activeTab === "diy"
                    ? "flex h-full min-w-0 flex-1"
                    : "hidden"
                }
              >
                <CatalogView
                  refreshing={refreshing}
                  setsMode={activeTab === "sets"}
                  diyOnly={activeTab === "diy"}
                  diyIds={diyIds}
                  diyCount={snapshot?.diyCount ?? 0}
                  onImportDiyFiles={handleImportDiyFiles}
                  onOpenShowcaseImport={() => setShowcaseImportOpen(true)}
                  onDeleteDiy={handleDeleteDiy}
                  previewRevision={snapshot?.previewRevision ?? 0}
                  onApplySet={handleApplySet}
                  active={
                    activeTab === "catalog" ||
                    activeTab === "favorites" ||
                    activeTab === "diy"
                  }
                  favoritesOnly={activeTab === "favorites"}
                  enabledPlugins={enabledPlugins}
                  favoriteCount={snapshot?.favoriteCount ?? 0}
                  onSelectTab={handleSelectTab}
                  items={items}
                  outfit={snapshot?.outfit ?? null}
                  equippedIds={equippedIds}
                  loading={loadingCatalog}
                  search={search}
                  onSearchChange={setSearch}
                  part={part}
                  onPartChange={setPart}
                  sex={sex}
                  onSexChange={setSex}
                  order={order}
                  onOrderChange={setOrder}
                  onWear={handleWear}
                  onToggleFavorite={handleToggleFavorite}
                  onImportToCanvas={(garment, mode) => {
                    setPendingCanvasGarment({ garment, mode });
                    handleSelectTab("studio");
                  }}
                  onCopyText={async (text, label) => {
                    try {
                      await navigator.clipboard.writeText(text);
                      showToast(`已复制${label}`);
                    } catch {
                      showToast("复制失败");
                    }
                  }}
                  searchInputRef={searchInputRef}
                />
              </div>

              {activeTab === "wardrobe" && (
                <WardrobeView
                  entries={wardrobe}
                  enabledPlugins={enabledPlugins}
                  diyCount={snapshot?.diyCount ?? 0}
                  onSelectTab={handleSelectTab}
                  onApply={handleApplyWardrobe}
                  onRename={handleRenameWardrobe}
                  onDelete={handleDeleteWardrobe}
                  onExportJson={handleExportWardrobeJson}
                  onImportJson={handleImportWardrobeJson}
                  onCopyCode={async (code) => {
                    await navigator.clipboard.writeText(code);
                    showToast("已复制穿搭分享码");
                  }}
                />
              )}
              <div
                className={
                  activeTab === "studio"
                    ? "flex h-full min-w-0 flex-1"
                    : "hidden"
                }
              >
                <StudioView
                  active={activeTab === "studio"}
                  projectsDir={snapshot?.storage.projectsDir}
                  pendingGarment={pendingCanvasGarment}
                  onConsumePendingGarment={() => setPendingCanvasGarment(null)}
                  pendingTemplate={pendingStudioTemplate}
                  onConsumePendingTemplate={() => setPendingStudioTemplate(null)}
                  onSnapshotChange={(next) => {
                    setSnapshot(next);
                    void loadDiyIds();
                    void loadCatalog();
                  }}
                  onToast={showToast}
                />
              </div>
              <div
                className={
                  activeTab === "light" ? "flex h-full min-w-0 flex-1" : "hidden"
                }
              >
                <LightLauncherView
                  active={activeTab === "light"}
                  overlayOpen={moreOpen || changelogOpen}
                  snapshot={snapshot}
                  immersive={gameImmersive}
                  onToggleImmersive={() => setGameImmersive((v) => !v)}
                  onExitImmersive={() => setGameImmersive(false)}
                  onToast={showToast}
                />
              </div>
            </main>

            {showPreviewStage && (
              <PreviewStage
                snapshot={snapshot}
                compact={activeTab === "light"}
                onUndo={handleUndo}
                onRedo={handleRedo}
                onReset={handleReset}
                onUnequipSlot={handleUnequipSlot}
                onSetModel={handleSetModel}
                onSaveWardrobe={handleSaveWardrobe}
                onApplyShareCode={handleApplyShareCode}
                onCopySuccess={showToast}
              />
            )}
          </div>

          <ShowcaseImportModal
            open={showcaseImportOpen}
            onOpenChange={setShowcaseImportOpen}
            onPublished={(snap, msg, pkgDir) => {
              setSnapshot(snap);
              void loadDiyIds();
              void loadCatalog();
              if (pkgDir) {
                showToast(msg, {
                  label: "打开部件包",
                  onClick: () => void api.openFolder(pkgDir),
                });
              } else {
                showToast(msg);
              }
            }}
            onOpenInStudio={(title, part, sex, template) => {
              setPendingStudioTemplate({ title, part, sex, template });
              handleSelectTab("studio");
            }}
            onToast={showToast}
          />

          <MoreModal
            open={moreOpen}
            onOpenChange={setMoreOpen}
            section={moreSection}
            onSectionChange={setMoreSection}
            snapshot={snapshot}
            refreshing={refreshing}
            onRefreshCatalog={handleRefreshCatalog}
            featurePlugins={FEATURE_PLUGINS}
            enabledPlugins={enabledPlugins}
            onTogglePlugin={handleTogglePlugin}
            themes={allThemes}
            activeThemeId={activeTheme.id}
            scheme={scheme}
            onScheme={setScheme}
            dark={colorScheme === "dark"}
            onPreviewTheme={setPreviewTheme}
            onSelectTheme={setActiveThemeId}
            onReloadThemes={loadExternalThemes}
            onOpenChangelog={() => {
              setChangelogJustUpdated(false);
              setChangelogOpen(true);
            }}
            onToast={showToast}
          />

          <ChangelogModal
            open={changelogOpen}
            justUpdated={changelogJustUpdated}
            onOpenChange={handleChangelogOpenChange}
          />

          <YgDialog
            open={Boolean(overwriteConfirm)}
            onOpenChange={(open) => {
              if (!open) setOverwriteConfirm(null);
            }}
            title="确认覆盖同名文件"
            contentClassName="w-[min(380px,calc(100vw-32px))]"
          >
            <div className="space-y-4">
              <p className="text-[13px] leading-relaxed text-foreground">
                {overwriteConfirm?.message}
              </p>
              <div className="flex justify-end gap-2">
                <button
                  type="button"
                  onClick={() => setOverwriteConfirm(null)}
                  className="h-9 cursor-pointer rounded-xl px-3.5 text-[12.5px] font-medium text-secondary hover:bg-subtle hover:text-foreground"
                >
                  取消
                </button>
                <button
                  type="button"
                  onClick={() => void overwriteConfirm?.onConfirm()}
                  className="h-9 cursor-pointer rounded-xl bg-accent px-4 text-[12.5px] font-medium text-accent-fg hover:opacity-92"
                >
                  覆盖保存
                </button>
              </div>
            </div>
          </YgDialog>

          {/* Top-center toast: prominent and never overlaps bottom buttons or pagination */}
          <AnimatePresence>
            {toast && (
              <motion.div
                initial={{ opacity: 0, y: -10, scale: 0.96 }}
                animate={{ opacity: 1, y: 0, scale: 1 }}
                exit={{ opacity: 0, y: -6, scale: 0.98 }}
                transition={{ duration: 0.16, ease: [0.2, 0, 0, 1] }}
                className="fixed top-[60px] left-1/2 z-50 flex max-w-[420px] -translate-x-1/2 items-center gap-2.5 rounded-xl bg-foreground px-3.5 py-2 text-[12.5px] font-medium text-canvas shadow-[0_10px_28px_rgba(15,23,42,0.22)]"
              >
                <span className="truncate">{toast.message}</span>
                {toast.actionLabel && toast.onAction && (
                  <button
                    type="button"
                    onClick={() => {
                      toast.onAction?.();
                      setToast(null);
                    }}
                    className="shrink-0 cursor-pointer rounded-lg bg-canvas/18 px-2 py-0.5 text-[11.5px] font-semibold text-canvas transition-colors hover:bg-canvas/28"
                  >
                    {toast.actionLabel}
                  </button>
                )}
              </motion.div>
            )}
          </AnimatePresence>
        </div>
      </YgTooltipProvider>
    </MotionConfig>
  );
}
