import { useCallback, useEffect, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import {
  CloudDownload,
  FolderOpen,
  HardDrive,
  Home,
  Layers,
  RefreshCw,
  Square,
  Trash2,
} from "lucide-react";
import { api, isTauriRuntime } from "@/lib/api";
import { cn } from "@/lib/cn";
import {
  formatBytes,
  type AppSnapshotDto,
  type ResourceSummaryDto,
  type ResourceSyncStateDto,
  type VisualReserveSummaryDto,
} from "@/lib/types";

interface ResourcesViewProps {
  snapshot: AppSnapshotDto | null;
  onRefreshCatalog: () => Promise<void>;
  refreshing: boolean;
  onToast: (msg: string) => void;
}

const BUILDING_CORE_DOMAINS = ["furni", "floor", "wall", "door", "room"];

export function ResourcesView({
  snapshot,
  onRefreshCatalog,
  refreshing,
  onToast,
}: ResourcesViewProps) {
  const [summary, setSummary] = useState<ResourceSummaryDto | null>(null);
  const [visual, setVisual] = useState<VisualReserveSummaryDto | null>(null);
  const [syncState, setSyncState] = useState<ResourceSyncStateDto | null>(null);
  const [loadingVisual, setLoadingVisual] = useState(false);
  const [cleaning, setCleaning] = useState(false);

  const loadSummary = useCallback(async () => {
    if (!isTauriRuntime()) return;
    try {
      const s = await api.getResourceSummary();
      setSummary(s);
    } catch (e) {
      onToast(`读取资源状态失败：${String(e)}`);
    }
  }, [onToast]);

  const loadVisual = useCallback(
    async (refreshManifest = false) => {
      if (!isTauriRuntime()) return;
      setLoadingVisual(true);
      try {
        const v = await api.getVisualDomainsSummary(refreshManifest);
        setVisual(v);
      } catch (e) {
        onToast(`读取建造资源清单失败：${String(e)}`);
      } finally {
        setLoadingVisual(false);
      }
    },
    [onToast],
  );

  useEffect(() => {
    void loadSummary();
    void loadVisual(false);
    if (isTauriRuntime()) {
      void api.getResourceSyncState().then(setSyncState).catch(() => {});
    }
  }, [loadSummary, loadVisual, snapshot?.previewRevision]);

  // Listen to live Rust progress events
  useEffect(() => {
    if (!isTauriRuntime()) return;
    let unlisten: (() => void) | null = null;
    void listen<ResourceSyncStateDto>("resource://sync-progress", (ev) => {
      setSyncState(ev.payload);
      if (ev.payload.done && !ev.payload.running) {
        void loadSummary();
        void loadVisual(false);
        if (ev.payload.kind === "costume" && !ev.payload.error) {
          void onRefreshCatalog();
        }
      }
    }).then((fn) => {
      unlisten = fn;
    });
    return () => {
      unlisten?.();
    };
  }, [loadSummary, loadVisual, onRefreshCatalog]);

  const handleCleanCache = async () => {
    setCleaning(true);
    try {
      const freed = await api.clearTempCache();
      await loadSummary();
      onToast(`已清理临时缓存，释放 ${formatBytes(freed)}`);
    } catch (e) {
      onToast(`清理失败：${String(e)}`);
    } finally {
      setCleaning(false);
    }
  };

  const handleStartCostumeSync = async () => {
    try {
      await api.startCostumeSync(true, true);
    } catch (e) {
      onToast(String(e));
    }
  };

  const handleStartVisualSync = async (domains: string[]) => {
    try {
      await api.startVisualSync(domains);
    } catch (e) {
      onToast(String(e));
    }
  };

  const availabilityPct =
    summary && summary.totalGarments > 0
      ? Math.round((summary.availableGarments / summary.totalGarments) * 100)
      : 0;

  const visualPct =
    visual && visual.totalAvailable > 0
      ? Math.round((visual.totalCached / visual.totalAvailable) * 100)
      : 0;

  const isRunning = Boolean(syncState?.running);
  const syncPct =
    syncState && syncState.total > 0
      ? Math.min(100, Math.round((syncState.completed / syncState.total) * 100))
      : null;

  const otherBytes = summary
    ? Math.max(
        0,
        summary.userDataBytes -
          summary.resourcesBytes -
          summary.cacheBytes -
          summary.logsBytes,
      )
    : 0;

  const diskRows = summary
    ? [
        { label: "用户数据总计", bytes: summary.userDataBytes },
        { label: "服装与建造资源", bytes: summary.resourcesBytes },
        { label: "游戏浏览器缓存及其他", bytes: otherBytes },
        { label: "临时缓存", bytes: summary.cacheBytes },
        { label: "运行日志", bytes: summary.logsBytes },
      ]
    : [];

  return (
    <section
      className="min-h-0 flex-1 overflow-y-auto px-1 pb-2"
      style={{ overscrollBehavior: "contain" }}
    >
      <div className="mx-auto max-w-[1040px] space-y-4">
        {/* Clean page header */}
        <header className="flex flex-wrap items-end justify-between gap-3 pt-1 pr-10">
          <h1 className="text-[22px] font-semibold tracking-[-0.025em] text-foreground">
            资源管理
          </h1>
          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              onClick={handleCleanCache}
              disabled={cleaning || isRunning}
              className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-full border border-line bg-surface px-3.5 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle disabled:opacity-45 active:scale-[0.96]"
            >
              <Trash2 className="size-3.5" />
              <span>{cleaning ? "清理中…" : "清理缓存"}</span>
            </button>
            <button
              type="button"
              onClick={async () => {
                await onRefreshCatalog();
                await loadSummary();
              }}
              disabled={refreshing || isRunning}
              className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-full border border-line bg-surface px-3.5 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle disabled:opacity-45 active:scale-[0.96]"
            >
              <RefreshCw
                className={`size-3.5 ${refreshing ? "animate-spin" : ""}`}
              />
              <span>刷新索引</span>
            </button>
            <button
              type="button"
              onClick={() => void handleStartCostumeSync()}
              disabled={isRunning}
              className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-full bg-accent px-4 text-[12px] font-medium text-accent-fg transition-opacity hover:opacity-92 disabled:opacity-45 active:scale-[0.96]"
            >
              <CloudDownload className="size-3.5" />
              <span>补全缺失服装</span>
            </button>
          </div>
        </header>

        {/* Live sync progress banner */}
        {syncState && (syncState.running || syncState.message) && (
          <div className="bento-card rounded-[20px] border border-line/80 p-4">
            <div className="flex items-center justify-between gap-3">
              <div className="min-w-0 flex-1">
                <p className="truncate text-[13px] font-medium text-foreground">
                  {syncState.message}
                </p>
                {syncState.total > 0 ? (
                  <p className="mt-0.5 text-[11.5px] tabular-nums text-muted">
                    进度 {syncState.completed.toLocaleString()} /{" "}
                    {syncState.total.toLocaleString()}
                    {syncPct !== null && `（${syncPct}%）`}
                    {syncState.downloaded > 0 &&
                      ` · 新增 ${syncState.downloaded.toLocaleString()}`}
                    {syncState.failed > 0 && ` · 失败 ${syncState.failed}`}
                  </p>
                ) : (syncState.downloaded > 0 || syncState.completed > 0) && (
                  <p className="mt-0.5 text-[11.5px] tabular-nums text-muted">
                    已处理 {(syncState.downloaded || syncState.completed).toLocaleString()} 项
                    {syncState.failed > 0 && ` · 失败 ${syncState.failed}`}
                  </p>
                )}
              </div>
              {syncState.running && (
                <button
                  type="button"
                  onClick={() => void api.cancelResourceSync()}
                  className="flex h-8 shrink-0 cursor-pointer items-center gap-1 rounded-full bg-red-500/12 px-3 text-[12px] font-medium text-red-500 transition-colors hover:bg-red-500/20"
                >
                  <Square className="size-3 fill-current" />
                  <span>停止</span>
                </button>
              )}
            </div>
            {syncState.running && (
              <div className="mt-2.5 h-1.5 w-full overflow-hidden rounded-full bg-subtle">
                <div
                  className={cn(
                    "h-full rounded-full bg-accent transition-[width] duration-200",
                    syncPct === null && "w-1/3 animate-pulse",
                  )}
                  style={syncPct !== null ? { width: `${syncPct}%` } : undefined}
                />
              </div>
            )}
          </div>
        )}

        {/* Asymmetric 12-col Bento Grid — Costumes */}
        <div className="grid grid-cols-1 gap-4 md:grid-cols-12">
          <div className="aurora-bento flex flex-col justify-between rounded-[24px] p-6 md:col-span-7">
            <div className="flex items-center justify-between">
              <span className="text-[12.5px] font-medium text-secondary">
                本地可用服装资产
              </span>
              <span className="rounded-full bg-surface/80 px-2.5 py-0.5 text-[11px] font-semibold tabular-nums text-foreground">
                可用率 {availabilityPct}%
              </span>
            </div>

            <div className="my-5 flex items-baseline gap-3">
              <span className="text-[44px] leading-none font-semibold tracking-[-0.03em] tabular-nums text-foreground">
                {summary ? summary.availableGarments.toLocaleString() : "—"}
              </span>
              <span className="text-[13px] tabular-nums text-secondary">
                / {summary ? summary.totalGarments.toLocaleString() : "—"} 总索引
              </span>
            </div>

            <div className="h-2 w-full overflow-hidden rounded-full bg-black/[0.06] dark:bg-white/[0.08]">
              <div
                className="h-full rounded-full bg-accent transition-[width] duration-300"
                style={{ width: `${availabilityPct}%` }}
              />
            </div>
          </div>

          <div className="grid grid-cols-2 gap-3 md:col-span-5">
            <div className="bento-card flex flex-col justify-between rounded-[20px] p-4">
              <span className="text-[11.5px] text-secondary">缺失待补全</span>
              <span className="mt-3 text-[26px] font-semibold tracking-tight tabular-nums text-foreground">
                {summary
                  ? (
                      summary.unavailableGarments + summary.unverifiedGarments
                    ).toLocaleString()
                  : "—"}
              </span>
            </div>
            <div className="bento-card flex flex-col justify-between rounded-[20px] p-4">
              <span className="text-[11.5px] text-secondary">自制服装</span>
              <span className="mt-3 text-[26px] font-semibold tracking-tight tabular-nums text-foreground">
                {summary ? summary.diyCount.toLocaleString() : "—"}
              </span>
            </div>
            <div className="bento-card col-span-2 flex items-center justify-between rounded-[20px] px-4 py-3">
              <div className="flex items-center gap-2 text-[12px] font-medium text-secondary">
                <HardDrive className="size-4" />
                <span>数据占用</span>
              </div>
              <span className="text-[15px] font-semibold tabular-nums text-foreground">
                {summary ? formatBytes(summary.userDataBytes) : "—"}
              </span>
            </div>
          </div>
        </div>

        {/* Building & World Visual Assets Reserve (13 Official Domains) */}
        <div className="bento-card rounded-[24px] p-5">
          <div className="flex flex-wrap items-center justify-between gap-2 pb-4">
            <div className="flex items-center gap-2.5">
              <div className="flex size-8 items-center justify-center rounded-xl bg-accent-soft text-accent">
                <Home className="size-4" />
              </div>
              <div>
                <h2 className="text-[14.5px] font-semibold text-foreground">
                  建造与世界全量资源储备
                </h2>
                {visual && visual.manifestReady && (
                  <p className="text-[11.5px] tabular-nums text-muted">
                    已缓存 {visual.totalCached.toLocaleString()} /{" "}
                    {visual.totalAvailable.toLocaleString()}（{visualPct}%）
                    {visual.hasFurniConfig ? " · 家具配置已就绪" : ""}
                  </p>
                )}
              </div>
            </div>

            <div className="flex flex-wrap items-center gap-1.5">
              <button
                type="button"
                disabled={loadingVisual || isRunning}
                onClick={() => void loadVisual(true)}
                className="flex h-8 cursor-pointer items-center gap-1.5 rounded-full bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 disabled:opacity-45"
              >
                <RefreshCw
                  className={cn("size-3.5", loadingVisual && "animate-spin")}
                />
                <span>拉取官方清单</span>
              </button>
              <button
                type="button"
                disabled={isRunning}
                onClick={() => void handleStartVisualSync(BUILDING_CORE_DOMAINS)}
                className="flex h-8 cursor-pointer items-center gap-1.5 rounded-full bg-accent-soft px-3 text-[12px] font-medium text-accent transition-colors hover:bg-accent/20 disabled:opacity-45"
              >
                <Layers className="size-3.5" />
                <span>补全建造核心 (5 类)</span>
              </button>
              <button
                type="button"
                disabled={isRunning}
                onClick={() => void handleStartVisualSync([])}
                className="flex h-8 cursor-pointer items-center gap-1.5 rounded-full bg-accent px-3.5 text-[12px] font-medium text-accent-fg transition-opacity hover:opacity-92 disabled:opacity-45"
              >
                <CloudDownload className="size-3.5" />
                <span>补全全部 13 类</span>
              </button>
            </div>
          </div>

          <div className="grid grid-cols-2 gap-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5">
            {(visual?.domains ?? []).map((d) => {
              const pct =
                d.total > 0 ? Math.round((d.cached / d.total) * 100) : 0;
              const complete = d.total > 0 && d.cached >= d.total;
              return (
                <button
                  key={d.domain}
                  type="button"
                  disabled={isRunning}
                  onClick={() => void handleStartVisualSync([d.domain])}
                  title={`点击单独补全「${d.label}」`}
                  className="flex cursor-pointer flex-col gap-1.5 rounded-[14px] bg-subtle/50 p-3 text-start transition-colors hover:bg-subtle disabled:cursor-not-allowed disabled:opacity-55"
                >
                  <div className="flex items-center justify-between gap-1">
                    <span className="text-[12.5px] font-semibold text-foreground">
                      {d.label}
                    </span>
                    <span
                      className={cn(
                        "text-[10.5px] font-medium tabular-nums",
                        complete ? "text-emerald-600 dark:text-emerald-400" : "text-muted",
                      )}
                    >
                      {d.total > 0 ? `${pct}%` : "未拉取"}
                    </span>
                  </div>
                  <div className="text-[11px] tabular-nums text-secondary">
                    {d.cached.toLocaleString()}
                    {d.total > 0 ? ` / ${d.total.toLocaleString()}` : ""}
                  </div>
                  <div className="h-1 w-full overflow-hidden rounded-full bg-black/[0.06] dark:bg-white/[0.08]">
                    <div
                      className={cn(
                        "h-full rounded-full transition-[width] duration-300",
                        complete ? "bg-emerald-500" : "bg-accent",
                      )}
                      style={{ width: `${pct}%` }}
                    />
                  </div>
                </button>
              );
            })}
          </div>
        </div>

        {/* Disk Breakdown & Folders */}
        <div className="grid grid-cols-1 gap-4 md:grid-cols-12">
          <div className="bento-card rounded-[24px] p-5 md:col-span-7">
            <h2 className="mb-3 text-[13.5px] font-semibold text-foreground">
              存储占用明细
            </h2>
            <div className="space-y-2.5">
              {diskRows.map((row) => (
                <div
                  key={row.label}
                  className="flex items-center justify-between text-[12.5px]"
                >
                  <span className="text-secondary">{row.label}</span>
                  <span className="font-mono font-medium tabular-nums text-foreground">
                    {formatBytes(row.bytes)}
                  </span>
                </div>
              ))}
            </div>
          </div>

          <div className="bento-card flex flex-col justify-between rounded-[24px] p-5 md:col-span-5">
            <h2 className="mb-3 text-[13.5px] font-semibold text-foreground">
              快捷目录
            </h2>
            <div className="space-y-2">
              {snapshot?.storage.activeDataRoot && (
                <button
                  type="button"
                  onClick={() =>
                    void api.openFolder(snapshot.storage.activeDataRoot)
                  }
                  className="flex w-full cursor-pointer items-center gap-2 rounded-xl bg-subtle/60 px-3 py-2 text-[12.5px] font-medium text-foreground transition-colors hover:bg-subtle"
                >
                  <FolderOpen className="size-4 text-secondary" />
                  <span>打开 UserData 目录</span>
                </button>
              )}
              {snapshot?.storage.resourceRoot && (
                <button
                  type="button"
                  onClick={() =>
                    void api.openFolder(snapshot.storage.resourceRoot)
                  }
                  className="flex w-full cursor-pointer items-center gap-2 rounded-xl bg-subtle/60 px-3 py-2 text-[12.5px] font-medium text-foreground transition-colors hover:bg-subtle"
                >
                  <FolderOpen className="size-4 text-secondary" />
                  <span>打开资源缓存目录</span>
                </button>
              )}
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
