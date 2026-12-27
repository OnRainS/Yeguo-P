import * as DialogPrimitive from "@radix-ui/react-dialog";
import {
  BookOpen,
  HardDrive,
  Palette,
  Puzzle,
  Settings,
  X,
} from "lucide-react";
import { GuideView } from "@/components/GuideView";
import { PluginsView } from "@/components/PluginsView";
import { ResourcesView } from "@/components/ResourcesView";
import { SettingsView } from "@/components/SettingsView";
import { cn } from "@/lib/cn";
import type { AppSnapshotDto, NavTab } from "@/lib/types";
import type { FeaturePlugin, ThemePlugin } from "@/plugins/types";

export type MoreSection =
  | "appearance"
  | "plugins"
  | "resources"
  | "settings"
  | "guide";

const MORE_ITEMS: Array<{
  id: MoreSection;
  label: string;
  icon: typeof Settings;
  removable: boolean;
}> = [
  { id: "appearance", label: "外观主题", icon: Palette, removable: false },
  { id: "plugins", label: "插件管理", icon: Puzzle, removable: false },
  { id: "resources", label: "资源管理", icon: HardDrive, removable: true },
  { id: "settings", label: "设置", icon: Settings, removable: false },
  { id: "guide", label: "帮助与关于", icon: BookOpen, removable: true },
];

interface MoreModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  section: MoreSection;
  onSectionChange: (section: MoreSection) => void;
  snapshot: AppSnapshotDto | null;
  refreshing: boolean;
  onRefreshCatalog: () => Promise<void>;
  featurePlugins: FeaturePlugin[];
  enabledPlugins: Record<NavTab, boolean>;
  onTogglePlugin: (id: NavTab) => void;
  themes: ThemePlugin[];
  activeThemeId: string;
  scheme: "light" | "dark" | "system";
  onScheme: (value: "light" | "dark" | "system") => void;
  dark: boolean;
  onPreviewTheme: (theme: ThemePlugin | null) => void;
  onSelectTheme: (id: string) => void;
  onReloadThemes: () => Promise<void>;
  onOpenChangelog: () => void;
  onToast: (msg: string) => void;
}

export function MoreModal({
  open,
  onOpenChange,
  section,
  onSectionChange,
  snapshot,
  refreshing,
  onRefreshCatalog,
  featurePlugins,
  enabledPlugins,
  onTogglePlugin,
  themes,
  activeThemeId,
  scheme,
  onScheme,
  dark,
  onPreviewTheme,
  onSelectTheme,
  onReloadThemes,
  onOpenChangelog,
  onToast,
}: MoreModalProps) {
  const visibleItems = MORE_ITEMS.filter(
    (item) => !item.removable || enabledPlugins[item.id],
  );
  const currentSection = visibleItems.some((i) => i.id === section)
    ? section
    : "appearance";

  return (
    <DialogPrimitive.Root
      open={open}
      onOpenChange={(next) => {
        if (!next) onPreviewTheme(null);
        onOpenChange(next);
      }}
    >
      <DialogPrimitive.Portal>
        <DialogPrimitive.Overlay className="yg-radix-fade fixed inset-0 z-50 bg-black/28 backdrop-blur-[4px]" />
        <DialogPrimitive.Content
          aria-describedby={undefined}
          style={{ overscrollBehavior: "contain" }}
          className="yg-radix-pop bento-card fixed top-1/2 left-1/2 z-50 flex h-[min(640px,calc(100vh-64px))] w-[min(920px,calc(100vw-48px))] -translate-x-1/2 -translate-y-1/2 overflow-hidden rounded-[24px] border border-line focus:outline-none"
        >
          <DialogPrimitive.Title className="sr-only">
            更多功能与设置
          </DialogPrimitive.Title>

          {/* Left Section Rail */}
          <aside className="flex w-[172px] shrink-0 flex-col border-r border-line/75 bg-subtle/35 p-3 select-none">
            <div className="mb-2.5 px-2.5 pt-1 text-[13px] font-semibold tracking-tight text-foreground">
              更多
            </div>
            <nav className="flex flex-1 flex-col gap-1" aria-label="更多功能导航">
              {visibleItems.map((item) => {
                const Icon = item.icon;
                const isCurrent = currentSection === item.id;
                return (
                  <div
                    key={item.id}
                    className={
                      item.id === "guide"
                        ? "mt-auto border-t border-line/70 pt-2"
                        : undefined
                    }
                  >
                    <button
                      type="button"
                      onClick={() => {
                        onPreviewTheme(null);
                        onSectionChange(item.id);
                      }}
                      className={cn(
                        "flex h-9 w-full cursor-pointer items-center gap-2.5 rounded-xl px-3 text-[13px] transition-colors duration-150 active:scale-[0.98]",
                        isCurrent
                          ? "bg-accent font-semibold text-accent-fg shadow-[0_3px_10px_rgba(15,23,42,0.14)]"
                          : "font-medium text-secondary hover:bg-subtle hover:text-foreground",
                      )}
                    >
                      <Icon
                        className="size-4 shrink-0"
                        strokeWidth={isCurrent ? 2 : 1.75}
                      />
                      <span className="truncate">{item.label}</span>
                    </button>
                  </div>
                );
              })}
            </nav>
          </aside>

          {/* Right Content Pane */}
          <div className="relative flex min-h-0 min-w-0 flex-1 flex-col bg-canvas/45">
            <DialogPrimitive.Close
              aria-label="关闭"
              className="absolute top-3.5 right-3.5 z-20 flex size-8 cursor-pointer items-center justify-center rounded-xl text-muted transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.94]"
            >
              <X className="size-4" />
            </DialogPrimitive.Close>

            <div className="flex min-h-0 flex-1 flex-col overflow-hidden px-5 pt-4 pb-5">
              {(currentSection === "appearance" ||
                currentSection === "plugins") && (
                <PluginsView
                  appearance={currentSection === "appearance"}
                  onPreview={onPreviewTheme}
                  scheme={scheme}
                  onScheme={onScheme}
                  featurePlugins={featurePlugins}
                  enabledPlugins={enabledPlugins}
                  onTogglePlugin={onTogglePlugin}
                  themes={themes}
                  activeThemeId={activeThemeId}
                  dark={dark}
                  onSelectTheme={onSelectTheme}
                  onReloadThemes={onReloadThemes}
                  pluginsDir={snapshot?.storage.pluginsDir}
                  onToast={onToast}
                />
              )}
              {currentSection === "resources" && (
                <ResourcesView
                  snapshot={snapshot}
                  onRefreshCatalog={onRefreshCatalog}
                  refreshing={refreshing}
                  onToast={onToast}
                />
              )}
              {currentSection === "settings" && (
                <SettingsView
                  snapshot={snapshot}
                  onRefreshCatalog={onRefreshCatalog}
                  refreshing={refreshing}
                  onOpenChangelog={onOpenChangelog}
                />
              )}
              {currentSection === "guide" && <GuideView />}
            </div>
          </div>
        </DialogPrimitive.Content>
      </DialogPrimitive.Portal>
    </DialogPrimitive.Root>
  );
}
