import { useCallback, useEffect, useRef, useState } from "react";
import {
  LogicalSize,
  PhysicalPosition,
  currentMonitor,
  getCurrentWindow,
} from "@tauri-apps/api/window";
import {
  ArrowLeft,
  Maximize2,
  Minimize2,
  Minus,
  RefreshCw,
  RotateCcw,
  Sparkles,
  X,
} from "lucide-react";
import logoOfficial from "@/assets/channels/official.png";
import logoQq from "@/assets/channels/qq.png";
import logo4399 from "@/assets/channels/4399.png";
import logo7k7k from "@/assets/channels/7k7k.png";
import logo2144 from "@/assets/channels/2144.png";
import { api, isTauriRuntime } from "@/lib/api";
import { cn } from "@/lib/cn";
import type {
  AppSnapshotDto,
  LightBridgeSnapshotDto,
} from "@/lib/types";

interface ChannelDef {
  id: string;
  label: string;
  url: string;
  logo: string;
  baseWidth: number;
  baseHeight: number;
}

type ZoomMode = "1x" | "fit" | "1.5x" | "2x";

const ZOOM_OPTIONS: { id: ZoomMode; label: string }[] = [
  { id: "1x", label: "1×" },
  { id: "fit", label: "适配" },
  { id: "1.5x", label: "1.5×" },
  { id: "2x", label: "2×" },
];

const DEFAULT_CHANNELS: ChannelDef[] = [
  {
    id: "official",
    label: "官方服",
    url: "https://www.picatown.com/info/",
    logo: logoOfficial,
    baseWidth: 950,
    baseHeight: 562,
  },
  {
    id: "qq",
    label: "腾讯服",
    url: "https://game.qzone.qq.com/1105053800",
    logo: logoQq,
    baseWidth: 950,
    baseHeight: 562,
  },
  {
    id: "4399",
    label: "4399",
    url: "https://my.4399.com/yxpkt/",
    logo: logo4399,
    baseWidth: 950,
    baseHeight: 562,
  },
  {
    id: "7k7k",
    label: "7k7k",
    url: "https://news.7k7k.com/pkt/",
    logo: logo7k7k,
    baseWidth: 950,
    baseHeight: 562,
  },
  {
    id: "2144",
    label: "2144",
    url: "https://web.2144.cn/pkt",
    logo: logo2144,
    baseWidth: 950,
    baseHeight: 562,
  },
];

interface LightLauncherViewProps {
  active: boolean;
  overlayOpen: boolean;
  snapshot: AppSnapshotDto | null;
  immersive: boolean;
  onToggleImmersive: () => void;
  onExitImmersive: () => void;
  onToast: (msg: string) => void;
}

