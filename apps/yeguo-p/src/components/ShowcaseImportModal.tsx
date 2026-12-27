import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Eraser,
  Paintbrush,
  Shirt,
  Sparkles,
  Upload,
} from "lucide-react";
import { YgDialog, YgSelect } from "@/components/ui/Primitives";
import { api, parseConflictMessage } from "@/lib/api";
import { cn } from "@/lib/cn";
import {
  PART_TABS,
  type AppSnapshotDto,
  type DecodedAseTemplateDto,
} from "@/lib/types";

interface CropBox {
  x: number;
  y: number;
  w: number;
  h: number;
}

type BoxKey = "big" | "front" | "back";

interface ShowcaseImportModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onPublished: (snap: AppSnapshotDto, message: string, pkgDir?: string) => void;
  onOpenInStudio: (
    title: string,
    part: string,
    sex: number,
    template: DecodedAseTemplateDto,
  ) => void;
  onToast: (msg: string) => void;
}

const COMPACT_W = 240;
const COMPACT_H = 250;
const TARGET_RECTS: Record<BoxKey, { x: number; y: number; w: number; h: number }> = {
  big: { x: 19, y: 48, w: 100, h: 150 },
  front: { x: 181, y: 86, w: 40, h: 60 },
  back: { x: 181, y: 172, w: 40, h: 60 },
};

const BOX_STYLES: Record<
  BoxKey,
  { label: string; border: string; badge: string }
> = {
  big: {
    label: "大人物",
    border: "border-sky-500 bg-sky-500/10",
    badge: "bg-sky-500 text-white",
  },
  front: {
    label: "正面小人",
    border: "border-emerald-500 bg-emerald-500/10",
    badge: "bg-emerald-500 text-white",
  },
  back: {
    label: "背面小人",
    border: "border-amber-500 bg-amber-500/10",
    badge: "bg-amber-500 text-white",
  },
};

function defaultBoxesForRegion(
  rx: number,
  ry: number,
  rw: number,
  rh: number,
): Record<BoxKey, CropBox> {
  // Standard 3-box Picatown fanart showcase ratio: left ~68% big (2:3), right ~30% (top gender badge, mid front, bottom back)
  const bigH = rh * 0.92;
  const bigW = Math.min(rw * 0.66, (bigH * 2) / 3);
  const actualBigH = (bigW * 3) / 2;
  const smallH = rh * 0.36;
  const smallW = (smallH * 2) / 3;
  const rightCenterX = rx + rw * 0.84;

  return {
    big: {
      x: rx + rw * 0.34 - bigW / 2,
      y: ry + (rh - actualBigH) / 2,
      w: bigW,
      h: actualBigH,
    },
    front: {
      x: rightCenterX - smallW / 2,
      y: ry + rh * 0.22,
      w: smallW,
      h: smallH,
    },
    back: {
      x: rightCenterX - smallW / 2,
      y: ry + rh * 0.61,
      w: smallW,
      h: smallH,
    },
  };
}

function bytesToBase64(bytes: Uint8ClampedArray): string {
  let bin = "";
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    const sub = bytes.subarray(i, Math.min(i + chunk, bytes.length));
    bin += String.fromCharCode(...sub);
  }
  return btoa(bin);
}

/**
 * Sample a crop box from the source image into exact target W×H pixel art,
 * optionally flood-fill removing near-white background and subtracting the official base mannequin.
 */
