import { snapScale, usePixelRatio } from "@/lib/pixelScale";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  BookmarkPlus,
  Check,
  ClipboardPaste,
  Copy,
  Download,
  Scan,
  Shirt,
  Trash2,
  Undo2,
  X,
} from "lucide-react";
import { AnimatePresence, motion } from "motion/react";
import { api, expressionUrl, previewUrl } from "@/lib/api";
import { cn } from "@/lib/cn";
import {
  YgDialog,
  YgPopoverRoot, YgPopoverTrigger, YgPopoverContent,
  YgTooltip,
} from "@/components/ui/Primitives";
import { type AppSnapshotDto } from "@/lib/types";

interface PreviewStageProps {
  snapshot: AppSnapshotDto | null;
  compact?: boolean;
  onUndo: () => void;
  onRedo: () => void;
  onReset: () => void;
  onUnequipSlot: (slotIndex: number) => void;
  onSetModel: (sex: number, face: number) => void;
  onSaveWardrobe: (name: string) => Promise<void>;
  onApplyShareCode: (code: string) => Promise<void>;
  onCopySuccess: (
    message: string,
    action?: { label: string; onClick: () => void },
  ) => void;
}

const SMALL_DIRECTIONS = [
  { dir: 1, title: "背面 · 方向1" },
  { dir: 3, title: "正面 · 方向3" },
  { dir: 5, title: "正面 · 方向5" },
  { dir: 7, title: "背面 · 方向7" },
] as const;

