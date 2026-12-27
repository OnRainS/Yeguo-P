import { Moon, PanelLeftClose, PanelLeftOpen, Sun } from "lucide-react";
import { AnimatePresence, motion } from "motion/react";
import { cn } from "@/lib/cn";
import type { FeaturePlugin } from "@/plugins/types";
import type { AppSnapshotDto, NavTab } from "@/lib/types";

interface SidebarProps {
  plugins: FeaturePlugin[];
  activeTab: NavTab;
  onSelectTab: (tab: NavTab) => void;
  snapshot: AppSnapshotDto | null;
  dark: boolean;
  onToggleTheme: () => void;
  collapsed: boolean;
  onToggleCollapsed: () => void;
}

const GROUP_DIVIDERS = new Set<NavTab>(["diy", "resources"]);

export function Sidebar({
  plugins,
  activeTab,
  onSelectTab,
  snapshot,
  dark,
  onToggleTheme,
  collapsed,
  onToggleCollapsed,
}: SidebarProps) {
  return (
    <aside
      className={cn(
        "flex h-full shrink-0 flex-col border-r border-line bg-surface transition-[width] duration-200 ease-out select-none",
        collapsed ? "w-[60px]" : "w-[164px] min-[1180px]:w-[184px]",
      )}
    >
      {/* Brand header */}
      <div
        className={cn(
          "flex items-center pt-4 pb-3",
          collapsed ? "justify-center px-2" : "justify-between gap-2 px-3.5",
        )}
      >
        <div className="flex min-w-0 items-center gap-2.5">
          <div className="flex size-8 shrink-0 items-center justify-center rounded-[10px] bg-accent text-accent-fg shadow-xs">
            <svg
              viewBox="0 0 24 24"
              className="size-4"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="M12 3L4 8.5V15.5L12 21L20 15.5V8.5L12 3Z" />
              <path d="M12 12L20 8.5" />
              <path d="M12 12V21" />
              <path d="M12 12L4 8.5" />
            </svg>
          </div>
          {!collapsed && (
            <div className="min-w-0 flex-1">
              <div className="truncate text-[14.5px] font-semibold tracking-tight text-foreground">
                YeGuo P
              </div>
              <div className="truncate text-[10.5px] text-muted">
                Rust Core
              </div>
            </div>
          )}
        </div>

        {!collapsed && (
          <button
            type="button"
            onClick={onToggleCollapsed}
            title="收起侧栏"
            aria-label="收起侧栏"
            className="flex size-7 shrink-0 cursor-pointer items-center justify-center rounded-[8px] text-muted transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.96]"
          >
            <PanelLeftClose className="size-3.5" strokeWidth={1.75} />
          </button>
        )}
      </div>

      {/* Pluggable navigation with semantic space grouping */}
      <nav
        className={cn(
          "scrollbar-none flex min-h-0 flex-1 flex-col gap-0.5 overflow-y-auto py-1.5",
          collapsed ? "px-2" : "px-2.5",
        )}
        style={{ overscrollBehavior: "contain" }}
        aria-label="主导航"
      >
        {plugins.map((plugin, idx) => {
          const Icon = plugin.icon;
          const active = activeTab === plugin.id;
          const count = plugin.badgeCount?.(snapshot);
          const groupBreak = idx > 0 && GROUP_DIVIDERS.has(plugin.id);

          return (
            <button
              key={plugin.id}
              type="button"
              title={
                collapsed
                  ? typeof count === "number"
                    ? `${plugin.name} (${count.toLocaleString()})`
                    : plugin.name
                  : undefined
              }
              onClick={() => onSelectTab(plugin.id)}
              className={cn(
                "relative flex h-8.5 w-full shrink-0 cursor-pointer items-center rounded-[9px] text-[13px] font-medium transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent active:scale-[0.97]",
                collapsed ? "justify-center px-0" : "gap-2.5 px-2.5",
                groupBreak && "mt-3",
                active
                  ? "text-foreground"
                  : "text-secondary hover:bg-subtle/70 hover:text-foreground",
              )}
            >
              {active && (
                <motion.span
                  layoutId="nav-active-pill"
                  transition={{ type: "spring", duration: 0.35, bounce: 0 }}
                  className="absolute inset-0 rounded-[9px] border border-line bg-subtle"
                />
              )}
              <Icon
                className={cn(
                  "relative z-10 size-4 shrink-0 transition-colors duration-150",
                  active ? "text-accent" : "text-secondary",
                )}
                strokeWidth={active ? 2 : 1.6}
                aria-hidden="true"
              />
              {!collapsed && (
                <>
                  <span className="relative z-10 min-w-0 flex-1 truncate text-start">
                    {plugin.name}
                  </span>
                  {typeof count === "number" && count > 0 && (
                    <span className="relative z-10 hidden shrink-0 rounded-md px-1 text-[10.5px] tabular-nums text-muted min-[1180px]:inline">
                      {count.toLocaleString()}
                    </span>
                  )}
                </>
              )}
            </button>
          );
        })}
      </nav>

      {/* Bottom controls */}
      <div
        className={cn(
          "flex flex-col gap-1 border-t border-line py-2",
          collapsed ? "items-center px-2" : "px-2.5",
        )}
      >
        {collapsed && (
          <button
            type="button"
            onClick={onToggleCollapsed}
            title="展开侧栏"
            aria-label="展开侧栏"
            className="flex size-8.5 cursor-pointer items-center justify-center rounded-[9px] text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.96]"
          >
            <PanelLeftOpen className="size-4" strokeWidth={1.75} />
          </button>
        )}

        <button
          type="button"
          onClick={onToggleTheme}
          title={dark ? "切换到浅色外观" : "切换到深色外观"}
          className={cn(
            "flex h-8.5 cursor-pointer items-center rounded-[9px] text-[12.5px] font-medium text-secondary transition-colors duration-150 hover:bg-subtle hover:text-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent active:scale-[0.96]",
            collapsed ? "w-8.5 justify-center px-0" : "w-full gap-2.5 px-2.5",
          )}
          aria-label={dark ? "切换到浅色主题" : "切换到深色主题"}
        >
          <span className="relative flex size-4 shrink-0 items-center justify-center">
            <AnimatePresence mode="popLayout" initial={false}>
              {dark ? (
                <motion.span
                  key="sun"
                  initial={{ opacity: 0, scale: 0.25, filter: "blur(4px)" }}
                  animate={{ opacity: 1, scale: 1, filter: "blur(0px)" }}
                  exit={{ opacity: 0, scale: 0.25, filter: "blur(4px)" }}
                  transition={{ type: "spring", duration: 0.3, bounce: 0 }}
                >
                  <Sun className="size-4" strokeWidth={1.75} />
                </motion.span>
              ) : (
                <motion.span
                  key="moon"
                  initial={{ opacity: 0, scale: 0.25, filter: "blur(4px)" }}
                  animate={{ opacity: 1, scale: 1, filter: "blur(0px)" }}
                  exit={{ opacity: 0, scale: 0.25, filter: "blur(4px)" }}
                  transition={{ type: "spring", duration: 0.3, bounce: 0 }}
                >
                  <Moon className="size-4" strokeWidth={1.75} />
                </motion.span>
              )}
            </AnimatePresence>
          </span>
          {!collapsed && (
            <span className="min-w-0 flex-1 truncate text-start">
              {dark ? "浅色外观" : "深色外观"}
            </span>
          )}
        </button>
      </div>
    </aside>
  );
}