export function LightLauncherView({
  active,
  overlayOpen,
  snapshot,
  immersive,
  onToggleImmersive,
  onExitImmersive,
  onToast,
}: LightLauncherViewProps) {
  const [bridge, setBridge] = useState<LightBridgeSnapshotDto | null>(null);
  const [activeChannel, setActiveChannel] = useState<ChannelDef | null>(null);
  const [autoSync, setAutoSync] = useState(true);
  const [zoomMode, setZoomMode] = useState<ZoomMode>("1x");
  const [canvasSize, setCanvasSize] = useState<{ w: number; h: number }>({
    w: 0,
    h: 0,
  });

  const canvasRef = useRef<HTMLDivElement | null>(null);
  const stageRef = useRef<HTMLDivElement | null>(null);
  const embeddedRef = useRef(false);
  const lastSyncedRevRef = useRef<number | null>(null);

  const connected = Boolean(bridge?.canApplyLocalOutfit && bridge?.actorId);
  const actorLabel = bridge?.actorName?.trim() || "已进服";

  const frameSize = (() => {
    const bw = activeChannel?.baseWidth ?? 950;
    const bh = activeChannel?.baseHeight ?? 562;
    const pad = immersive ? 0 : 12;
    const availW = Math.max(0, canvasSize.w - pad);
    const availH = Math.max(0, canvasSize.h - pad);
    if (availW < 100 || availH < 100) {
      return { width: bw, height: bh };
    }
    const maxScale = Math.min(availW / bw, availH / bh);
    let targetScale: number;
    if (zoomMode === "fit") {
      targetScale = maxScale;
    } else if (zoomMode === "1.5x") {
      targetScale = Math.min(1.5, maxScale);
    } else if (zoomMode === "2x") {
      targetScale = Math.min(2.0, maxScale);
    } else {
      targetScale = Math.min(1.0, maxScale);
    }
    return {
      width: Math.max(100, Math.round(bw * targetScale)),
      height: Math.max(100, Math.round(bh * targetScale)),
    };
  })();

  // Poll live private bridge status
  useEffect(() => {
    if (!isTauriRuntime()) return;
    const poll = () => {
      api
        .getLightBridgeState()
        .then(setBridge)
        .catch(() => {});
    };
    poll();
    const timer = window.setInterval(poll, active ? 1200 : 2500);
    return () => window.clearInterval(timer);
  }, [active]);

  // Auto-sync any outfit change in YeGuo P directly onto the live Flash character
  useEffect(() => {
    if (!autoSync || !connected || !snapshot) return;
    if (lastSyncedRevRef.current === null) {
      lastSyncedRevRef.current = snapshot.previewRevision;
      return;
    }
    if (lastSyncedRevRef.current === snapshot.previewRevision) return;
    lastSyncedRevRef.current = snapshot.previewRevision;
    void api.lightBridgeApplyLocalOutfit(snapshot.outfit.slots).catch(() => {});
  }, [autoSync, connected, snapshot]);

  const syncBounds = useCallback(() => {
    if (!embeddedRef.current || !stageRef.current || !isTauriRuntime()) return;
    const rect = stageRef.current.getBoundingClientRect();
    if (rect.width < 100 || rect.height < 100) return;
    void api
      .lightEmbedBounds(rect.left, rect.top, rect.width, rect.height)
      .catch(() => {});
  }, []);

  // Measure outer themed canvas to size the crisp aspect-locked game frame
  useEffect(() => {
    if (!activeChannel || !canvasRef.current) return;
    const el = canvasRef.current;
    const update = () => {
      const rect = el.getBoundingClientRect();
      setCanvasSize((prev) =>
        Math.abs(prev.w - rect.width) < 1 && Math.abs(prev.h - rect.height) < 1
          ? prev
          : { w: rect.width, h: rect.height },
      );
    };
    update();
    const ro = new ResizeObserver(update);
    ro.observe(el);
    window.addEventListener("resize", update);
    return () => {
      ro.disconnect();
      window.removeEventListener("resize", update);
    };
  }, [activeChannel]);

  // Keep embedded Win32 CEF84 child window aligned with the exact game frame
  useEffect(() => {
    if (!activeChannel || !stageRef.current) return;
    const el = stageRef.current;
    const ro = new ResizeObserver(() => {
      syncBounds();
    });
    ro.observe(el);
    window.addEventListener("resize", syncBounds);
    return () => {
      ro.disconnect();
      window.removeEventListener("resize", syncBounds);
    };
  }, [activeChannel, syncBounds]);

  const resizeWindowForZoom = useCallback(
    async (mode: ZoomMode, isImmersive: boolean) => {
      if (!isTauriRuntime() || !activeChannel || mode === "fit") return;
      const factor = mode === "2x" ? 2.0 : mode === "1.5x" ? 1.5 : 1.0;
      const gameW = Math.round(activeChannel.baseWidth * factor);
      const gameH = Math.round(activeChannel.baseHeight * factor);
      const chromeW = isImmersive ? 0 : 42 + 288;
      const chromeH = isImmersive ? 32 : 136;
      const desiredW = gameW + chromeW;
      const desiredH = isImmersive
        ? gameH + chromeH
        : Math.max(gameH + chromeH, mode === "1x" ? 740 : gameH + chromeH);
      try {
        const win = getCurrentWindow();
        if (await win.isMaximized()) {
          await win.unmaximize();
        }
        const monitor = await currentMonitor();
        const scale = monitor?.scaleFactor ?? (window.devicePixelRatio || 1);
        const maxW = monitor ? Math.floor(monitor.size.width / scale) - 16 : desiredW;
        const maxH = monitor ? Math.floor(monitor.size.height / scale) - 56 : desiredH;
        const finalW = Math.max(isImmersive ? 950 : 980, Math.min(desiredW, maxW));
        const finalH = Math.max(isImmersive ? 594 : 660, Math.min(desiredH, maxH));
        await win.setSize(new LogicalSize(finalW, finalH));
        if (monitor) {
          const pos = await win.outerPosition();
          const physW = Math.round(finalW * scale);
          const physH = Math.round(finalH * scale);
          const monLeft = monitor.position.x;
          const monTop = monitor.position.y;
          const monRight = monLeft + monitor.size.width;
          const monBottom = monTop + monitor.size.height - Math.round(48 * scale);
          const clampedX = Math.max(monLeft, Math.min(pos.x, monRight - physW));
          const clampedY = Math.max(monTop, Math.min(pos.y, monBottom - physH));
          if (clampedX !== pos.x || clampedY !== pos.y) {
            await win.setPosition(new PhysicalPosition(clampedX, clampedY));
          }
        }
      } catch {
        // Non-fatal: frame still adapts inside current window
      }
      window.requestAnimationFrame(() => syncBounds());
    },
    [activeChannel, syncBounds],
  );

  const handleSelectZoom = useCallback(
    async (mode: ZoomMode) => {
      setZoomMode(mode);
      await resizeWindowForZoom(mode, immersive);
    },
    [immersive, resizeWindowForZoom],
  );

  const handleToggleImmersive = useCallback(() => {
    const nextImmersive = !immersive;
    onToggleImmersive();
    window.requestAnimationFrame(() => {
      void resizeWindowForZoom(zoomMode, nextImmersive);
    });
  }, [immersive, onToggleImmersive, resizeWindowForZoom, zoomMode]);

  // Allow Esc to leave immersive game view
  useEffect(() => {
    if (!active || !immersive) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        onExitImmersive();
        window.requestAnimationFrame(() => {
          void resizeWindowForZoom(zoomMode, false);
        });
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active, immersive, onExitImmersive, resizeWindowForZoom, zoomMode]);

  // Re-sync bounds when toggling immersive mode or changing zoom mode
  useEffect(() => {
    if (!activeChannel) return;
    const raf = window.requestAnimationFrame(() => syncBounds());
    const t = window.setTimeout(() => syncBounds(), 80);
    return () => {
      window.cancelAnimationFrame(raf);
      window.clearTimeout(t);
    };
  }, [activeChannel, immersive, zoomMode, frameSize.width, frameSize.height, syncBounds]);

  // Hide native child HWND when switching to another tab or opening the blurred MoreModal
  useEffect(() => {
    if (!embeddedRef.current || !isTauriRuntime()) return;
    const shouldShow = active && activeChannel !== null && !overlayOpen;
    void api.lightEmbedSetVisible(shouldShow).catch(() => {});
    if (shouldShow) {
      const raf = window.requestAnimationFrame(() => syncBounds());
      return () => window.cancelAnimationFrame(raf);
    }
  }, [active, activeChannel, overlayOpen, syncBounds]);

  // Clean up child process on unmount
  useEffect(() => {
    return () => {
      if (embeddedRef.current && isTauriRuntime()) {
        embeddedRef.current = false;
        void api.lightEmbedClose().catch(() => {});
      }
    };
  }, []);

  const handleOpenChannel = (ch: ChannelDef) => {
    setActiveChannel(ch);
    if (!isTauriRuntime()) return;
    window.requestAnimationFrame(() => {
      window.requestAnimationFrame(() => {
        const el = stageRef.current;
        if (!el) return;
        const rect = el.getBoundingClientRect();
        embeddedRef.current = true;
        api
          .lightEmbedOpen(ch.url, rect.left, rect.top, rect.width, rect.height)
          .catch((e) => {
            embeddedRef.current = false;
            setActiveChannel(null);
            onToast(String(e));
          });
      });
    });
  };

  const handleCloseGame = () => {
    embeddedRef.current = false;
    setActiveChannel(null);
    if (immersive) {
      onExitImmersive();
    }
    if (isTauriRuntime()) {
      void api.lightEmbedClose().catch(() => {});
    }
  };

  const handleReloadGame = () => {
    if (isTauriRuntime()) {
      void api.lightEmbedReload().catch(() => {});
    }
  };

  const handleApplyToGame = async () => {
    if (!snapshot) return;
    try {
      const next = await api.lightBridgeApplyLocalOutfit(snapshot.outfit.slots);
      setBridge(next);
      onToast("已应用到游戏角色");
    } catch (e) {
      const msg =
        typeof e === "object" && e !== null && "message" in e
          ? String((e as { message: string }).message)
          : String(e);
      onToast(msg);
    }
  };

  const handleRestoreOriginal = async () => {
    try {
      const next = await api.lightBridgeRestoreOriginal();
      setBridge(next);
      onToast("已还原角色原貌");
    } catch (e) {
      const msg =
        typeof e === "object" && e !== null && "message" in e
          ? String((e as { message: string }).message)
          : String(e);
      onToast(msg);
    }
  };

  // Channel selector view — clean, centered YeGuo Light style
  if (!activeChannel) {
    return (
      <section className="bento-card flex h-full min-w-0 flex-1 flex-col items-center justify-center overflow-hidden rounded-[24px] px-6 py-8">
        <div className="flex flex-wrap items-center justify-center gap-5 sm:gap-7">
          {DEFAULT_CHANNELS.map((ch) => (
            <button
              key={ch.id}
              type="button"
              onClick={() => handleOpenChannel(ch)}
              className="group flex cursor-pointer flex-col items-center gap-3 focus:outline-none"
            >
              <div className="flex size-[126px] items-center justify-center rounded-[22px] bg-surface p-4 shadow-[0_6px_20px_rgba(15,23,42,0.06)] ring-1 ring-line/60 transition-all duration-180 group-hover:-translate-y-1 group-hover:shadow-[0_12px_28px_rgba(15,23,42,0.11)] group-hover:ring-2 group-hover:ring-accent/55 group-active:scale-[0.97] sm:size-[144px]">
                <img
                  src={ch.logo}
                  alt={ch.label}
                  draggable={false}
                  className="max-h-full max-w-full object-contain select-none"
                />
              </div>
              <span className="text-[13.5px] font-medium text-foreground/85 transition-colors group-hover:text-foreground">
                {ch.label}
              </span>
            </button>
          ))}
        </div>
      </section>
    );
  }

  // Embedded Flash game view
  if (immersive) {
    return (
      <section className="flex h-full min-w-0 flex-1 flex-col overflow-hidden bg-canvas">
        {/* Ultra-slim draggable bar so immersive mode shows only the game window while staying easy to drag/exit */}
        <header
          data-tauri-drag-region
          className="flex h-8 shrink-0 items-center justify-between gap-2 border-b border-line/60 bg-surface/90 px-2.5 select-none"
        >
          <div data-tauri-drag-region className="flex items-center gap-2">
            <span className="text-[11.5px] font-semibold text-foreground">
              {activeChannel.label}
            </span>
            {connected && (
              <span className="inline-flex items-center gap-1 rounded-md bg-emerald-500/12 px-1.5 py-0.5 text-[10.5px] font-medium text-emerald-700 dark:text-emerald-300">
                <span className="size-1.5 rounded-full bg-emerald-500" />
                {actorLabel}
              </span>
            )}
          </div>

          <div className="flex items-center gap-1">
            <div
              role="group"
              aria-label="画面缩放"
              className="flex h-6 items-center rounded-md bg-subtle p-0.5"
            >
              {ZOOM_OPTIONS.map((opt) => (
                <button
                  key={opt.id}
                  type="button"
                  onClick={() => void handleSelectZoom(opt.id)}
                  aria-pressed={zoomMode === opt.id}
                  className={cn(
                    "flex h-5 cursor-pointer items-center rounded px-1.5 text-[11px] font-medium transition-colors",
                    zoomMode === opt.id
                      ? "bg-surface text-foreground shadow-xs"
                      : "text-secondary hover:text-foreground",
                  )}
                >
                  {opt.label}
                </button>
              ))}
            </div>

            <button
              type="button"
              onClick={handleToggleImmersive}
              title="退出沉浸 (Esc)"
              className="flex h-6 cursor-pointer items-center gap-1 rounded-md bg-subtle px-2 text-[11px] font-medium text-secondary transition-colors hover:text-foreground"
            >
              <Minimize2 className="size-3" />
              <span>退出沉浸</span>
            </button>

            <button
              type="button"
              onClick={handleReloadGame}
              title="刷新页面"
              className="flex size-6 cursor-pointer items-center justify-center rounded-md text-secondary transition-colors hover:bg-subtle hover:text-foreground"
            >
              <RefreshCw className="size-3" />
            </button>

            <button
              type="button"
              onClick={() => isTauriRuntime() && void getCurrentWindow().minimize()}
              title="最小化"
              className="flex size-6 cursor-pointer items-center justify-center rounded-md text-secondary transition-colors hover:bg-subtle hover:text-foreground"
            >
              <Minus className="size-3" />
            </button>

            <button
              type="button"
              onClick={() => isTauriRuntime() && void getCurrentWindow().close()}
              title="关闭窗口"
              className="flex size-6 cursor-pointer items-center justify-center rounded-md text-secondary transition-colors hover:bg-red-500/12 hover:text-red-500"
            >
              <X className="size-3" />
            </button>
          </div>
        </header>

        <div
          ref={canvasRef}
          className="relative flex min-h-0 flex-1 items-center justify-center overflow-hidden bg-canvas"
        >
          <div
            ref={stageRef}
            style={{
              width: `${frameSize.width}px`,
              height: `${frameSize.height}px`,
            }}
            className="relative shrink-0 overflow-hidden bg-surface"
          />
        </div>
      </section>
    );
  }

  return (
    <section className="bento-card flex h-full min-w-0 flex-1 flex-col overflow-hidden rounded-[24px]">
      <header className="flex h-11 shrink-0 items-center justify-between gap-2 border-b border-line/70 px-3">
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={handleCloseGame}
            className="flex h-7.5 cursor-pointer items-center gap-1 rounded-lg px-2 text-[12px] font-medium text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.96]"
          >
            <ArrowLeft className="size-3.5" />
            <span>选服</span>
          </button>

          <span className="text-[12.5px] font-semibold text-foreground">
            {activeChannel.label}
          </span>

          <span
            className={cn(
              "inline-flex items-center gap-1.5 rounded-lg px-2 py-0.5 text-[11.5px] font-medium",
              connected
                ? "bg-emerald-500/12 text-emerald-700 dark:text-emerald-300"
                : "bg-subtle text-muted",
            )}
          >
            <span
              className={cn(
                "size-1.5 rounded-full",
                connected ? "bg-emerald-500" : "bg-muted",
              )}
            />
            {connected ? actorLabel : "未进服"}
          </span>
        </div>

        <div className="flex items-center gap-1.5">
          <div
            role="group"
            aria-label="画面缩放"
            className="flex h-7.5 items-center rounded-lg bg-subtle p-0.5"
          >
            {ZOOM_OPTIONS.map((opt) => (
              <button
                key={opt.id}
                type="button"
                onClick={() => void handleSelectZoom(opt.id)}
                aria-pressed={zoomMode === opt.id}
                className={cn(
                  "flex h-6.5 cursor-pointer items-center rounded-md px-2 text-[11.5px] font-medium transition-colors",
                  zoomMode === opt.id
                    ? "bg-surface text-foreground shadow-xs"
                    : "text-secondary hover:text-foreground",
                )}
              >
                {opt.label}
              </button>
            ))}
          </div>

          <button
            type="button"
            onClick={() => setAutoSync((v) => !v)}
            aria-pressed={autoSync}
            className={cn(
              "flex h-7.5 cursor-pointer items-center gap-1 rounded-lg px-2.5 text-[11.5px] font-medium transition-colors active:scale-[0.96]",
              autoSync
                ? "bg-accent-soft text-accent"
                : "bg-subtle text-secondary hover:text-foreground",
            )}
          >
            <Sparkles className="size-3.5" />
            <span>{autoSync ? "自动同步" : "手动同步"}</span>
          </button>

          {connected && (
            <>
              <button
                type="button"
                onClick={() => void handleApplyToGame()}
                className="flex h-7.5 cursor-pointer items-center rounded-lg bg-accent px-2.5 text-[11.5px] font-medium text-accent-fg transition-opacity hover:opacity-92 active:scale-[0.96]"
              >
                应用穿搭
              </button>
              <button
                type="button"
                onClick={() => void handleRestoreOriginal()}
                title="还原角色原貌"
                className="flex size-7.5 cursor-pointer items-center justify-center rounded-lg bg-subtle text-secondary transition-colors hover:text-foreground active:scale-[0.95]"
              >
                <RotateCcw className="size-3.5" />
              </button>
            </>
          )}

          <button
            type="button"
            onClick={handleToggleImmersive}
            title="沉浸模式（只显示游戏窗口）"
            className="flex h-7.5 cursor-pointer items-center gap-1 rounded-lg bg-subtle px-2.5 text-[11.5px] font-medium text-secondary transition-colors hover:text-foreground active:scale-[0.96]"
          >
            <Maximize2 className="size-3.5" />
            <span>沉浸</span>
          </button>

          <button
            type="button"
            onClick={handleReloadGame}
            title="刷新页面"
            className="flex size-7.5 cursor-pointer items-center justify-center rounded-lg text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.95]"
          >
            <RefreshCw className="size-3.5" />
          </button>

          <button
            type="button"
            onClick={handleCloseGame}
            title="关闭游戏"
            className="flex size-7.5 cursor-pointer items-center justify-center rounded-lg text-secondary transition-colors hover:bg-red-500/12 hover:text-red-500 active:scale-[0.95]"
          >
            <X className="size-3.5" />
          </button>
        </div>
      </header>

      {/* Themed canvas eliminates black letterbox bars; native CEF84 mounts strictly to the aspect-locked game frame */}
      <div
        ref={canvasRef}
        className="relative flex min-h-0 flex-1 items-center justify-center overflow-hidden bg-canvas/75 p-1.5"
      >
        <div
          ref={stageRef}
          style={{
            width: `${frameSize.width}px`,
            height: `${frameSize.height}px`,
          }}
          className="relative shrink-0 overflow-hidden bg-surface shadow-[0_12px_36px_rgba(15,23,42,0.12)] ring-1 ring-line/80"
        />
      </div>
    </section>
  );
}
