import { useEffect, useState } from "react";
import { getCurrentWindow } from "@tauri-apps/api/window";
import {
  BookOpen,
  Copy,
  Gamepad2,
  Minus,
  MoreHorizontal,
  PenTool,
  Shirt,
  Square,
  X,
} from "lucide-react";
import { motion } from "motion/react";
import { isTauriRuntime } from "@/lib/api";
import { cn } from "@/lib/cn";
import yeguoLogo from "@/assets/yeguo-logo.png";
import type { NavTab } from "@/lib/types";

export type PrimaryNavGroup = "catalog" | "wardrobe" | "studio" | "light";

interface TopNavProps {
  activeTab: NavTab;
  moreOpen: boolean;
  enabledPlugins: Record<NavTab, boolean>;
  onSelectGroup: (group: PrimaryNavGroup) => void;
  onOpenMore: () => void;
}

function groupOfTab(tab: NavTab): PrimaryNavGroup | null {
  if (
    tab === "catalog" ||
    tab === "sets" ||
    tab === "favorites" ||
    tab === "diy"
  ) {
    return "catalog";
  }
  if (tab === "wardrobe") {
    return "wardrobe";
  }
  if (tab === "studio") return "studio";
  if (tab === "light") return "light";
  return null;
}

export function TopNav({
  activeTab,
  moreOpen,
  enabledPlugins,
  onSelectGroup,
  onOpenMore,
}: TopNavProps) {
  const [maximized, setMaximized] = useState(false);

  useEffect(() => {
    if (!isTauriRuntime()) return;
    const win = getCurrentWindow();
    let active = true;
    const sync = () => {
      void win.isMaximized().then((v) => {
        if (active) setMaximized(v);
      });
    };
    sync();
    const unlistenPromise = win.onResized(sync);
    return () => {
      active = false;
      void unlistenPromise.then((fn) => fn());
    };
  }, []);

  const handleMinimize = () => {
    if (isTauriRuntime()) void getCurrentWindow().minimize();
  };
  const handleToggleMaximize = () => {
    if (isTauriRuntime()) void getCurrentWindow().toggleMaximize();
  };
  const handleClose = () => {
    if (isTauriRuntime()) void getCurrentWindow().close();
  };

  const activeGroup = groupOfTab(activeTab);

  const primaryItems: Array<{
    id: PrimaryNavGroup;
    label: string;
    icon: typeof BookOpen;
  }> = [
    { id: "catalog", label: "图鉴", icon: BookOpen },
    ...(enabledPlugins.wardrobe || enabledPlugins.diy
      ? [{ id: "wardrobe" as const, label: "衣柜", icon: Shirt }]
      : []),
    ...(enabledPlugins.studio
      ? [{ id: "studio" as const, label: "创作", icon: PenTool }]
      : []),
    ...(enabledPlugins.light
      ? [{ id: "light" as const, label: "游戏", icon: Gamepad2 }]
      : []),
  ];

  return (
    <header
      data-tauri-drag-region
      onDoubleClick={(e) => {
        if ((e.target as HTMLElement).closest("button, a, input")) return;
        handleToggleMaximize();
      }}
      className="relative z-30 flex h-[54px] shrink-0 items-center justify-between overflow-hidden px-4 pt-1.5 pb-1 min-[1180px]:px-5 select-none"
    >
      {/* Left: Brand Emblem + Wordmark */}
      <button
        type="button"
        onClick={() => onSelectGroup("catalog")}
        className="relative z-10 flex shrink-0 cursor-pointer items-center gap-2 rounded-xl py-1 pr-2 text-foreground transition-opacity hover:opacity-80"
      >
        <img
          src={yeguoLogo}
          alt="YeGuo P"
          draggable={false}
          style={{ imageRendering: "pixelated" }}
          className="size-7 shrink-0 object-contain select-none"
        />
        <span className="text-[15px] font-semibold tracking-[-0.025em] text-foreground">
          YeGuo P
        </span>
      </button>

      {/* Center: Unified Segmented Primary Navigation */}
      <nav
        className="absolute left-1/2 z-10 flex -translate-x-1/2 items-center gap-1 rounded-2xl bg-surface/85 p-1 shadow-xs"
        aria-label="主导航"
      >
        {primaryItems.map((item) => {
          const Icon = item.icon;
          const isCurrent = activeGroup === item.id;
          return (
            <button
              key={item.id}
              type="button"
              aria-current={isCurrent ? "page" : undefined}
              onClick={() => onSelectGroup(item.id)}
              className={cn(
                "relative flex h-8 cursor-pointer items-center gap-2 rounded-xl px-4 text-[13px] tracking-[-0.01em] transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent active:scale-[0.97]",
                isCurrent
                  ? "font-semibold text-accent-fg"
                  : "font-medium text-secondary hover:bg-subtle hover:text-foreground",
              )}
            >
              {isCurrent && (
                <motion.span
                  layoutId="top-capsule-active"
                  transition={{ type: "spring", duration: 0.28, bounce: 0 }}
                  className="absolute inset-0 rounded-xl bg-accent shadow-[0_4px_14px_rgba(15,23,42,0.16)]"
                />
              )}
              <Icon
                className="relative z-10 size-4 shrink-0"
                strokeWidth={isCurrent ? 2 : 1.7}
                aria-hidden="true"
              />
              <span className="relative z-10 whitespace-nowrap">
                {item.label}
              </span>
            </button>
          );
        })}
      </nav>

      {/* Right: More Modal Trigger + Integrated Frameless Window Controls */}
      <div className="relative z-10 flex shrink-0 items-center gap-1.5">
        <button
          type="button"
          onClick={onOpenMore}
          aria-label="更多功能与设置"
          aria-haspopup="dialog"
          aria-expanded={moreOpen}
          className={cn(
            "flex h-8.5 cursor-pointer items-center gap-1.5 rounded-xl border px-3 text-[12.5px] font-medium transition-colors duration-150 active:scale-[0.96]",
            moreOpen
              ? "border-accent/25 bg-accent-soft text-accent"
              : "border-line bg-surface/85 text-secondary hover:border-line-strong hover:bg-surface hover:text-foreground",
          )}
        >
          <MoreHorizontal className="size-4" strokeWidth={1.85} />
          <span className="hidden min-[560px]:inline">更多</span>
        </button>

        <span className="mx-0.5 h-4 w-px bg-line" aria-hidden="true" />

        <div className="flex items-center gap-0.5" role="group" aria-label="窗口控制">
          <button
            type="button"
            onClick={handleMinimize}
            aria-label="最小化"
            title="最小化"
            className="flex size-8 cursor-pointer items-center justify-center rounded-lg text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.94]"
          >
            <Minus className="size-3.5" strokeWidth={1.9} />
          </button>
          <button
            type="button"
            onClick={handleToggleMaximize}
            aria-label={maximized ? "还原窗口" : "最大化"}
            title={maximized ? "还原窗口" : "最大化"}
            className="flex size-8 cursor-pointer items-center justify-center rounded-lg text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.94]"
          >
            {maximized ? (
              <Copy className="size-3" strokeWidth={1.9} />
            ) : (
              <Square className="size-3" strokeWidth={1.9} />
            )}
          </button>
          <button
            type="button"
            onClick={handleClose}
            aria-label="关闭窗口"
            title="关闭"
            className="flex size-8 cursor-pointer items-center justify-center rounded-lg text-secondary transition-colors hover:bg-red-500/90 hover:text-white active:scale-[0.94]"
          >
            <X className="size-4" strokeWidth={1.9} />
          </button>
        </div>
      </div>
    </header>
  );
}
