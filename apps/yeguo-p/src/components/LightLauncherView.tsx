import { useCallback, useEffect, useRef, useState } from "react";
import {
  ArrowLeft,
  PanelRight,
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
}

const DEFAULT_CHANNELS: ChannelDef[] = [
  {
    id: "official",
    label: "官方服",
    url: "https://www.picatown.com/info/",
    logo: logoOfficial,
  },
  {
    id: "qq",
    label: "腾讯服",
    url: "https://game.qzone.qq.com/1105053800",
    logo: logoQq,
  },
  {
    id: "4399",
    label: "4399",
    url: "https://my.4399.com/yxpkt/",
    logo: logo4399,
  },
  {
    id: "7k7k",
    label: "7k7k",
    url: "https://news.7k7k.com/pkt/",
    logo: logo7k7k,
  },
  {
    id: "2144",
    label: "2144",
    url: "https://web.2144.cn/pkt",
    logo: logo2144,
  },
];

interface LightLauncherViewProps {
  active: boolean;
  overlayOpen: boolean;
  snapshot: AppSnapshotDto | null;
  showPreview: boolean;
  onTogglePreview: () => void;
  onToast: (msg: string) => void;
}

export function LightLauncherView({
  active,
  overlayOpen,
  snapshot,
  showPreview,
  onTogglePreview,
  onToast,
}: LightLauncherViewProps) {
  const [bridge, setBridge] = useState<LightBridgeSnapshotDto | null>(null);
  const [activeChannel, setActiveChannel] = useState<ChannelDef | null>(null);
  const [autoSync, setAutoSync] = useState(true);

  const stageRef = useRef<HTMLDivElement | null>(null);
  const embeddedRef = useRef(false);
  const lastSyncedRevRef = useRef<number | null>(null);

  const connected = Boolean(bridge?.canApplyLocalOutfit && bridge?.actorId);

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

  // Keep embedded Win32 CEF84 child window aligned with the stage div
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

  // Re-sync bounds when toggling the right preview stage
  useEffect(() => {
    if (!activeChannel) return;
    const raf = window.requestAnimationFrame(() => syncBounds());
    return () => window.cancelAnimationFrame(raf);
  }, [activeChannel, showPreview, syncBounds]);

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
            {connected ? `#${bridge?.actorId}` : "未进服"}
          </span>
        </div>

        <div className="flex items-center gap-1.5">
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
            onClick={onTogglePreview}
            title="切换试穿舞台"
            className={cn(
              "flex h-7.5 cursor-pointer items-center gap-1 rounded-lg px-2.5 text-[11.5px] font-medium transition-colors active:scale-[0.96]",
              showPreview
                ? "bg-accent text-accent-fg"
                : "bg-subtle text-secondary hover:text-foreground",
            )}
          >
            <PanelRight className="size-3.5" />
            <span>试穿</span>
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

      {/* Native Win32 WS_CHILD CEF84 Flash window mounts cleanly into this area */}
      <div
        ref={stageRef}
        className="relative min-h-0 flex-1 overflow-hidden bg-[#1e202c]"
      />
    </section>
  );
}
