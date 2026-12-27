import { useState } from "react";
import { ChevronDown, FolderOpen, Keyboard } from "lucide-react";
import { api } from "@/lib/api";
import { cn } from "@/lib/cn";
import type { AppSnapshotDto } from "@/lib/types";

interface SettingsViewProps {
  snapshot: AppSnapshotDto | null;
  onRefreshCatalog: () => Promise<void>;
  refreshing: boolean;
}

const SHORTCUTS = [
  { keys: "/", label: "聚焦搜索框" },
  { keys: "← / →", label: "图鉴上一页 / 下一页" },
  { keys: "Ctrl + Z", label: "撤销上一步穿戴" },
  { keys: "Ctrl + Y", label: "重做穿戴" },
  { keys: "滚轮", label: "人物整数倍缩放" },
  { keys: "Esc", label: "收起抽屉或弹窗" },
];

export function SettingsView({ snapshot }: SettingsViewProps) {
  const storage = snapshot?.storage;
  const [pathsOpen, setPathsOpen] = useState(false);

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