function extractCleanSprite(
  img: HTMLImageElement,
  box: CropBox,
  dstW: number,
  dstH: number,
  removeWhite: boolean,
  whiteTol: number,
  baseRef: Uint8ClampedArray | null,
  baseDiffTol: number,
): Uint8ClampedArray {
  const off = document.createElement("canvas");
  off.width = dstW;
  off.height = dstH;
  const ctx = off.getContext("2d");
  if (!ctx) return new Uint8ClampedArray(dstW * dstH * 4);
  ctx.imageSmoothingEnabled = false;
  ctx.drawImage(img, box.x, box.y, box.w, box.h, 0, 0, dstW, dstH);
  const data = ctx.getImageData(0, 0, dstW, dstH).data;

  if (removeWhite) {
    const threshold = Math.max(180, 255 - whiteTol);
    const isNearWhite = (idx: number) =>
      data[idx + 3] < 20 ||
      (data[idx] >= threshold &&
        data[idx + 1] >= threshold &&
        data[idx + 2] >= threshold);

    // Flood-fill from all 4 borders so white highlights INSIDE clothes are preserved!
    const visited = new Uint8Array(dstW * dstH);
    const queue: number[] = [];
    const enqueue = (x: number, y: number) => {
      const p = y * dstW + x;
      if (visited[p]) return;
      if (!isNearWhite(p * 4)) return;
      visited[p] = 1;
      queue.push(p);
    };
    for (let x = 0; x < dstW; x++) {
      enqueue(x, 0);
      enqueue(x, dstH - 1);
    }
    for (let y = 0; y < dstH; y++) {
      enqueue(0, y);
      enqueue(dstW - 1, y);
    }
    while (queue.length > 0) {
      const p = queue.pop()!;
      const idx = p * 4;
      data[idx] = 0;
      data[idx + 1] = 0;
      data[idx + 2] = 0;
      data[idx + 3] = 0;
      const x = p % dstW;
      const y = (p - x) / dstW;
      if (x > 0) enqueue(x - 1, y);
      if (x + 1 < dstW) enqueue(x + 1, y);
      if (y > 0) enqueue(x, y - 1);
      if (y + 1 < dstH) enqueue(x, y + 1);
    }
  }

  // Optional pixel-difference subtraction against official base mannequin
  if (baseRef && baseRef.length === data.length) {
    for (let i = 0; i < data.length; i += 4) {
      if (data[i + 3] === 0 || baseRef[i + 3] < 40) continue;
      const dr = Math.abs(data[i] - baseRef[i]);
      const dg = Math.abs(data[i + 1] - baseRef[i + 1]);
      const db = Math.abs(data[i + 2] - baseRef[i + 2]);
      if (dr <= baseDiffTol && dg <= baseDiffTol && db <= baseDiffTol) {
        data[i] = 0;
        data[i + 1] = 0;
        data[i + 2] = 0;
        data[i + 3] = 0;
      }
    }
  }

  return data;
}

function cropFromCompact(
  full: Uint8ClampedArray,
  rect: { x: number; y: number; w: number; h: number },
): Uint8ClampedArray {
  const out = new Uint8ClampedArray(rect.w * rect.h * 4);
  for (let y = 0; y < rect.h; y++) {
    for (let x = 0; x < rect.w; x++) {
      const si = ((rect.y + y) * COMPACT_W + (rect.x + x)) * 4;
      const di = (y * rect.w + x) * 4;
      out[di] = full[si];
      out[di + 1] = full[si + 1];
      out[di + 2] = full[si + 2];
      out[di + 3] = full[si + 3];
    }
  }
  return out;
}

function blitIntoCompact(
  sprite: Uint8ClampedArray,
  rect: { x: number; y: number; w: number; h: number },
): Uint8ClampedArray {
  const out = new Uint8ClampedArray(COMPACT_W * COMPACT_H * 4);
  for (let y = 0; y < rect.h; y++) {
    for (let x = 0; x < rect.w; x++) {
      const si = (y * rect.w + x) * 4;
      if (sprite[si + 3] === 0) continue;
      const di = ((rect.y + y) * COMPACT_W + (rect.x + x)) * 4;
      out[di] = sprite[si];
      out[di + 1] = sprite[si + 1];
      out[di + 2] = sprite[si + 2];
      out[di + 3] = sprite[si + 3];
    }
  }
  return out;
}