export function PreviewStage({
  snapshot,
  compact = false,
  onUndo,
  onReset,
  onUnequipSlot,
  onSetModel,
  onSaveWardrobe,
  onApplyShareCode,
  onCopySuccess,
}: PreviewStageProps) {
  const [smallMode, setSmallMode] = useState(false);
  const [direction, setDirection] = useState(5);
  const [manualZoom, setManualZoom] = useState<number | null>(null);
  const [stageSize, setStageSize] = useState({ w: 330, h: 460 });
  const [imgNatural, setImgNatural] = useState({ w: 120, h: 160 });
  const dpi = usePixelRatio();
  const [motionElapsed, setMotionElapsed] = useState(0);
  const [wornDrawerOpen, setWornDrawerOpen] = useState(false);

  const stageRef = useRef<HTMLDivElement | null>(null);
  const motionStartRef = useRef<number>(performance.now());
  const motionTimerRef = useRef<number | null>(null);
  const hasSnapshot = Boolean(snapshot);

  const scheduleNextFrame = useCallback(() => {
    if (motionTimerRef.current !== null) {
      window.clearTimeout(motionTimerRef.current);
      motionTimerRef.current = null;
    }
    if (!hasSnapshot || smallMode || document.visibilityState !== "visible") return;
    motionTimerRef.current = window.setTimeout(() => {
      motionTimerRef.current = null;
      if (document.visibilityState === "visible") {
        setMotionElapsed(Math.floor(performance.now() - motionStartRef.current));
      }
    }, 150);
  }, [hasSnapshot, smallMode]);

  useEffect(() => {
    const onVis = () => {
      if (document.visibilityState === "visible") {
        scheduleNextFrame();
      } else if (motionTimerRef.current !== null) {
        window.clearTimeout(motionTimerRef.current);
        motionTimerRef.current = null;
      }
    };
    document.addEventListener("visibilitychange", onVis);
    return () => {
      document.removeEventListener("visibilitychange", onVis);
      if (motionTimerRef.current !== null) {
        window.clearTimeout(motionTimerRef.current);
        motionTimerRef.current = null;
      }
    };
  }, [scheduleNextFrame]);

  useEffect(() => {
    const el = stageRef.current;
    if (!el) return;
    const update = (w: number, h: number) => {
      if (w > 0 && h > 0) {
        setStageSize((prev) =>
          prev.w === Math.round(w) && prev.h === Math.round(h)
            ? prev
            : { w: Math.round(w), h: Math.round(h) },
        );
      }
    };
    update(el.clientWidth, el.clientHeight);
    const observer = new ResizeObserver((entries) => {
      for (const entry of entries) {
        update(entry.contentRect.width, entry.contentRect.height);
      }
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    if (!wornDrawerOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") setWornDrawerOpen(false);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [wornDrawerOpen]);

  const [copied, setCopied] = useState(false);
  const [saveOpen, setSaveOpen] = useState(false);
  const [saveName, setSaveName] = useState("");
  const [importOpen, setImportOpen] = useState(false);
  const [importCode, setImportCode] = useState("");
  const [busy, setBusy] = useState(false);

  const outfit = snapshot?.outfit;
  const equipped = snapshot?.equipped.filter((s) => s.serial !== 0) ?? [];
  const rev = snapshot?.previewRevision ?? 0;

  const drawerHeight = Math.min(218, Math.floor(stageSize.h * 0.41));
  const reserved = wornDrawerOpen ? drawerHeight + 8 : 0;
  const roomW = stageSize.w;
  const roomH = Math.max(1, stageSize.h - reserved);
  const fit = Math.min(roomW / imgNatural.w, roomH / imgNatural.h);
  const autoZoom = Math.max(1, Math.min(smallMode ? 3 : 2, Math.floor(fit)));
  const effectiveZoom = manualZoom ?? autoZoom;
  const scale = snapScale(effectiveZoom, manualZoom && !wornDrawerOpen ? Infinity : fit, dpi);
  const pixel = (v: number) => Math.round(v * dpi) / dpi;
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const drag = useRef<{ x: number; y: number } | null>(null);
  const dx = (roomW - imgNatural.w * scale) / 2;
  const dy = (roomH - imgNatural.h * scale) / 2;
  const canPan = dx < 0 || dy < 0;
  const clamp = (delta: number, gap: number) =>
    gap >= 0 ? 0 : Math.min(-gap, Math.max(gap, delta));
  const left = pixel(dx + clamp(pan.x, dx));
  const top = pixel(dy + clamp(pan.y, dy));
  useEffect(() => { setPan({ x: 0, y: 0 }); }, [scale, direction, smallMode]);

  const resetView = () => {
    setSmallMode(false);
    setDirection(5);
    setManualZoom(null);
  };

  const handleDownloadPng = async () => {
    if (!snapshot) return;
    try {
      const exportsDir = await api.savePreviewPng(
        smallMode,
        direction,
        motionElapsed,
      );
      onCopySuccess("已保存 1× 与 2× 透明 PNG 至 UserData/Exports", {
        label: "打开目录",
        onClick: () => void api.openFolder(exportsDir),
      });
    } catch {
      onCopySuccess("导出 PNG 失败");
    }
  };

  const cycleZoom = () => {
    const next = effectiveZoom === 1 ? 2 : effectiveZoom === 2 ? 3 : 1;
    setManualZoom(next);
  };

  const handleCopyCode = async () => {
    const code = snapshot?.shareCode;
    if (!code) return;
    try {
      await navigator.clipboard.writeText(code);
      setCopied(true);
      onCopySuccess("已复制椰果穿搭蓝图");
      setTimeout(() => setCopied(false), 1800);
    } catch {
      onCopySuccess("复制失败，请检查剪贴板权限");
    }
  };

  const handleSaveSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = saveName.trim();
    if (!trimmed || busy) return;
    setBusy(true);
    try {
      await onSaveWardrobe(trimmed);
      setSaveName("");
      setSaveOpen(false);
    } finally {
      setBusy(false);
    }
  };

  const handleImportSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = importCode.trim();
    if (!trimmed || busy) return;
    setBusy(true);
    try {
      await onApplyShareCode(trimmed);
      setImportCode("");
      setImportOpen(false);
    } finally {
      setBusy(false);
    }
  };

  const [expressions, setExpressions] = useState(false);
  const exprSize = 28 * snapScale(1, 1, dpi);

  return (
    <aside
      className={cn(
        "bento-card flex h-full shrink-0 flex-col overflow-hidden rounded-[24px] p-3 select-none",
        compact
          ? "w-[276px]"
          : "w-[292px] min-[1140px]:w-[348px] min-[1380px]:w-[380px]",
      )}
    >
      {/* Solid preview surface */}
      <div
        ref={stageRef}
        onWheel={(e) => {
          e.preventDefault();
          const next =
            e.deltaY < 0
              ? Math.min(3, effectiveZoom + 1)
              : Math.max(1, effectiveZoom - 1);
          setManualZoom(next);
        }}
        className="group/stage relative flex min-h-0 flex-1 flex-col items-center overflow-hidden rounded-[18px] bg-stage p-3"
      >
        <div
          className={cn("relative min-h-0 w-full flex-1 overflow-hidden", canPan && "touch-none cursor-grab active:cursor-grabbing")}
          title={canPan ? "拖动查看放大后的角色" : undefined}
          onPointerDown={e => {
            if (!canPan) return;
            e.currentTarget.setPointerCapture(e.pointerId);
            drag.current = { x: e.clientX - clamp(pan.x, dx), y: e.clientY - clamp(pan.y, dy) };
          }}
          onPointerMove={e => {
            if (drag.current) setPan({ x: clamp(e.clientX - drag.current.x, dx), y: clamp(e.clientY - drag.current.y, dy) });
          }}
          onLostPointerCapture={() => { drag.current = null; }}
        >
          {snapshot ? (
            <img
              src={previewUrl(smallMode, direction, rev, smallMode ? 0 : motionElapsed)}
              alt="当前角色穿搭预览"
              onLoad={(e) => {
                const img = e.currentTarget;
                if (img.naturalWidth > 0 && img.naturalHeight > 0) {
                  setImgNatural((prev) =>
                    prev.w === img.naturalWidth && prev.h === img.naturalHeight
                      ? prev
                      : { w: img.naturalWidth, h: img.naturalHeight },
                  );
                }
                scheduleNextFrame();
              }}
              onError={() => {
                scheduleNextFrame();
              }}
              style={{
                width: imgNatural.w * scale,
                height: "auto",
                maxWidth: "none",
                left, top,
              }}
              className={cn("pixelated absolute z-10 select-none", !canPan && "motion-safe:transition-[top,left] motion-safe:duration-200")}
              draggable={false}
            />
          ) : (
            <span className="text-[12px] text-muted">正在初始化渲染器…</span>
          )}
        </div>


        {!wornDrawerOpen && (
          <div className="stage-tools absolute bottom-2.5 z-20 flex items-center gap-0.5 rounded-xl bg-surface/92 p-1 shadow-sm backdrop-blur-sm transition-opacity duration-150" role="group" aria-label="预览控制">
            <button
              type="button"
              aria-label="缩放"
              onClick={cycleZoom}
              onContextMenu={(e) => {
                e.preventDefault();
                resetView();
              }}
              title={`整数像素缩放：${effectiveZoom}×（滚轮缩放，右键复位）`}
              className="flex size-8 cursor-pointer flex-col items-center justify-center gap-0.5 rounded-[10px] py-1 text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.94]"
            >
              <span className="text-[11.5px] leading-none font-semibold tabular-nums text-foreground">
                {effectiveZoom}×
              </span>
            </button>
            <RailAction
              icon={Scan}
              label="复位"
              tooltip="恢复正面与自动缩放"
              onClick={resetView}
            />
            <span className="mx-0.5 h-4 w-px bg-line-strong" />
            <RailAction
              icon={Download}
              label="导出 PNG"
              tooltip="保存当前透明人物 PNG"
              onClick={() => void handleDownloadPng()}
            />
          </div>
        )}
        <AnimatePresence>
          {wornDrawerOpen && (
            <motion.div
              initial={{ opacity: 0, y: 14, scale: 0.97 }}
              animate={{ opacity: 1, y: 0, scale: 1 }}
              exit={{ opacity: 0, y: 10, scale: 0.97 }}
              transition={{ duration: 0.18, ease: [0.2, 0, 0, 1] }}
              style={{ height: drawerHeight }}
              onWheel={(event) => event.stopPropagation()}
              className="glass-drawer absolute inset-x-3 bottom-3 z-30 flex flex-col rounded-[20px] p-3.5"
            >
              <div className="mb-2 flex shrink-0 whitespace-nowrap items-center justify-between gap-2">
                <div className="flex items-center gap-2">
                  <span className="text-[13px] font-semibold text-foreground">
                    当前穿搭
                  </span>
                  <span className="rounded-full bg-accent-soft px-2 py-0.5 text-[10.5px] font-semibold tabular-nums text-accent">
                    {equipped.length}
                  </span>
                </div>
                <div className="flex items-center gap-1">
                  <button type="button" className="cursor-pointer rounded-lg px-1.5 py-1 text-xs hover:bg-subtle" onClick={() => setImportOpen(true)}>粘贴蓝图</button>
                  {equipped.length > 0 && (
                    <button
                      type="button"
                      onClick={onReset}
                      title="清空全部已穿服装"
                      className="flex h-6.5 cursor-pointer items-center gap-1 rounded-full px-2 text-[11px] font-medium text-secondary transition-colors hover:bg-subtle hover:text-foreground"
                    >
                      <Trash2 className="size-3" />

                    </button>
                  )}
                  <button
                    type="button"
                    onClick={() => setWornDrawerOpen(false)}
                    aria-label="收起穿搭抽屉"
                    className="flex size-6.5 cursor-pointer items-center justify-center rounded-full text-secondary transition-colors hover:bg-subtle hover:text-foreground"
                  >
                    <X className="size-3.5" />
                  </button>
                </div>
              </div>

              <div
                className="min-h-0 flex-1 overflow-y-auto pr-0.5"
                style={{ overscrollBehavior: "contain" }}
              >
                {equipped.length === 0 ? (
                  <div className="py-7 text-center text-[12px] text-secondary">
                    点击左侧服装或套装即可试穿
                  </div>
                ) : (
                  <div className="space-y-1">
                    {equipped.map((slot) => (
                      <div
                        key={slot.slotIndex}
                        className="flex items-center justify-between gap-2 rounded-[11px] bg-surface/65 px-2.5 py-1.5 transition-colors hover:bg-surface/95"
                      >
                        <div className="min-w-0 flex-1 truncate text-[12.5px] font-medium text-foreground">
                          {slot.name ?? `#${slot.serial}`}
                        </div>
                        <button
                          type="button"
                          onClick={() => onUnequipSlot(slot.slotIndex)}
                          aria-label={`卸下 ${slot.name ?? slot.part}`}
                          title="点击脱掉"
                          className="flex size-6 shrink-0 cursor-pointer items-center justify-center rounded-full text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.92]"
                        >
                          <X className="size-3.5" />
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </motion.div>
          )}
        </AnimatePresence>
      </div>

      <div className="mt-2 flex shrink-0 items-center justify-evenly rounded-xl bg-subtle/60 py-1">
        {outfit && <>
          <div role="group" aria-label="角色性别" className="flex gap-0.5 rounded-lg bg-surface/80 p-0.5">
            {[1, 2].map(sex => (
              <button key={sex} aria-pressed={outfit.sex === sex} onClick={() => onSetModel(sex, outfit.face)}
                className="h-7 w-8 cursor-pointer rounded-md text-xs text-secondary hover:text-foreground aria-pressed:bg-accent aria-pressed:text-accent-fg">
                {sex === 1 ? "男" : "女"}
              </button>
            ))}
          </div>
          <YgPopoverRoot open={expressions} onOpenChange={setExpressions}>
            <YgPopoverTrigger asChild>
              <button title="表情" aria-label="表情" className="flex size-9 cursor-pointer items-center justify-center rounded-lg hover:bg-surface">
                <img
                  className="pixelated shrink-0 select-none"
                  style={{ width: exprSize, height: exprSize }}
                  src={expressionUrl(outfit.sex, outfit.face)}
                  alt="表情"
                  draggable={false}
                />
              </button>
            </YgPopoverTrigger>
            <YgPopoverContent align="center" className="grid grid-cols-5 gap-1">
              {Array.from({length:22}, (_, i) => i + 1).map(face => (
                <button key={face} aria-pressed={face === outfit.face} className="flex size-10 cursor-pointer items-center justify-center rounded-xl hover:bg-subtle aria-pressed:bg-accent-soft aria-pressed:ring-1 aria-pressed:ring-accent"
                  onClick={() => { onSetModel(outfit.sex, face); setExpressions(false); }}>
                  <img
                    src={expressionUrl(outfit.sex, face)}
                    alt={`表情 ${face}`}
                    style={{ width: exprSize, height: exprSize }}
                    className="pixelated shrink-0 select-none"
                    draggable={false}
                  />
                </button>
              ))}
            </YgPopoverContent>
          </YgPopoverRoot>
        </>}
          <RailAction
            icon={Shirt}
            label="穿搭"
            badge={equipped.length > 0 ? equipped.length : undefined}
            active={wornDrawerOpen}
            tooltip="展开/收起当前穿搭悬浮抽屉"
            onClick={() => setWornDrawerOpen((v) => !v)}
          />
          <RailAction
            icon={ClipboardPaste}
            label="粘贴蓝图"
            tooltip="粘贴穿搭蓝图暗号"
            onClick={() => setImportOpen(true)}
          />
          <span className="mx-0.5 h-4 w-px bg-line-strong" />
          <RailAction
            icon={Undo2}
            label="撤销"
            tooltip="撤销上一步穿戴 (Ctrl+Z)"
            onClick={onUndo}
          />
          <RailAction
            icon={Trash2}
            label="清空穿搭"
            tooltip="一键清空全部已穿服装"
            onClick={onReset}
          />
        </div>


      <div className="mt-1.5 flex shrink-0 flex-col gap-1.5">
        <div className="flex items-center gap-1.5">
          <div className="grid min-w-0 flex-1 grid-cols-4 gap-1 rounded-[14px] bg-subtle/60 p-1">
            {SMALL_DIRECTIONS.map(({ dir, title }) => {
              const active = smallMode && direction === dir;
              return (
                <button
                  key={dir}
                  type="button"
                  title={title}
                  onClick={() => {
                    if (active) {
                      setSmallMode(false);
                      setManualZoom(null);
                    } else {
                      setSmallMode(true);
                      setDirection(dir);
                      setManualZoom(null);
                    }
                  }}
                  className={cn(
                    "flex h-[54px] cursor-pointer items-center justify-center rounded-[10px] transition-colors duration-150 active:scale-[0.96]",
                    active
                      ? "bg-surface ring-1.5 ring-inset ring-accent/45 shadow-2xs"
                      : "hover:bg-surface/70",
                  )}
                >
                  {snapshot && (
                    <img
                      src={previewUrl(true, dir, rev, 0)}
                      alt={title}
                      className="pixelated h-auto w-auto select-none"
                      draggable={false}
                    />
                  )}
                </button>
              );
            })}
          </div>

        </div>

        <div className="grid grid-cols-2 gap-2">
          <button
            type="button"
            onClick={() => setSaveOpen(true)}
            className="flex h-9.5 cursor-pointer items-center justify-center gap-1.5 rounded-xl bg-accent-soft px-3.5 text-[13px] font-semibold text-accent transition-colors hover:opacity-90 active:scale-[0.97]"
          >
            <BookmarkPlus className="size-4 shrink-0" strokeWidth={1.85} />
            <span>保存搭配</span>
          </button>

          <button
            type="button"
            onClick={handleCopyCode}
            disabled={!snapshot?.shareCode}
            className="flex h-9.5 cursor-pointer items-center justify-center gap-1.5 rounded-xl bg-accent px-3.5 text-[13px] font-medium text-accent-fg shadow-[0_4px_14px_rgba(15,23,42,0.16)] transition-opacity hover:opacity-92 disabled:opacity-40 active:scale-[0.97]"
          >
            {copied ? (
              <Check className="size-4 shrink-0" />
            ) : (
              <Copy className="size-4 shrink-0" />
            )}
            <span>{copied ? "已复制蓝图" : "复制蓝图"}</span>
          </button>
        </div>
      </div>

      {/* Save Wardrobe Dialog (Radix) */}
      <YgDialog
        open={saveOpen}
        onOpenChange={(open) => !busy && setSaveOpen(open)}
        title="保存到我的衣柜"
        description="将当前角色穿戴方案永久保存到本地衣柜。"
      >
        <form onSubmit={handleSaveSubmit} className="space-y-3">
          <label className="block space-y-1.5">
            <span className="text-[12.5px] font-medium text-secondary">
              穿搭名称
            </span>
            <input
              autoFocus
              type="text"
              maxLength={60}
              value={saveName}
              onChange={(e) => setSaveName(e.target.value)}
              placeholder="例如：晴空学院套装"
              className="h-9.5 w-full rounded-[12px] border border-line bg-subtle/60 px-3 text-[13.5px] text-foreground focus:border-accent focus:bg-surface focus:outline-none"
            />
          </label>
          <div className="flex justify-end gap-2 pt-1">
            <button
              type="button"
              onClick={() => setSaveOpen(false)}
              className="h-8.5 cursor-pointer rounded-full px-3.5 text-[12.5px] text-secondary hover:bg-subtle"
            >
              取消
            </button>
            <button
              type="submit"
              disabled={!saveName.trim() || busy}
              className="h-8.5 cursor-pointer rounded-full bg-accent px-4 text-[12.5px] font-medium text-accent-fg disabled:opacity-45"
            >
              {busy ? "保存中…" : "保存"}
            </button>
          </div>
        </form>
      </YgDialog>

      {/* Import Share Code Dialog (Radix) */}
      <YgDialog
        open={importOpen}
        onOpenChange={(open) => !busy && setImportOpen(open)}
        title="粘贴并穿戴"
        description="支持粘贴原版椰果暗号或十槽明文。"
      >
        <form onSubmit={handleImportSubmit} className="space-y-3">
          <label className="block space-y-1.5">
            <span className="text-[12.5px] font-medium text-secondary">
              蓝图暗号
            </span>
            <textarea
              autoFocus
              rows={3}
              value={importCode}
              onChange={(e) => setImportCode(e.target.value)}
              placeholder="椰果：…"
              className="w-full resize-none rounded-[12px] border border-line bg-subtle/60 p-3 text-[13px] text-foreground focus:border-accent focus:bg-surface focus:outline-none"
            />
          </label>
          <div className="flex justify-end gap-2 pt-1">
            <button
              type="button"
              onClick={() => setImportOpen(false)}
              className="h-8.5 cursor-pointer rounded-full px-3.5 text-[12.5px] text-secondary hover:bg-subtle"
            >
              取消
            </button>
            <button
              type="submit"
              disabled={!importCode.trim() || busy}
              className="h-8.5 cursor-pointer rounded-full bg-accent px-4 text-[12.5px] font-medium text-accent-fg disabled:opacity-45"
            >
              {busy ? "解析中…" : "应用穿搭"}
            </button>
          </div>
        </form>
      </YgDialog>
    </aside>
  );
}

function RailAction({
  icon: Icon,
  label,
  badge,
  active,
  tooltip,
  onClick,
}: {
  icon: typeof Scan;
  label: string;
  badge?: number;
  active?: boolean;
  tooltip: string;
  onClick: () => void;
}) {
  return (
    <YgTooltip content={tooltip} side="top">
      <button
        type="button"
        onClick={onClick}
        aria-label={label}
        className={cn(
          "relative flex size-8 cursor-pointer flex-col items-center justify-center gap-0.5 rounded-[12px] py-1.5 transition-colors active:scale-[0.94]",
          active
            ? "bg-accent text-accent-fg"
            : "text-secondary hover:bg-subtle hover:text-foreground",
        )}
      >
        <Icon className="size-4" strokeWidth={1.85} />

        {typeof badge === "number" && (
          <span
            className={cn(
              "absolute -top-0.5 -right-0.5 flex min-w-[14px] items-center justify-center rounded-full px-1 text-[9px] leading-[14px] font-semibold tabular-nums",
              active
                ? "bg-accent-fg text-accent"
                : "bg-accent text-accent-fg",
            )}
          >
            {badge}
          </span>
        )}
      </button>
    </YgTooltip>
  );
}
