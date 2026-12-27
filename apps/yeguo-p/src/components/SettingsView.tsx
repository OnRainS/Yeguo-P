import { useEffect, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import { ChevronDown, Download, FileText, FolderOpen, Keyboard, RefreshCw } from "lucide-react";
import { api, isTauriRuntime } from "@/lib/api";
import { cn } from "@/lib/cn";
import type { AppSnapshotDto, SoftwareUpdateSnapshotDto } from "@/lib/types";

interface SettingsViewProps {
  snapshot: AppSnapshotDto | null;
  onRefreshCatalog: () => Promise<void>;
  refreshing: boolean;
  onOpenChangelog: () => void;
}

const SHORTCUTS = [
  { keys: "/", label: "聚焦搜索框" },
  { keys: "← / →", label: "图鉴上一页 / 下一页" },
  { keys: "Ctrl + Z", label: "撤销上一步穿戴" },
  { keys: "Ctrl + Y", label: "重做穿戴" },
  { keys: "滚轮", label: "人物整数倍缩放" },
  { keys: "Esc", label: "收起抽屉或弹窗" },
];

export function SettingsView({ snapshot, onOpenChangelog }: SettingsViewProps) {
  const storage = snapshot?.storage;
  const [pathsOpen, setPathsOpen] = useState(false);
  const [update, setUpdate] = useState<SoftwareUpdateSnapshotDto | null>(null);
  const [applying, setApplying] = useState(false);

  useEffect(() => {
    if (!isTauriRuntime()) return;
    void api.getSoftwareUpdateState().then(setUpdate).catch(() => {});
    let unlisten: (() => void) | null = null;
    void listen<SoftwareUpdateSnapshotDto>("software-update://state", (ev) => {
      setUpdate(ev.payload);
    }).then((fn) => {
      unlisten = fn;
    });
    return () => {
      unlisten?.();
    };
  }, []);

  const handleCheckUpdate = async () => {
    if (!isTauriRuntime()) return;
    try {
      const next = await api.checkSoftwareUpdate(true);
      setUpdate(next);
    } catch {
      // state emitted by backend
    }
  };

  const handleApplyUpdate = async () => {
    if (!isTauriRuntime() || applying) return;
    setApplying(true);
    try {
      await api.applySoftwareUpdate();
    } catch {
      setApplying(false);
    }
  };

  const updateBusy =
    update?.stage === "checking" || update?.stage === "downloading";

  const updateStatusText = (() => {
    if (!update) return "正在读取版本信息…";
    if (update.stage === "checking") return "正在检查更新…";
    if (update.stage === "downloading") {
      return `正在下载 v${update.latest ?? ""}（${update.progress}%）`;
    }
    if (update.stage === "ready" && update.canApply) {
      return `v${update.latest ?? ""} 已就绪，重启即可完成更新`;
    }
    if (update.stage === "current") return "已是最新版本";
    if (update.stage === "failed") return update.error || "检查更新失败，请稍后重试";
    if (!update.installed && update.latest) {
      return `发现新版本 v${update.latest}（当前为便携模式）`;
    }
    if (!update.installed) return "便携运行模式";
    return "可随时检查新版本";
  })();

  const primaryRows = storage
    ? [
        { label: "用户数据目录", value: storage.activeDataRoot },
        { label: "服装资源目录", value: storage.resourceRoot },
        { label: "皮肤插件目录", value: storage.pluginsDir },
        { label: "创作工坊目录", value: storage.projectsDir },
      ]
    : [];

  const advancedRows = storage
    ? [
        { label: "安装根目录", value: storage.installationRoot },
        { label: "只读源资源目录", value: storage.sourceRoot },
        { label: "WebView2 缓存", value: storage.webviewCacheDir },
        { label: "诊断日志目录", value: storage.logsDir },
      ]
    : [];

  return (
    <section
      className="min-h-0 flex-1 overflow-y-auto px-1 pb-2"
      style={{ overscrollBehavior: "contain" }}
    >
      <div className="mx-auto max-w-[960px] space-y-4">
        <header className="flex items-center justify-between pt-1">
          <h1 className="text-[20px] font-semibold tracking-[-0.025em] text-foreground">
            设置
          </h1>
        </header>

        {/* Software update card */}
        <div className="bento-card rounded-[22px] p-5">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-center gap-2.5">
              <Download className="size-4 text-secondary" strokeWidth={1.75} />
              <div>
                <div className="flex items-center gap-2">
                  <h2 className="text-[14px] font-semibold text-foreground">
                    软件更新
                  </h2>
                  <span className="rounded-md bg-subtle px-1.5 py-0.5 font-mono text-[11px] font-medium text-secondary">
                    v{update?.currentVersion ?? "0.3.0"}
                  </span>
                </div>
                <p
                  className={cn(
                    "mt-0.5 text-[12px]",
                    update?.stage === "failed"
                      ? "text-red-500"
                      : update?.stage === "ready"
                        ? "text-emerald-600 dark:text-emerald-400"
                        : "text-muted",
                  )}
                >
                  {updateStatusText}
                </p>
              </div>
            </div>

            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={onOpenChangelog}
                className="flex h-8 cursor-pointer items-center gap-1.5 rounded-lg bg-subtle px-3 text-[12px] font-medium text-secondary transition-colors hover:text-foreground"
              >
                <FileText className="size-3.5" />
                <span>更新日志</span>
              </button>
              {update?.canApply ? (
                <button
                  type="button"
                  disabled={applying}
                  onClick={() => void handleApplyUpdate()}
                  className="flex h-8 cursor-pointer items-center gap-1.5 rounded-lg bg-accent px-3.5 text-[12px] font-medium text-accent-fg transition-opacity hover:opacity-92 disabled:opacity-60"
                >
                  <Download className="size-3.5" />
                  <span>{applying ? "正在重启更新…" : "立即重启并更新"}</span>
                </button>
              ) : (
                <button
                  type="button"
                  disabled={updateBusy}
                  onClick={() => void handleCheckUpdate()}
                  className="flex h-8 cursor-pointer items-center gap-1.5 rounded-lg bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 disabled:opacity-60"
                >
                  <RefreshCw
                    className={cn("size-3.5", updateBusy && "animate-spin")}
                  />
                  <span>{updateBusy ? "检查中…" : "检查更新"}</span>
                </button>
              )}
            </div>
          </div>

          {update?.stage === "downloading" && (
            <div className="mt-3 h-1.5 w-full overflow-hidden rounded-full bg-subtle">
              <div
                className="h-full rounded-full bg-accent transition-all duration-150"
                style={{ width: `${Math.max(2, Math.min(100, update.progress))}%` }}
              />
            </div>
          )}
        </div>

        {/* Shortcuts card */}
        <div className="bento-card rounded-[22px] p-5">
          <div className="mb-3.5 flex items-center gap-2">
            <Keyboard className="size-4 text-secondary" strokeWidth={1.75} />
            <h2 className="text-[14px] font-semibold text-foreground">
              快捷键
            </h2>
          </div>
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
            {SHORTCUTS.map((s) => (
              <div
                key={s.keys}
                className="flex items-center justify-between rounded-xl bg-subtle/55 px-3.5 py-2.5"
              >
                <span className="text-[12.5px] text-foreground">{s.label}</span>
                <kbd className="rounded-lg border border-line bg-surface px-2 py-0.5 font-mono text-[11px] font-medium text-secondary">
                  {s.keys}
                </kbd>
              </div>
            ))}
          </div>
        </div>

        {/* Storage paths card (primary dirs visible, diagnostic dirs collapsed) */}
        <div className="bento-card rounded-[22px] p-5">
          <div className="mb-3.5 flex items-center gap-2">
            <FolderOpen className="size-4 text-secondary" strokeWidth={1.75} />
            <h2 className="text-[14px] font-semibold text-foreground">
              常用目录
            </h2>
          </div>
          <div className="divide-y divide-line">
            {primaryRows.map((row) => (
              <div
                key={row.label}
                className="flex items-center justify-between gap-3 py-2.5 first:pt-0 last:pb-0"
              >
                <div className="min-w-0 flex-1">
                  <div className="text-[13px] font-medium text-foreground">
                    {row.label}
                  </div>
                  <div className="mt-0.5 truncate font-mono text-[11.5px] text-muted">
                    {row.value}
                  </div>
                </div>
                <button
                  type="button"
                  onClick={() => void api.openFolder(row.value)}
                  className="h-7.5 shrink-0 cursor-pointer rounded-lg bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80"
                >
                  打开
                </button>
              </div>
            ))}
          </div>

          {advancedRows.length > 0 && (
            <div className="mt-3 border-t border-line pt-3">
              <button
                type="button"
                onClick={() => setPathsOpen((v) => !v)}
                className="flex cursor-pointer items-center gap-1.5 text-[12px] font-medium text-secondary transition-colors hover:text-foreground"
              >
                <ChevronDown
                  className={cn(
                    "size-3.5 transition-transform",
                    pathsOpen && "rotate-180",
                  )}
                />
                <span>{pathsOpen ? "收起系统与缓存路径" : "展开系统与缓存路径"}</span>
              </button>
              {pathsOpen && (
                <div className="mt-2.5 divide-y divide-line">
                  {advancedRows.map((row) => (
                    <div
                      key={row.label}
                      className="flex items-center justify-between gap-3 py-2 first:pt-0 last:pb-0"
                    >
                      <div className="min-w-0 flex-1">
                        <div className="text-[12.5px] font-medium text-secondary">
                          {row.label}
                        </div>
                        <div className="mt-0.5 truncate font-mono text-[11px] text-muted">
                          {row.value}
                        </div>
                      </div>
                      <button
                        type="button"
                        onClick={() => void api.openFolder(row.value)}
                        className="h-7 shrink-0 cursor-pointer rounded-lg bg-subtle px-2.5 text-[11.5px] font-medium text-secondary transition-colors hover:text-foreground"
                      >
                        打开
                      </button>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}
        </div>
      </div>
    </section>
  );
}