export function ShowcaseImportModal({
  open,
  onOpenChange,
  onPublished,
  onOpenInStudio,
  onToast,
}: ShowcaseImportModalProps) {
  const [img, setImg] = useState<HTMLImageElement | null>(null);
  const [imgUrl, setImgUrl] = useState<string | null>(null);
  const [splitMode, setSplitMode] = useState<"full" | "left" | "right">("full");
  const [boxes, setBoxes] = useState<Record<BoxKey, CropBox>>(() =>
    defaultBoxesForRegion(0, 0, 240, 250),
  );
  const [name, setName] = useState("同人自制服装");
  const [part, setPart] = useState("cset");
  const [sex, setSex] = useState(2);
  const [removeWhite, setRemoveWhite] = useState(true);
  const [whiteTol, setWhiteTol] = useState(24);
  const [subtractBase, setSubtractBase] = useState(false);
  const [baseDiffTol, setBaseDiffTol] = useState(22);
  const [generateActionPoses, setGenerateActionPoses] = useState(true);
  const [busy, setBusy] = useState(false);
  const [overwriteConfirm, setOverwriteConfirm] = useState<{
    message: string;
    onConfirm: () => Promise<void>;
  } | null>(null);
  const [templateDoc, setTemplateDoc] = useState<DecodedAseTemplateDto | null>(null);

  const stageRef = useRef<HTMLDivElement | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const previewBigRef = useRef<HTMLCanvasElement | null>(null);
  const previewFrontRef = useRef<HTMLCanvasElement | null>(null);
  const previewBackRef = useRef<HTMLCanvasElement | null>(null);
  const dragStateRef = useRef<{
    key: BoxKey;
    mode: "move" | "resize";
    startX: number;
    startY: number;
    orig: CropBox;
    scale: number;
  } | null>(null);

  // Load matching official compact template (for exact layer names & base mannequin pixels!)
  useEffect(() => {
    if (!open) return;
    const sexCode = sex === 1 ? "m" : "f";
    const fname = `yeguo_${part}_${sexCode}_compact.ase`;
    api
      .loadOfficialTemplate(fname)
      .then(setTemplateDoc)
      .catch(() => setTemplateDoc(null));
  }, [open, part, sex]);

  const baseRefs = useMemo(() => {
    if (!templateDoc || !templateDoc.frames[0]) return null;
    const refLayers = templateDoc.frames[0].layers.filter((l) =>
      l.name.startsWith("参考"),
    );
    if (refLayers.length === 0) return null;
    const merged = new Uint8ClampedArray(COMPACT_W * COMPACT_H * 4);
    for (let i = refLayers.length - 1; i >= 0; i--) {
      const src = refLayers[i].rgba;
      for (let p = 0; p < merged.length && p < src.length; p += 4) {
        if (src[p + 3] > 0) {
          merged[p] = src[p];
          merged[p + 1] = src[p + 1];
          merged[p + 2] = src[p + 2];
          merged[p + 3] = src[p + 3];
        }
      }
    }
    return {
      big: cropFromCompact(merged, TARGET_RECTS.big),
      front: cropFromCompact(merged, TARGET_RECTS.front),
      back: cropFromCompact(merged, TARGET_RECTS.back),
    };
  }, [templateDoc]);

  const applySplitPreset = useCallback(
    (source: HTMLImageElement, mode: "full" | "left" | "right") => {
      setSplitMode(mode);
      if (mode === "left") {
        setBoxes(
          defaultBoxesForRegion(0, 0, source.naturalWidth / 2, source.naturalHeight),
        );
        setSex(1);
      } else if (mode === "right") {
        setBoxes(
          defaultBoxesForRegion(
            source.naturalWidth / 2,
            0,
            source.naturalWidth / 2,
            source.naturalHeight,
          ),
        );
        setSex(2);
      } else {
        setBoxes(
          defaultBoxesForRegion(0, 0, source.naturalWidth, source.naturalHeight),
        );
      }
    },
    [],
  );

  const handleLoadFile = (file: File) => {
    const cleanName = file.name.replace(/\.[^.]+$/, "").slice(0, 24);
    if (cleanName) setName(cleanName);
    const url = URL.createObjectURL(file);
    const nextImg = new Image();
    nextImg.onload = () => {
      if (imgUrl) URL.revokeObjectURL(imgUrl);
      setImgUrl(url);
      setImg(nextImg);
      const isDual = nextImg.naturalWidth / Math.max(1, nextImg.naturalHeight) >= 1.55;
      applySplitPreset(nextImg, isDual ? "right" : "full");
    };
    nextImg.src = url;
  };

  // Render live 3-view transparent pixel previews
  useEffect(() => {
    if (!img) return;
    const pairs: Array<[BoxKey, HTMLCanvasElement | null]> = [
      ["big", previewBigRef.current],
      ["front", previewFrontRef.current],
      ["back", previewBackRef.current],
    ];
    for (const [key, canvas] of pairs) {
      if (!canvas) continue;
      const target = TARGET_RECTS[key];
      const rgba = extractCleanSprite(
        img,
        boxes[key],
        target.w,
        target.h,
        removeWhite,
        whiteTol,
        subtractBase && baseRefs ? baseRefs[key] : null,
        baseDiffTol,
      );
      const ctx = canvas.getContext("2d");
      if (ctx) {
        ctx.clearRect(0, 0, target.w, target.h);
        const copy = new Uint8ClampedArray(new ArrayBuffer(rgba.length));
        copy.set(rgba);
        ctx.putImageData(new ImageData(copy, target.w, target.h), 0, 0);
      }
    }
  }, [img, boxes, removeWhite, whiteTol, subtractBase, baseDiffTol, baseRefs]);

  const startDrag = (
    e: React.PointerEvent,
    key: BoxKey,
    mode: "move" | "resize",
  ) => {
    if (!img || !stageRef.current) return;
    e.preventDefault();
    e.stopPropagation();
    const rect = stageRef.current.getBoundingClientRect();
    const scale = img.naturalWidth / Math.max(1, rect.width);
    dragStateRef.current = {
      key,
      mode,
      startX: e.clientX,
      startY: e.clientY,
      orig: { ...boxes[key] },
      scale,
    };

    const onMove = (ev: PointerEvent) => {
      const st = dragStateRef.current;
      if (!st || !img) return;
      const dx = (ev.clientX - st.startX) * st.scale;
      const dy = (ev.clientY - st.startY) * st.scale;
      setBoxes((prev) => {
        const next = { ...prev };
        if (st.mode === "move") {
          next[st.key] = {
            ...st.orig,
            x: Math.max(0, Math.min(img.naturalWidth - st.orig.w, st.orig.x + dx)),
            y: Math.max(0, Math.min(img.naturalHeight - st.orig.h, st.orig.y + dy)),
          };
        } else {
          const nextW = Math.max(
            24,
            Math.min(img.naturalWidth - st.orig.x, st.orig.w + dx),
          );
          const nextH = (nextW * 3) / 2;
          if (st.orig.y + nextH <= img.naturalHeight) {
            next[st.key] = { ...st.orig, w: nextW, h: nextH };
          }
        }
        return next;
      });
    };
    const onUp = () => {
      dragStateRef.current = null;
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
  };

  const buildCompactLayers = () => {
    if (!img) return null;
    const big = extractCleanSprite(
      img,
      boxes.big,
      TARGET_RECTS.big.w,
      TARGET_RECTS.big.h,
      removeWhite,
      whiteTol,
      subtractBase && baseRefs ? baseRefs.big : null,
      baseDiffTol,
    );
    const front = extractCleanSprite(
      img,
      boxes.front,
      TARGET_RECTS.front.w,
      TARGET_RECTS.front.h,
      removeWhite,
      whiteTol,
      subtractBase && baseRefs ? baseRefs.front : null,
      baseDiffTol,
    );
    const back = extractCleanSprite(
      img,
      boxes.back,
      TARGET_RECTS.back.w,
      TARGET_RECTS.back.h,
      removeWhite,
      whiteTol,
      subtractBase && baseRefs ? baseRefs.back : null,
      baseDiffTol,
    );

    const bigLayerData = blitIntoCompact(big, TARGET_RECTS.big);
    const frontLayerData = blitIntoCompact(front, TARGET_RECTS.front);
    const backLayerData = blitIntoCompact(back, TARGET_RECTS.back);

    const templateLayers = templateDoc?.frames[0]?.layers ?? [];
    if (templateLayers.length > 0) {
      return templateLayers.map((l) => {
        if (l.name.startsWith("参考")) {
          return {
            name: l.name,
            visible: l.visible,
            data: new Uint8ClampedArray(l.rgba),
          };
        }
        if (l.name.includes("大人物")) {
          return { name: l.name, visible: true, data: bigLayerData };
        }
        if (l.name.includes("正面") && !l.name.includes("下摆")) {
          return { name: l.name, visible: true, data: frontLayerData };
        }
        if (l.name.includes("背面") && !l.name.includes("下摆")) {
          return { name: l.name, visible: true, data: backLayerData };
        }
        return {
          name: l.name,
          visible: true,
          data: new Uint8ClampedArray(COMPACT_W * COMPACT_H * 4),
        };
      });
    }

    return [
      { name: "绘制_大人物", visible: true, data: bigLayerData },
      { name: "绘制_小人正面", visible: true, data: frontLayerData },
      { name: "绘制_小人背面", visible: true, data: backLayerData },
    ];
  };

  const handleSendToStudio = () => {
    const built = buildCompactLayers();
    if (!built) return;
    const doc: DecodedAseTemplateDto = {
      name: name.trim() || "同人切图",
      part,
      width: COMPACT_W,
      height: COMPACT_H,
      frames: [
        {
          durationMs: 150,
          layers: built.map((l) => ({
            name: l.name,
            visible: l.visible,
            rgba: Array.from(l.data),
          })),
        },
      ],
    };
    onOpenInStudio(doc.name, part, sex, doc);
    onOpenChange(false);
  };

  const handlePublishNow = async (overwrite = false) => {
    const built = buildCompactLayers();
    if (!built || busy) return;
    setBusy(true);
    try {
      const res = await api.publishStudioGarment({
        name: name.trim() || "同人自制服装",
        part,
        sex,
        width: COMPACT_W,
        height: COMPACT_H,
        layers: built.map((l) => ({
          name: l.name,
          visible: l.visible,
          rgbaBase64: bytesToBase64(l.data),
        })),
        generateActionPoses,
        wearImmediately: true,
        exportPackage: true,
        overwrite,
      });
      const verb = res.overwritten ? "已覆盖发布" : "已切图发布";
      const motionNote =
        res.generatedFrames > 0 ? `（含 ${res.generatedFrames} 帧动作）` : "";
      const pkgDir = res.packagePath
        ? res.packagePath.replace(/[\\/][^\\/]+$/, "")
        : undefined;
      onPublished(
        res.snapshot,
        `${verb}「${res.garmentName}」${motionNote}并穿戴`,
        pkgDir,
      );
      onOpenChange(false);
    } catch (e) {
      const conflict = parseConflictMessage(e);
      if (conflict && !overwrite) {
        setOverwriteConfirm({
          message: conflict,
          onConfirm: async () => {
            setOverwriteConfirm(null);
            await handlePublishNow(true);
          },
        });
      } else {
        onToast(`发布失败：${String(e)}`);
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
    <YgDialog
      open={open}
      onOpenChange={onOpenChange}
      title="同人展示图智能切图导入"
      contentClassName="w-[min(860px,calc(100vw-32px))] max-w-none"
    >
      <div className="space-y-3.5">
        <input
          ref={fileInputRef}
          type="file"
          accept="image/png,image/jpeg,image/webp"
          onChange={(e) => {
            const f = e.target.files?.[0];
            if (f) handleLoadFile(f);
            e.target.value = "";
          }}
          className="hidden"
        />

        {!img ? (
          <div
            onDragOver={(e) => e.preventDefault()}
            onDrop={(e) => {
              e.preventDefault();
              const f = e.dataTransfer.files?.[0];
              if (f) handleLoadFile(f);
            }}
            onClick={() => fileInputRef.current?.click()}
            className="flex h-[260px] cursor-pointer flex-col items-center justify-center gap-2.5 rounded-2xl border-2 border-dashed border-line-strong bg-subtle/40 transition-colors hover:border-accent hover:bg-accent-soft/20"
          >
            <div className="flex size-12 items-center justify-center rounded-2xl bg-surface text-accent shadow-xs">
              <Upload className="size-5" />
            </div>
            <p className="text-[13.5px] font-semibold text-foreground">
              点击选择或拖入同人展示图（PNG / JPG）
            </p>
            <p className="text-[12px] text-muted">
              支持单性三视图与左右双性拼图，自动定位大人物 / 正面 / 背面并去白底
            </p>
          </div>
        ) : (
          <div className="grid grid-cols-1 gap-4 md:grid-cols-12">
            {/* Left: Interactive crop alignment viewport */}
            <div className="space-y-2.5 md:col-span-7">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex items-center gap-1 rounded-xl bg-subtle p-0.5 text-[11.5px]">
                  {(
                    [
                      { id: "full", label: "整张单图" },
                      { id: "left", label: "左半 (男)" },
                      { id: "right", label: "右半 (女)" },
                    ] as const
                  ).map((m) => (
                    <button
                      key={m.id}
                      type="button"
                      onClick={() => applySplitPreset(img, m.id)}
                      className={cn(
                        "cursor-pointer rounded-lg px-2.5 py-1 font-medium transition-colors",
                        splitMode === m.id
                          ? "bg-surface text-foreground shadow-2xs"
                          : "text-secondary hover:text-foreground",
                      )}
                    >
                      {m.label}
                    </button>
                  ))}
                </div>
                <button
                  type="button"
                  onClick={() => fileInputRef.current?.click()}
                  className="cursor-pointer rounded-lg bg-subtle px-2.5 py-1 text-[11.5px] font-medium text-secondary hover:text-foreground"
                >
                  更换图片
                </button>
              </div>

              <div className="flex items-center justify-center overflow-hidden rounded-2xl bg-[#1e202c] p-2">
                <div
                  ref={stageRef}
                  className="relative inline-block max-h-[340px] select-none"
                >
                  <img
                    src={imgUrl ?? ""}
                    alt="展示图"
                    draggable={false}
                    className="block max-h-[340px] max-w-full object-contain"
                  />
                  {(["big", "front", "back"] as BoxKey[]).map((key) => {
                    const b = boxes[key];
                    const style = BOX_STYLES[key];
                    return (
                      <div
                        key={key}
                        onPointerDown={(e) => startDrag(e, key, "move")}
                        style={{
                          left: `${(b.x / img.naturalWidth) * 100}%`,
                          top: `${(b.y / img.naturalHeight) * 100}%`,
                          width: `${(b.w / img.naturalWidth) * 100}%`,
                          height: `${(b.h / img.naturalHeight) * 100}%`,
                        }}
                        className={cn(
                          "absolute cursor-move border-2 transition-none",
                          style.border,
                        )}
                      >
                        <span
                          className={cn(
                            "pointer-events-none absolute -top-5 left-0 rounded px-1.5 py-0.5 text-[10px] font-semibold whitespace-nowrap",
                            style.badge,
                          )}
                        >
                          {style.label}
                        </span>
                        <div
                          onPointerDown={(e) => startDrag(e, key, "resize")}
                          title="拖动等比缩放选框"
                          className="absolute -right-1.5 -bottom-1.5 size-3.5 cursor-nwse-resize rounded-sm border border-white bg-accent shadow-xs"
                        />
                      </div>
                    );
                  })}
                </div>
              </div>
            </div>

            {/* Right: Live transparent extraction preview + settings */}
            <div className="flex flex-col justify-between gap-3 md:col-span-5">
              <div className="space-y-3">
                {/* 3 live pixel previews on checkerboard */}
                <div className="flex items-end justify-around rounded-2xl bg-subtle/60 p-3">
                  <div className="flex flex-col items-center gap-1">
                    <canvas
                      ref={previewBigRef}
                      width={100}
                      height={150}
                      style={{
                        imageRendering: "pixelated",
                        backgroundImage:
                          "linear-gradient(45deg,#e2e8f0 25%,transparent 25%),linear-gradient(-45deg,#e2e8f0 25%,transparent 25%),linear-gradient(45deg,transparent 75%,#e2e8f0 75%),linear-gradient(-45deg,transparent 75%,#e2e8f0 75%)",
                        backgroundSize: "10px 10px",
                        backgroundPosition: "0 0,0 5px,5px -5px,-5px 0",
                      }}
                      className="h-[114px] w-[76px] rounded-lg bg-white ring-1 ring-line"
                    />
                    <span className="text-[10.5px] text-muted">大人物</span>
                  </div>
                  <div className="flex flex-col items-center gap-1">
                    <canvas
                      ref={previewFrontRef}
                      width={40}
                      height={60}
                      style={{
                        imageRendering: "pixelated",
                        backgroundImage:
                          "linear-gradient(45deg,#e2e8f0 25%,transparent 25%),linear-gradient(-45deg,#e2e8f0 25%,transparent 25%),linear-gradient(45deg,transparent 75%,#e2e8f0 75%),linear-gradient(-45deg,transparent 75%,#e2e8f0 75%)",
                        backgroundSize: "8px 8px",
                        backgroundPosition: "0 0,0 4px,4px -4px,-4px 0",
                      }}
                      className="h-[78px] w-[52px] rounded-lg bg-white ring-1 ring-line"
                    />
                    <span className="text-[10.5px] text-muted">正面</span>
                  </div>
                  <div className="flex flex-col items-center gap-1">
                    <canvas
                      ref={previewBackRef}
                      width={40}
                      height={60}
                      style={{
                        imageRendering: "pixelated",
                        backgroundImage:
                          "linear-gradient(45deg,#e2e8f0 25%,transparent 25%),linear-gradient(-45deg,#e2e8f0 25%,transparent 25%),linear-gradient(45deg,transparent 75%,#e2e8f0 75%),linear-gradient(-45deg,transparent 75%,#e2e8f0 75%)",
                        backgroundSize: "8px 8px",
                        backgroundPosition: "0 0,0 4px,4px -4px,-4px 0",
                      }}
                      className="h-[78px] w-[52px] rounded-lg bg-white ring-1 ring-line"
                    />
                    <span className="text-[10.5px] text-muted">背面</span>
                  </div>
                </div>

                {/* Metadata */}
                <div className="space-y-2">
                  <input
                    type="text"
                    value={name}
                    onChange={(e) => setName(e.target.value)}
                    placeholder="服装名称…"
                    className="h-9 w-full rounded-xl border border-line bg-subtle/50 px-3 text-[12.5px] text-foreground focus:border-accent focus:outline-none"
                  />
                  <div className="grid grid-cols-2 gap-2">
                    <YgSelect
                      ariaLabel="服装部位"
                      value={part}
                      onValueChange={setPart}
                      options={PART_TABS.filter((p) => p.id !== "all").map((p) => ({
                        value: p.id,
                        label: p.label,
                      }))}
                    />
                    <YgSelect
                      ariaLabel="适用性别"
                      value={String(sex)}
                      onValueChange={(v) => setSex(Number(v))}
                      options={[
                        { value: "2", label: "女" },
                        { value: "1", label: "男" },
                        { value: "0", label: "通用" },
                      ]}
                    />
                  </div>
                </div>

                {/* Smart matting toggles */}
                <div className="space-y-2 rounded-xl bg-subtle/45 p-2.5 text-[12px]">
                  <label className="flex cursor-pointer items-center justify-between gap-2">
                    <span className="flex items-center gap-1.5">
                      <input
                        type="checkbox"
                        checked={removeWhite}
                        onChange={(e) => setRemoveWhite(e.target.checked)}
                        className="accent-accent"
                      />
                      <Eraser className="size-3.5 text-secondary" />
                      <span>边缘去白底</span>
                    </span>
                    {removeWhite && (
                      <input
                        type="range"
                        min={5}
                        max={60}
                        value={whiteTol}
                        onChange={(e) => setWhiteTol(Number(e.target.value))}
                        className="w-20 accent-accent"
                      />
                    )}
                  </label>

                  <label className="flex cursor-pointer items-center justify-between gap-2">
                    <span className="flex items-center gap-1.5">
                      <input
                        type="checkbox"
                        checked={subtractBase}
                        onChange={(e) => setSubtractBase(e.target.checked)}
                        className="accent-accent"
                      />
                      <Sparkles className="size-3.5 text-secondary" />
                      <span>差分扣除官方底模</span>
                    </span>
                    {subtractBase && (
                      <input
                        type="range"
                        min={8}
                        max={55}
                        value={baseDiffTol}
                        onChange={(e) => setBaseDiffTol(Number(e.target.value))}
                        className="w-20 accent-accent"
                      />
                    )}
                  </label>

                  <label className="flex cursor-pointer items-center gap-1.5">
                    <input
                      type="checkbox"
                      checked={generateActionPoses}
                      onChange={(e) => setGenerateActionPoses(e.target.checked)}
                      className="accent-accent"
                    />
                    <span>自动生成动作帧</span>
                  </label>
                </div>
              </div>

              <div className="flex items-center gap-2 pt-1">
                <button
                  type="button"
                  onClick={handleSendToStudio}
                  className="flex h-9.5 flex-1 cursor-pointer items-center justify-center gap-1.5 rounded-xl bg-subtle px-3 text-[12.5px] font-medium text-foreground transition-colors hover:bg-subtle/80 active:scale-[0.97]"
                >
                  <Paintbrush className="size-3.5" />
                  <span>进画布微调</span>
                </button>
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => void handlePublishNow()}
                  className="flex h-9.5 flex-1 cursor-pointer items-center justify-center gap-1.5 rounded-xl bg-accent px-3 text-[12.5px] font-medium text-accent-fg transition-opacity hover:opacity-92 disabled:opacity-50 active:scale-[0.97]"
                >
                  <Shirt className="size-3.5" />
                  <span>{busy ? "合成中…" : "一键穿戴"}</span>
                </button>
              </div>
            </div>
          </div>
        )}
      </div>
    </YgDialog>
    <YgDialog
      open={Boolean(overwriteConfirm)}
      onOpenChange={(o) => {
        if (!o) setOverwriteConfirm(null);
      }}
      title="确认覆盖同名文件"
      contentClassName="w-[min(380px,calc(100vw-32px))]"
    >
      <div className="space-y-4">
        <p className="text-[13px] leading-relaxed text-foreground">
          {overwriteConfirm?.message}
        </p>
        <div className="flex justify-end gap-2">
          <button
            type="button"
            onClick={() => setOverwriteConfirm(null)}
            className="h-9 cursor-pointer rounded-xl px-3.5 text-[12.5px] font-medium text-secondary hover:bg-subtle hover:text-foreground"
          >
            取消
          </button>
          <button
            type="button"
            onClick={() => void overwriteConfirm?.onConfirm()}
            className="h-9 cursor-pointer rounded-xl bg-accent px-4 text-[12.5px] font-medium text-accent-fg hover:opacity-92"
          >
            覆盖保存
          </button>
        </div>
      </div>
    </YgDialog>
    </>
  );
}
