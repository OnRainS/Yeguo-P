import { useState } from "react";
import {
  Check,
  FolderOpen,
  Moon,
  Monitor,
  Plus,

  RefreshCw,
  Sun,
} from "lucide-react";
import { api } from "@/lib/api";
import { cn } from "@/lib/cn";
import { YgToggleGroup, YgToggleItem } from "@/components/ui/Primitives";
import { SAMPLE_THEME_TEMPLATE } from "@/plugins/themes";
import type { FeaturePlugin, ThemePlugin } from "@/plugins/types";
import type { NavTab } from "@/lib/types";

interface PluginsViewProps {
  appearance: boolean;
  scheme: "light" | "dark" | "system";
  onScheme: (value: "light" | "dark" | "system") => void;
  onPreview: (theme: ThemePlugin | null) => void;
  featurePlugins: FeaturePlugin[];
  enabledPlugins: Record<NavTab, boolean>;
  onTogglePlugin: (id: NavTab) => void;
  themes: ThemePlugin[];
  activeThemeId: string;
  dark: boolean;

  onSelectTheme: (id: string) => void;
  onReloadThemes: () => Promise<void>;
  pluginsDir: string | undefined;
  onToast: (msg: string) => void;
}

export function PluginsView({
  appearance, scheme, onScheme, onPreview,
  featurePlugins,
  enabledPlugins,
  onTogglePlugin,
  themes,
  activeThemeId,
  dark,

  onSelectTheme,
  onReloadThemes,
  pluginsDir,
  onToast,
}: PluginsViewProps) {
  const fixedMode = themes.find(t => t.id === activeThemeId && !t.builtIn)?.mode;
  const [installOpen, setInstallOpen] = useState(false);
  const [filename, setFilename] = useState("custom-sky-meadow.json");
  const [jsonContent, setJsonContent] = useState(SAMPLE_THEME_TEMPLATE);
  const [installing, setInstalling] = useState(false);

  const handleInstallTheme = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!filename.trim() || !jsonContent.trim() || installing) return;
    setInstalling(true);
    try {
      await api.installExternalTheme(filename.trim(), jsonContent);
      await onReloadThemes();
      setInstallOpen(false);
      onToast(`已安装皮肤插件 ${filename.trim()}`);
    } catch (err) {
      onToast(`安装失败：${String(err)}`);
    } finally {
      setInstalling(false);
    }
  };

  return (
    <section
      className="min-h-0 flex-1 overflow-y-auto px-1 pb-2"
      style={{ overscrollBehavior: "contain" }}
    >
      <div className="mx-auto max-w-[1080px] space-y-4">
        <header className="flex flex-wrap items-center justify-between gap-3 pt-1 pr-10">
          <h1 className="text-[20px] font-semibold tracking-tight">{appearance ? "外观主题" : "插件管理"}</h1>
          {appearance && (
            <div className="flex items-center gap-2">
              {fixedMode ? <span className="text-sm text-secondary">外部主题 · {fixedMode === "dark" ? "深色" : "浅色"}</span> :
              <YgToggleGroup value={scheme} ariaLabel="外观模式" className="h-8.5 bg-surface shadow-2xs"
                onValueChange={v => onScheme(v as typeof scheme)}>
                <YgToggleItem value="light" className="gap-1"><Sun className="size-3.5"/>浅色</YgToggleItem>
                <YgToggleItem value="dark" className="gap-1"><Moon className="size-3.5"/>深色</YgToggleItem>
                <YgToggleItem value="system" className="gap-1"><Monitor className="size-3.5"/>跟随系统</YgToggleItem>
              </YgToggleGroup>}
              <button
                type="button"
                onClick={() => setInstallOpen((v) => !v)}
                className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-xl bg-accent px-3.5 text-[12px] font-medium text-accent-fg active:scale-[0.96]"
              >
                <Plus className="size-3.5" />
                <span>导入主题</span>
              </button>
              <button
                type="button"
                onClick={() => void onReloadThemes()}
                title="重新扫描本地皮肤目录"
                className="flex size-8.5 cursor-pointer items-center justify-center rounded-xl border border-line bg-surface text-secondary hover:bg-subtle hover:text-foreground"
              >
                <RefreshCw className="size-3.5" />
              </button>
              {pluginsDir && (
                <button
                  type="button"
                  onClick={() => void api.openFolder(pluginsDir)}
                  title="打开皮肤插件目录"
                  className="flex size-8.5 cursor-pointer items-center justify-center rounded-xl border border-line bg-surface text-secondary hover:bg-subtle hover:text-foreground"
                >
                  <FolderOpen className="size-3.5" />
                </button>
              )}
            </div>
          )}
        </header>

        {appearance ? (
          <>
            {installOpen && (
              <form
                onSubmit={handleInstallTheme}
                className="bento-card rounded-[22px] p-5"
              >
                <div className="mb-2.5 flex items-center justify-between gap-2">
                  <span className="text-[13.5px] font-semibold text-foreground">
                    安装自定义皮肤插件（写入 UserData/Plugins/Themes）
                  </span>
                  <input
                    type="text"
                    value={filename}
                    onChange={(e) => setFilename(e.target.value)}
                    className="h-8 w-[196px] rounded-full border border-line bg-subtle/60 px-3 font-mono text-[12px] text-foreground focus:border-accent focus:outline-none"
                  />
                </div>
                <textarea
                  rows={9}
                  value={jsonContent}
                  onChange={(e) => setJsonContent(e.target.value)}
                  className="w-full resize-y rounded-[14px] border border-line bg-subtle/45 p-3 font-mono text-[11.5px] text-foreground focus:border-accent focus:outline-none"
                />
                <div className="mt-3 flex justify-end gap-2">
                  <button
                    type="button"
                    onClick={() => setInstallOpen(false)}
                    className="h-8.5 cursor-pointer rounded-full px-3.5 text-[12px] text-secondary hover:bg-subtle"
                  >
                    取消
                  </button>
                  <button
                    type="submit"
                    disabled={installing}
                    className="h-8.5 cursor-pointer rounded-full bg-accent px-4 text-[12px] font-medium text-accent-fg disabled:opacity-50"
                  >
                    {installing ? "安装中…" : "保存并加载"}
                  </button>
                </div>
              </form>
            )}

            <div className="grid grid-cols-3 gap-3.5 p-0.5">
              {themes.map((theme) => {
                const active = theme.id === activeThemeId;
                const previewTokens =
                  dark && theme.builtIn && theme.darkTokens
                    ? theme.darkTokens
                    : theme.tokens;

                const triad = theme.palette ?? [
                  previewTokens.bgStage,
                  previewTokens.accent,
                  previewTokens.bgSubtle,
                ];

                const swatchBg = (dark ? theme.stageMeshDark : theme.stageMeshLight)
                  ?? `linear-gradient(120deg,${triad.join(",")})`;
                return (
                  <button
                    aria-pressed={active}
                    onPointerEnter={e => { if (e.pointerType === "mouse") onPreview(theme); }}
                    onPointerLeave={() => onPreview(null)}
                    onFocus={e => { if (e.currentTarget.matches(":focus-visible")) onPreview(theme); }}
                    onBlur={() => onPreview(null)}
                    key={theme.id}
                    type="button"
                    onClick={() => { onSelectTheme(theme.id); onPreview(null); }}
                    className={cn(
                      "bento-card flex cursor-pointer flex-col rounded-[20px] p-3 text-start transition-all duration-150 active:scale-[0.985]",
                      active
                        ? "ring-2 ring-accent ring-offset-2 ring-offset-canvas"
                        : "hover:-translate-y-0.5",
                    )}
                  >
                    {/* Theme palette */}
                    <div
                      className="flex h-[clamp(76px,13vh,130px)] w-full flex-col justify-end rounded-[13px] p-2.5"
                      style={{ background: swatchBg }}
                    >
                      <div className="flex items-center justify-between">
                        <div className="flex items-center gap-1.5">
                          {triad.map((hex, idx) => (
                            <span
                              key={`${theme.id}-${hex}-${idx}`}
                              className="size-5.5 rounded-full border-2 border-white/85 shadow-xs dark:border-black/35"
                              style={{ backgroundColor: hex }}
                              title={hex}
                            />
                          ))}
                        </div>
                        {active && (
                          <span
                            className="flex size-5 items-center justify-center rounded-full shadow-xs"
                            style={{
                              backgroundColor: previewTokens.accent,
                              color: previewTokens.accentFg,
                            }}
                          >
                            <Check className="size-3" strokeWidth={2.6} />
                          </span>
                        )}
                      </div>
                    </div>

                    <div className="mt-2.5 flex items-center justify-between gap-2 px-0.5">
                      <span className="truncate text-[13.5px] font-semibold tracking-tight text-foreground">
                        {theme.name}
                      </span>
                      {active && (
                        <span className="text-[11px] font-medium text-accent">
                          当前
                        </span>
                      )}
                    </div>
                  </button>
                );
              })}
            </div>
          </>
        ) : (
          <div className="bento-card divide-y divide-line rounded-[24px] px-5 py-2">
            {featurePlugins.map((plugin) => {
              const Icon = plugin.icon;
              const enabled =
                enabledPlugins[plugin.id] ?? plugin.defaultEnabled;
              return (
                <div
                  key={plugin.id}
                  className="flex items-center justify-between gap-4 py-3.5"
                >
                  <div className="flex min-w-0 flex-1 items-center gap-3.5">
                    <div className="flex size-10 shrink-0 items-center justify-center rounded-[14px] bg-subtle text-foreground">
                      <Icon className="size-4.5" strokeWidth={1.75} />
                    </div>
                    <div className="min-w-0 flex-1">
                      <div className="truncate text-[13.5px] font-semibold text-foreground">
                        {plugin.name}
                      </div>
                      <div className="mt-0.5 truncate text-[12px] text-secondary">
                        {plugin.description}
                      </div>
                    </div>
                  </div>

                  <button
                    type="button"
                    disabled={!plugin.removable}
                    onClick={() => onTogglePlugin(plugin.id)}
                    className={cn(
                      "h-8 shrink-0 rounded-xl px-3.5 text-[12px] font-medium transition-colors",
                      !plugin.removable
                        ? "cursor-not-allowed bg-subtle text-muted opacity-65"
                        : enabled
                          ? "cursor-pointer bg-accent text-accent-fg hover:opacity-90 active:scale-[0.96]"
                          : "cursor-pointer bg-subtle text-foreground hover:bg-subtle/80 active:scale-[0.96]",
                    )}
                  >
                    {!plugin.removable
                      ? "核心常驻"
                      : enabled
                        ? "已启用"
                        : "已停用"}
                  </button>
                </div>
              );
            })}
          </div>
        )}
      </div>
    </section>
  );
}
