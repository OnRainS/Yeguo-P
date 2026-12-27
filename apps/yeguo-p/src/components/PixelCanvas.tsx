import { useCallback, useEffect, useRef, useState } from "react";
import {
  CopyPlus,
  Download,
  Eraser,
  Eye,
  EyeOff,
  FlipHorizontal2,
  Grid3x3,
  Hand,
  ImagePlus,
  Layers,
  Layers2,
  PaintBucket,
  Pause,
  PenTool,
  Pencil,
  Pipette,
  Play,
  Plus,
  Redo2,
  Save,
  Shirt,
  Trash2,
  Undo2,
  ZoomIn,
  ZoomOut,
} from "lucide-react";
import { YgDialog, YgSelect } from "@/components/ui/Primitives";
import { api, isTauriRuntime, parseConflictMessage } from "@/lib/api";
import { cn } from "@/lib/cn";
import {
  PART_TABS,
  type AppSnapshotDto,
  type DecodedAseTemplateDto,
} from "@/lib/types";

type ToolId = "pencil" | "eraser" | "fill" | "eyedropper" | "pan";

interface Layer {
  id: string;
  name: string;
  visible: boolean;
  data: Uint8ClampedArray;
}

interface AnimationFrame {
  id: string;
  durationMs: number;
  layers: Layer[];
}

interface HistoryEntry {
  width: number;
  height: number;
  frames: AnimationFrame[];
}

interface PixelCanvasProps {
  active?: boolean;
  projectDir?: string;
  projectName?: string;
  defaultPart?: string;
  defaultSex?: number;
  defaultActionPoses?: boolean;
  loadedTemplate?: DecodedAseTemplateDto | null;
  onSaved?: () => void;
  onSnapshotChange?: (snap: AppSnapshotDto) => void;
  onToast: (msg: string, action?: { label: string; onClick: () => void }) => void;
}

const STARTER_PALETTE = [
  "#141518",
  "#ffffff",
  "#c43665",
  "#f472b6",
  "#fb7185",
  "#f59e0b",
  "#fde047",
  "#4ade80",
  "#22d3ee",
  "#3b82f6",
  "#818cf8",
  "#a855f7",
  "#fed7aa",
  "#d6a37a",
  "#8c5a3c",
  "#64748b",
];

const CANVAS_PRESETS = [
  { label: "64×64", w: 64, h: 64 },
  { label: "96×128", w: 96, h: 128 },
  { label: "240×250", w: 240, h: 250 },
];

function hexToRgba(hex: string): [number, number, number, number] {
  const clean = hex.replace("#", "");
  const full =
    clean.length === 3
      ? clean
          .split("")
          .map((c) => c + c)
          .join("")
      : clean;
  const num = Number.parseInt(full, 16);
  if (Number.isNaN(num)) return [20, 21, 24, 255];
  return [(num >> 16) & 255, (num >> 8) & 255, num & 255, 255];
}

function rgbaToHex(r: number, g: number, b: number): string {
  return (
    "#" + [r, g, b].map((v) => v.toString(16).padStart(2, "0")).join("")
  );
}

function makeLayer(name: string, w: number, h: number): Layer {
  return {
    id: `l-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
    name,
    visible: true,
    data: new Uint8ClampedArray(w * h * 4),
  };
}

function makeFrame(w: number, h: number, durationMs = 150): AnimationFrame {
  return {
    id: `f-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
    durationMs,
    layers: [makeLayer("图层 1", w, h)],
  };
}

function cloneFrames(frames: AnimationFrame[]): AnimationFrame[] {
  return frames.map((f) => ({
    ...f,
    layers: f.layers.map((l) => ({
      ...l,
      data: new Uint8ClampedArray(l.data),
    })),
  }));
}

function compositeLayersRgba(
  layers: Layer[],
  w: number,
  h: number,
): Uint8ClampedArray<ArrayBuffer> {
  const out = new Uint8ClampedArray(new ArrayBuffer(w * h * 4));
  for (let li = layers.length - 1; li >= 0; li--) {
    const layer = layers[li];
    if (!layer.visible) continue;
    const src = layer.data;
    for (let i = 0; i < out.length; i += 4) {
      const sa = src[i + 3];
      if (sa === 0) continue;
      if (sa === 255 || out[i + 3] === 0) {
        out[i] = src[i];
        out[i + 1] = src[i + 1];
        out[i + 2] = src[i + 2];
        out[i + 3] = sa;
      } else {
        const a = sa / 255;
        const da = out[i + 3] / 255;
        const oa = a + da * (1 - a);
        out[i] = Math.round((src[i] * a + out[i] * da * (1 - a)) / oa);
        out[i + 1] = Math.round(
          (src[i + 1] * a + out[i + 1] * da * (1 - a)) / oa,
        );
        out[i + 2] = Math.round(
          (src[i + 2] * a + out[i + 2] * da * (1 - a)) / oa,
        );
        out[i + 3] = Math.round(oa * 255);
      }
    }
  }
  return out;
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

export function PixelCanvas({
  active = true,
  projectDir,
  projectName,
  defaultPart,
  defaultSex,
  defaultActionPoses = false,
  loadedTemplate,
  onSaved,
  onSnapshotChange,
  onToast,
}: PixelCanvasProps) {
  const [width, setWidth] = useState(64);
  const [height, setHeight] = useState(64);
  const [frames, setFrames] = useState<AnimationFrame[]>(() => [
    makeFrame(64, 64, 150),
  ]);
  const [activeFrameIdx, setActiveFrameIdx] = useState(0);
  const [activeLayerIdx, setActiveLayerIdx] = useState(0);
  const [playing, setPlaying] = useState(false);
  const [onionSkin, setOnionSkin] = useState(false);

  const [tool, setTool] = useState<ToolId>("pencil");
  const [color, setColor] = useState("#161820");
  const [brushSize, setBrushSize] = useState(1);
  const [symmetryX, setSymmetryX] = useState(false);
  const [symmetryAxisX, setSymmetryAxisX] = useState(32);
  const [showGrid, setShowGrid] = useState(true);
  const [penOnly, setPenOnly] = useState(false);
  const [zoom, setZoom] = useState(7);
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const [saving, setSaving] = useState(false);
  const [publishOpen, setPublishOpen] = useState(false);
  const [publishing, setPublishing] = useState(false);
  const [pubName, setPubName] = useState(projectName || "我的自制服装");
  const [pubPart, setPubPart] = useState(defaultPart || "clot");
  const [pubSex, setPubSex] = useState(defaultSex ?? 2);
  const [pubActionPoses, setPubActionPoses] = useState(defaultActionPoses);
  const [pubWearNow, setPubWearNow] = useState(true);
  const [pubExportPkg, setPubExportPkg] = useState(true);
  const [overwriteConfirm, setOverwriteConfirm] = useState<{
    message: string;
    onConfirm: () => Promise<void>;
  } | null>(null);
  const [hoverPixel, setHoverPixel] = useState<{ x: number; y: number } | null>(
    null,
  );
  const [spacePanning, setSpacePanning] = useState(false);
  const draggingAxisRef = useRef(false);

  const historyRef = useRef<HistoryEntry[]>([]);
  const futureRef = useRef<HistoryEntry[]>([]);
  const [historyMeta, setHistoryMeta] = useState({ undo: 0, redo: 0 });

  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const onionCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const drawingRef = useRef(false);
  const lastPixelRef = useRef<{ x: number; y: number } | null>(null);
  const panStartRef = useRef<{
    x: number;
    y: number;
    px: number;
    py: number;
  } | null>(null);
  const pointersRef = useRef<Map<number, { x: number; y: number }>>(new Map());
  const pinchStartDistRef = useRef<number | null>(null);
  const pinchStartZoomRef = useRef<number>(7);

  const safeFrameIdx = Math.min(activeFrameIdx, Math.max(0, frames.length - 1));
  const currentFrame = frames[safeFrameIdx] ?? frames[0];
  const layers = currentFrame?.layers ?? [];
  const safeLayerIdx = Math.min(activeLayerIdx, Math.max(0, layers.length - 1));

  const pushHistory = useCallback(
    (snapshot: AnimationFrame[], snapW = width, snapH = height) => {
      historyRef.current = [
        ...historyRef.current.slice(-39),
        { width: snapW, height: snapH, frames: cloneFrames(snapshot) },
      ];
      futureRef.current = [];
      setHistoryMeta({ undo: historyRef.current.length, redo: 0 });
    },
    [width, height],
  );

  const handleUndo = useCallback(() => {
    const prev = historyRef.current.pop();
    if (!prev) return;
    futureRef.current.push({
      width,
      height,
      frames: cloneFrames(frames),
    });
    setWidth(prev.width);
    setHeight(prev.height);
    setFrames(prev.frames);
    setHistoryMeta({
      undo: historyRef.current.length,
      redo: futureRef.current.length,
    });
  }, [frames, width, height]);

  const handleRedo = useCallback(() => {
    const next = futureRef.current.pop();
    if (!next) return;
    historyRef.current.push({
      width,
      height,
      frames: cloneFrames(frames),
    });
    setWidth(next.width);
    setHeight(next.height);
    setFrames(next.frames);
    setHistoryMeta({
      undo: historyRef.current.length,
      redo: futureRef.current.length,
    });
  }, [frames, width, height]);

  // Studio-exclusive keyboard shortcuts (zero conflict with right-hand outfit panel)
  useEffect(() => {
    if (!active) return;
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      const inInput =
        target?.tagName === "INPUT" ||
        target?.tagName === "TEXTAREA" ||
        target?.isContentEditable;
      if (inInput) return;

      if (e.code === "Space") {
        e.preventDefault();
        setSpacePanning(true);
        return;
      }

      if (e.ctrlKey || e.metaKey) {
        const k = e.key.toLowerCase();
        if (k === "z" && !e.shiftKey) {
          e.preventDefault();
          handleUndo();
        } else if (k === "y" || (k === "z" && e.shiftKey)) {
          e.preventDefault();
          handleRedo();
        }
        return;
      }

      switch (e.key.toLowerCase()) {
        case "b":
          setTool("pencil");
          break;
        case "e":
          setTool("eraser");
          break;
        case "g":
          setTool("fill");
          break;
        case "i":
          setTool("eyedropper");
          break;
        case "h":
          setTool("pan");
          break;
        case "[":
          setBrushSize((s) => Math.max(1, s - 1));
          break;
        case "]":
          setBrushSize((s) => Math.min(8, s + 1));
          break;
      }
    };
    const onKeyUp = (e: KeyboardEvent) => {
      if (e.code === "Space") setSpacePanning(false);
    };
    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
    };
  }, [active, handleUndo, handleRedo]);

  // Animation playback timer respecting per-frame durationMs
  useEffect(() => {
    if (!playing || frames.length <= 1) return;
    const dur = Math.max(40, currentFrame?.durationMs ?? 150);
    const timer = window.setTimeout(() => {
      setActiveFrameIdx((i) => (i + 1) % frames.length);
    }, dur);
    return () => window.clearTimeout(timer);
  }, [playing, frames.length, safeFrameIdx, currentFrame?.durationMs]);

  // Render current frame + optional onion skin (previous frame)
  const renderComposite = useCallback(() => {
    const canvas = canvasRef.current;
    if (canvas && currentFrame) {
      const ctx = canvas.getContext("2d");
      if (ctx) {
        const out = compositeLayersRgba(currentFrame.layers, width, height);
        ctx.putImageData(new ImageData(out, width, height), 0, 0);
      }
    }

    const onion = onionCanvasRef.current;
    if (onion) {
      const octx = onion.getContext("2d");
      if (octx) {
        octx.clearRect(0, 0, width, height);
        if (onionSkin && !playing && safeFrameIdx > 0) {
          const prevFrame = frames[safeFrameIdx - 1];
          if (prevFrame) {
            const out = compositeLayersRgba(prevFrame.layers, width, height);
            octx.putImageData(new ImageData(out, width, height), 0, 0);
          }
        }
      }
    }
  }, [currentFrame, frames, safeFrameIdx, onionSkin, playing, width, height]);

  useEffect(() => {
    renderComposite();
  }, [renderComposite]);

  // Load multi-frame official template OR part-auto-layered garment from Rust
  useEffect(() => {
    if (!loadedTemplate) return;
    setPlaying(false);
    setWidth(loadedTemplate.width);
    setHeight(loadedTemplate.height);
    const decodedFrames: AnimationFrame[] =
      loadedTemplate.frames.length > 0
        ? loadedTemplate.frames.map((fr, fi) => ({
            id: `tpl-f-${Date.now()}-${fi}`,
            durationMs: fr.durationMs || 150,
            layers:
              fr.layers.length > 0
                ? fr.layers.map((l, li) => ({
                    id: `tpl-l-${Date.now()}-${fi}-${li}`,
                    name: l.name,
                    visible: l.visible,
                    data: new Uint8ClampedArray(l.rgba),
                  }))
                : [makeLayer("图层 1", loadedTemplate.width, loadedTemplate.height)],
          }))
        : [makeFrame(loadedTemplate.width, loadedTemplate.height, 150)];
    setFrames(decodedFrames);
    setActiveFrameIdx(0);
    setActiveLayerIdx(0);
    historyRef.current = [];
    futureRef.current = [];
    setHistoryMeta({ undo: 0, redo: 0 });
    setPan({ x: 0, y: 0 });
    setZoom(loadedTemplate.width >= 200 ? 2 : 4);
    setSymmetryAxisX(
      loadedTemplate.width === 240 ? 69 : Math.floor(loadedTemplate.width / 2),
    );
  }, [loadedTemplate]);

  const resizeCanvas = (newW: number, newH: number) => {
    if (newW === width && newH === height) return;
    setPlaying(false);
    pushHistory(frames, width, height);

    const oldW = width;
    const oldH = height;
    const offsetX = Math.floor((newW - oldW) / 2);
    const offsetY = Math.floor((newH - oldH) / 2);

    const resizedFrames: AnimationFrame[] = frames.map((fr) => ({
      ...fr,
      layers: fr.layers.map((layer) => {
        const nextData = new Uint8ClampedArray(newW * newH * 4);
        const startX = Math.max(0, -offsetX);
        const startY = Math.max(0, -offsetY);
        const endX = Math.min(oldW, newW - offsetX);
        const endY = Math.min(oldH, newH - offsetY);
        for (let y = startY; y < endY; y++) {
          const dstY = y + offsetY;
          for (let x = startX; x < endX; x++) {
            const dstX = x + offsetX;
            const srcIdx = (y * oldW + x) * 4;
            const dstIdx = (dstY * newW + dstX) * 4;
            nextData[dstIdx] = layer.data[srcIdx];
            nextData[dstIdx + 1] = layer.data[srcIdx + 1];
            nextData[dstIdx + 2] = layer.data[srcIdx + 2];
            nextData[dstIdx + 3] = layer.data[srcIdx + 3];
          }
        }
        return { ...layer, data: nextData };
      }),
    }));

    setWidth(newW);
    setHeight(newH);
    setFrames(resizedFrames);
    setPan({ x: 0, y: 0 });
    setZoom(newW <= 64 ? 7 : newW <= 128 ? 4 : 2);
    setSymmetryAxisX(newW === 240 ? 69 : Math.floor(newW / 2));
    onToast(`画布已调整为 ${newW}×${newH}（已保留原有内容）`);
  };

  const clientToPixel = (clientX: number, clientY: number) => {
    const canvas = canvasRef.current;
    if (!canvas) return null;
    const rect = canvas.getBoundingClientRect();
    const x = Math.floor(((clientX - rect.left) / rect.width) * width);
    const y = Math.floor(((clientY - rect.top) / rect.height) * height);
    if (x < 0 || y < 0 || x >= width || y >= height) return null;
    return { x, y };
  };

  const stampPixel = (
    data: Uint8ClampedArray,
    cx: number,
    cy: number,
    rgba: [number, number, number, number],
  ) => {
    const half = Math.floor(brushSize / 2);
    const plot = (px: number, py: number) => {
      if (px < 0 || py < 0 || px >= width || py >= height) return;
      const idx = (py * width + px) * 4;
      data[idx] = rgba[0];
      data[idx + 1] = rgba[1];
      data[idx + 2] = rgba[2];
      data[idx + 3] = rgba[3];
    };
    for (let dy = -half; dy < brushSize - half; dy++) {
      for (let dx = -half; dx < brushSize - half; dx++) {
        plot(cx + dx, cy + dy);
        if (symmetryX) {
          const mirrorX = Math.round(symmetryAxisX * 2 - 1 - (cx + dx));
          plot(mirrorX, cy + dy);
        }
      }
    }
  };

  const drawLine = (
    data: Uint8ClampedArray,
    x0: number,
    y0: number,
    x1: number,
    y1: number,
    rgba: [number, number, number, number],
  ) => {
    let cx = x0;
    let cy = y0;
    const dx = Math.abs(x1 - x0);
    const dy = Math.abs(y1 - y0);
    const sx = x0 < x1 ? 1 : -1;
    const sy = y0 < y1 ? 1 : -1;
    let err = dx - dy;
    while (true) {
      stampPixel(data, cx, cy, rgba);
      if (cx === x1 && cy === y1) break;
      const e2 = 2 * err;
      if (e2 > -dy) {
        err -= dy;
        cx += sx;
      }
      if (e2 < dx) {
        err += dx;
        cy += sy;
      }
    }
  };

  const floodFill = (
    data: Uint8ClampedArray,
    sx: number,
    sy: number,
    fillRgba: [number, number, number, number],
  ) => {
    const startIdx = (sy * width + sx) * 4;
    const tr = data[startIdx];
    const tg = data[startIdx + 1];
    const tb = data[startIdx + 2];
    const ta = data[startIdx + 3];
    if (
      tr === fillRgba[0] &&
      tg === fillRgba[1] &&
      tb === fillRgba[2] &&
      ta === fillRgba[3]
    ) {
      return;
    }
    const stack: Array<[number, number]> = [[sx, sy]];
    const visited = new Uint8Array(width * height);
    while (stack.length > 0) {
      const [x, y] = stack.pop()!;
      const p = y * width + x;
      if (visited[p]) continue;
      const idx = p * 4;
      if (
        data[idx] !== tr ||
        data[idx + 1] !== tg ||
        data[idx + 2] !== tb ||
        data[idx + 3] !== ta
      ) {
        continue;
      }
      visited[p] = 1;
      data[idx] = fillRgba[0];
      data[idx + 1] = fillRgba[1];
      data[idx + 2] = fillRgba[2];
      data[idx + 3] = fillRgba[3];
      if (x > 0) stack.push([x - 1, y]);
      if (x + 1 < width) stack.push([x + 1, y]);
      if (y > 0) stack.push([x, y - 1]);
      if (y + 1 < height) stack.push([x, y + 1]);
    }
  };

  const mutateActiveLayer = (fn: (data: Uint8ClampedArray) => void) => {
    setFrames((prev) =>
      prev.map((fr, fi) => {
        if (fi !== safeFrameIdx) return fr;
        return {
          ...fr,
          layers: fr.layers.map((l, li) => {
            if (li !== safeLayerIdx) return l;
            const next = new Uint8ClampedArray(l.data);
            fn(next);
            return { ...l, data: next };
          }),
        };
      }),
    );
  };

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    if ((e.target as HTMLElement).closest("button, input, label, [data-canvas-ui]")) {
      return;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    pointersRef.current.set(e.pointerId, { x: e.clientX, y: e.clientY });

    if (pointersRef.current.size === 2) {
      drawingRef.current = false;
      const pts = Array.from(pointersRef.current.values());
      pinchStartDistRef.current = Math.hypot(
        pts[0].x - pts[1].x,
        pts[0].y - pts[1].y,
      );
      pinchStartZoomRef.current = zoom;
      return;
    }

    const shouldPan =
      tool === "pan" ||
      spacePanning ||
      e.button === 1 ||
      (penOnly && e.pointerType === "touch");
    if (shouldPan) {
      panStartRef.current = {
        x: e.clientX,
        y: e.clientY,
        px: pan.x,
        py: pan.y,
      };
      return;
    }

    if (playing) setPlaying(false);
    const pt = clientToPixel(e.clientX, e.clientY);
    if (!pt) return;

    if (tool === "eyedropper") {
      const ctx = canvasRef.current?.getContext("2d");
      if (ctx) {
        const px = ctx.getImageData(pt.x, pt.y, 1, 1).data;
        if (px[3] > 0) {
          setColor(rgbaToHex(px[0], px[1], px[2]));
          setTool("pencil");
        }
      }
      return;
    }

    pushHistory(frames);

    if (tool === "fill") {
      const fillRgba = hexToRgba(color);
      mutateActiveLayer((data) => floodFill(data, pt.x, pt.y, fillRgba));
      return;
    }

    drawingRef.current = true;
    lastPixelRef.current = pt;
    const rgba: [number, number, number, number] =
      tool === "eraser" ? [0, 0, 0, 0] : hexToRgba(color);
    mutateActiveLayer((data) => stampPixel(data, pt.x, pt.y, rgba));
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (pointersRef.current.has(e.pointerId)) {
      pointersRef.current.set(e.pointerId, { x: e.clientX, y: e.clientY });
    }

    if (pointersRef.current.size === 2 && pinchStartDistRef.current) {
      const pts = Array.from(pointersRef.current.values());
      const dist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y);
      const scale = dist / Math.max(10, pinchStartDistRef.current);
      setZoom(Math.max(1.5, Math.min(24, pinchStartZoomRef.current * scale)));
      return;
    }

    if (draggingAxisRef.current) {
      const canvas = canvasRef.current;
      if (canvas) {
        const rect = canvas.getBoundingClientRect();
        const x = Math.round(((e.clientX - rect.left) / rect.width) * width);
        setSymmetryAxisX(Math.max(1, Math.min(width - 1, x)));
      }
      return;
    }

    if (panStartRef.current) {
      setPan({
        x: panStartRef.current.px + (e.clientX - panStartRef.current.x),
        y: panStartRef.current.py + (e.clientY - panStartRef.current.y),
      });
      return;
    }

    const pt = clientToPixel(e.clientX, e.clientY);
    setHoverPixel(pt);

    if (!drawingRef.current || !pt) return;
    const prevPt = lastPixelRef.current ?? pt;
    lastPixelRef.current = pt;
    const rgba: [number, number, number, number] =
      tool === "eraser" ? [0, 0, 0, 0] : hexToRgba(color);
    mutateActiveLayer((data) =>
      drawLine(data, prevPt.x, prevPt.y, pt.x, pt.y, rgba),
    );
  };

  const handlePointerUp = (e: React.PointerEvent<HTMLDivElement>) => {
    pointersRef.current.delete(e.pointerId);
    if (pointersRef.current.size < 2) {
      pinchStartDistRef.current = null;
    }
    draggingAxisRef.current = false;
    drawingRef.current = false;
    lastPixelRef.current = null;
    panStartRef.current = null;
  };

  const handleWheel = (e: React.WheelEvent<HTMLDivElement>) => {
    e.preventDefault();
    const factor = e.deltaY < 0 ? 1.15 : 0.87;
    setZoom((z) =>
      Math.max(1.5, Math.min(24, Number((z * factor).toFixed(2)))),
    );
  };

  const handleImportPng = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const img = new Image();
    img.onload = () => {
      const off = document.createElement("canvas");
      off.width = width;
      off.height = height;
      const ctx = off.getContext("2d");
      if (!ctx) return;
      ctx.imageSmoothingEnabled = false;
      ctx.drawImage(img, 0, 0, width, height);
      const imported = ctx.getImageData(0, 0, width, height).data;
      pushHistory(frames);
      mutateActiveLayer((data) => data.set(imported));
      onToast(`已导入参考图 ${file.name}`);
      URL.revokeObjectURL(img.src);
    };
    img.src = URL.createObjectURL(file);
    e.target.value = "";
  };

  const openPublishDialog = () => {
    setPubName(
      (projectName || "我的自制服装")
        .replace(/^空白画布.*/, "我的自制服装")
        .replace(/\s*·\s*(静态|动画)$/, ""),
    );
    if (defaultPart) setPubPart(defaultPart);
    if (typeof defaultSex === "number") setPubSex(defaultSex);
    setPubActionPoses(defaultActionPoses);
    setPublishOpen(true);
  };

  const publishGarment = async (overwrite: boolean) => {
    const trimmed = pubName.trim();
    if (!trimmed || publishing || !currentFrame) return;
    setPublishing(true);
    try {
      const res = await api.publishStudioGarment({
        name: trimmed,
        part: pubPart,
        sex: pubSex,
        width,
        height,
        layers: currentFrame.layers.map((l) => ({
          name: l.name,
          visible: l.visible,
          rgbaBase64: bytesToBase64(l.data),
        })),
        generateActionPoses: pubActionPoses,
        wearImmediately: pubWearNow,
        exportPackage: pubExportPkg,
        overwrite,
      });
      onSnapshotChange?.(res.snapshot);
      onSaved?.();
      setPublishOpen(false);
      const verb = res.overwritten ? "已覆盖" : "已生成";
      const motionNote =
        res.generatedFrames > 0
          ? `（含 ${res.generatedFrames} 帧动作）`
          : res.actionPoseNote
            ? `（${res.actionPoseNote}）`
            : "";
      if (res.packagePath) {
        const dir = res.packagePath.replace(/[\\/][^\\/]+$/, "");
        onToast(
          `${verb}「${res.garmentName}」${motionNote}${pubWearNow ? "并已穿戴" : ""}`,
          {
            label: "打开部件包",
            onClick: () => void api.openFolder(dir),
          },
        );
      } else {
        onToast(
          `${verb}「${res.garmentName}」${motionNote}${pubWearNow ? "并已穿戴" : ""}`,
        );
      }
    } catch (err) {
      const conflict = parseConflictMessage(err);
      if (conflict && !overwrite) {
        setOverwriteConfirm({
          message: conflict,
          onConfirm: async () => {
            setOverwriteConfirm(null);
            await publishGarment(true);
          },
        });
      } else {
        onToast(`发布失败：${String(err)}`);
      }
    } finally {
      setPublishing(false);
    }
  };

  const handlePublishGarment = async (e: React.FormEvent) => {
    e.preventDefault();
    await publishGarment(false);
  };

  const handleSaveToProject = async (overwrite = false) => {
    const canvas = canvasRef.current;
    if (!canvas || saving) return;
    setSaving(true);
    try {
      const blob = await new Promise<Blob | null>((resolve) =>
        canvas.toBlob(resolve, "image/png"),
      );
      if (!blob) throw new Error("PNG 编码失败");

      if (isTauriRuntime()) {
        const arr = Array.from(new Uint8Array(await blob.arrayBuffer()));
        const fname = `${projectName || "canvas"}_f${safeFrameIdx + 1}_${width}x${height}.png`;
        const savedPath = await api.saveStudioCanvasPng(
          projectDir ?? "",
          fname,
          arr,
          overwrite,
        );
        onSaved?.();
        const dir = savedPath.replace(/[\\/][^\\/]+$/, "");
        onToast(`${overwrite ? "已覆盖导出" : "已导出"} ${fname}`, {
          label: "打开目录",
          onClick: () => void api.openFolder(dir),
        });
      } else {
        const url = URL.createObjectURL(blob);
        const a = document.createElement("a");
        a.href = url;
        a.download = `${projectName || "yeguo-pixel"}_f${safeFrameIdx + 1}.png`;
        a.click();
        URL.revokeObjectURL(url);
        onToast("已导出 PNG 图片");
      }
    } catch (err) {
      const conflict = parseConflictMessage(err);
      if (conflict && !overwrite) {
        setOverwriteConfirm({
          message: conflict,
          onConfirm: async () => {
            setOverwriteConfirm(null);
            await handleSaveToProject(true);
          },
        });
      } else {
        onToast(`保存失败：${String(err)}`);
      }
    } finally {
      setSaving(false);
    }
  };

  // Layer actions (applied across all frames to keep animation layer structure aligned)
  const addLayer = () => {
    pushHistory(frames);
    const lname = `图层 ${layers.length + 1}`;
    setFrames((prev) =>
      prev.map((fr) => ({
        ...fr,
        layers: [makeLayer(lname, width, height), ...fr.layers],
      })),
    );
    setActiveLayerIdx(0);
  };

  const deleteLayer = (li: number) => {
    if (layers.length <= 1) return;
    pushHistory(frames);
    setFrames((prev) =>
      prev.map((fr) => ({
        ...fr,
        layers: fr.layers.filter((_, idx) => idx !== li),
      })),
    );
    setActiveLayerIdx((cur) => Math.max(0, Math.min(cur, layers.length - 2)));
  };

  const toggleLayerVisible = (li: number) => {
    setFrames((prev) =>
      prev.map((fr) => ({
        ...fr,
        layers: fr.layers.map((l, idx) =>
          idx === li ? { ...l, visible: !l.visible } : l,
        ),
      })),
    );
  };

  // Animation frame actions
  const addBlankFrame = () => {
    pushHistory(frames);
    const fresh: AnimationFrame = {
      id: `f-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
      durationMs: currentFrame?.durationMs ?? 150,
      layers: layers.map((l) => ({
        id: `l-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
        name: l.name,
        visible: l.visible,
        data: new Uint8ClampedArray(width * height * 4),
      })),
    };
    const nextIdx = safeFrameIdx + 1;
    setFrames((prev) => [
      ...prev.slice(0, nextIdx),
      fresh,
      ...prev.slice(nextIdx),
    ]);
    setActiveFrameIdx(nextIdx);
  };

  const duplicateCurrentFrame = () => {
    pushHistory(frames);
    const copy: AnimationFrame = {
      id: `f-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
      durationMs: currentFrame.durationMs,
      layers: currentFrame.layers.map((l) => ({
        ...l,
        id: `l-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
        data: new Uint8ClampedArray(l.data),
      })),
    };
    const nextIdx = safeFrameIdx + 1;
    setFrames((prev) => [
      ...prev.slice(0, nextIdx),
      copy,
      ...prev.slice(nextIdx),
    ]);
    setActiveFrameIdx(nextIdx);
  };

  const deleteCurrentFrame = () => {
    if (frames.length <= 1) return;
    setPlaying(false);
    pushHistory(frames);
    setFrames((prev) => prev.filter((_, idx) => idx !== safeFrameIdx));
    setActiveFrameIdx((cur) => Math.max(0, cur - 1));
  };

  const updateFrameDuration = (ms: number) => {
    const clamped = Math.max(40, Math.min(5000, ms));
    setFrames((prev) =>
      prev.map((fr, idx) =>
        idx === safeFrameIdx ? { ...fr, durationMs: clamped } : fr,
      ),
    );
  };

  const tools: Array<{ id: ToolId; label: string; icon: typeof Pencil }> = [
    { id: "pencil", label: "铅笔", icon: Pencil },
    { id: "eraser", label: "橡皮", icon: Eraser },
    { id: "fill", label: "油漆桶", icon: PaintBucket },
    { id: "eyedropper", label: "吸管", icon: Pipette },
    { id: "pan", label: "抓手", icon: Hand },
  ];

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col overflow-hidden rounded-[18px] bg-subtle/45">
      {/* Top touch-friendly studio capsule toolbar */}
      <div className="flex flex-wrap items-center justify-between gap-2 px-3 py-2">
        <div className="flex flex-wrap items-center gap-1">
          <div className="flex items-center gap-0.5 rounded-full bg-surface p-0.5 shadow-[0_1px_2px_rgba(15,23,42,0.04)]">
            {tools.map((t) => {
              const Icon = t.icon;
              const active = tool === t.id;
              return (
                <button
                  key={t.id}
                  type="button"
                  onClick={() => setTool(t.id)}
                  title={t.label}
                  className={cn(
                    "flex h-7.5 cursor-pointer items-center gap-1 rounded-full px-2.5 text-[12px] font-medium transition-colors active:scale-[0.95]",
                    active
                      ? "bg-accent text-accent-fg"
                      : "text-secondary hover:text-foreground",
                  )}
                >
                  <Icon className="size-3.5" />
                  <span className="hidden sm:inline">{t.label}</span>
                </button>
              );
            })}
          </div>

          <div className="flex h-8.5 items-center rounded-full bg-surface p-0.5 shadow-[0_1px_2px_rgba(15,23,42,0.04)]">
            {[1, 2, 3, 4].map((sz) => (
              <button
                key={sz}
                type="button"
                onClick={() => setBrushSize(sz)}
                className={cn(
                  "h-full w-7 cursor-pointer rounded-full text-[11.5px] font-medium tabular-nums transition-colors",
                  brushSize === sz
                    ? "bg-accent text-accent-fg"
                    : "text-secondary hover:text-foreground",
                )}
              >
                {sz}
              </button>
            ))}
          </div>

          <button
            type="button"
            onClick={() => setSymmetryX((v) => !v)}
            title="水平对称绘画（可拖动对称轴或输入 X 坐标）"
            className={cn(
              "flex h-8.5 cursor-pointer items-center gap-1 rounded-full px-2.5 text-[12px] font-medium transition-colors active:scale-[0.95]",
              symmetryX
                ? "bg-accent text-accent-fg"
                : "bg-surface text-secondary hover:text-foreground",
            )}
          >
            <FlipHorizontal2 className="size-3.5" />
            <span>对称</span>
          </button>

          {symmetryX && (
            <label
              title="对称轴 X 像素坐标（也可直接在画布上拖动轴线顶部手柄）"
              className="flex h-8.5 items-center gap-1 rounded-full bg-surface px-2.5 text-[11.5px] text-secondary"
            >
              <span>X</span>
              <input
                type="number"
                min={1}
                max={width - 1}
                value={symmetryAxisX}
                onChange={(e) =>
                  setSymmetryAxisX(
                    Math.max(1, Math.min(width - 1, Number(e.target.value) || 1)),
                  )
                }
                className="w-10 bg-transparent text-center font-mono text-[11.5px] text-foreground focus:outline-none"
              />
            </label>
          )}

          <button
            type="button"
            onClick={() => setOnionSkin((v) => !v)}
            title="洋葱皮（显示上一帧残影辅助绘制动画）"
            className={cn(
              "flex h-8.5 cursor-pointer items-center gap-1 rounded-full px-2.5 text-[12px] font-medium transition-colors active:scale-[0.95]",
              onionSkin
                ? "bg-accent text-accent-fg"
                : "bg-surface text-secondary hover:text-foreground",
            )}
          >
            <Layers2 className="size-3.5" />
            <span>洋葱皮</span>
          </button>

          <button
            type="button"
            onClick={() => setShowGrid((v) => !v)}
            title="显示像素网格"
            className={cn(
              "flex size-8.5 cursor-pointer items-center justify-center rounded-full transition-colors active:scale-[0.95]",
              showGrid
                ? "bg-accent text-accent-fg"
                : "bg-surface text-secondary hover:text-foreground",
            )}
          >
            <Grid3x3 className="size-3.5" />
          </button>

          <button
            type="button"
            onClick={() => setPenOnly((v) => !v)}
            title="平板防误触：开启后仅手写笔可绘制，手指自动平移"
            className={cn(
              "flex h-8.5 cursor-pointer items-center gap-1 rounded-full px-2.5 text-[12px] font-medium transition-colors active:scale-[0.95]",
              penOnly
                ? "bg-accent text-accent-fg"
                : "bg-surface text-secondary hover:text-foreground",
            )}
          >
            <PenTool className="size-3.5" />
            <span>防误触</span>
          </button>
        </div>

        <div className="flex items-center gap-1.5">
          <button
            type="button"
            onClick={handleUndo}
            disabled={historyMeta.undo === 0}
            title="撤销"
            className="flex size-8.5 cursor-pointer items-center justify-center rounded-full bg-surface text-foreground hover:bg-subtle disabled:opacity-35"
          >
            <Undo2 className="size-3.5" />
          </button>
          <button
            type="button"
            onClick={handleRedo}
            disabled={historyMeta.redo === 0}
            title="重做"
            className="flex size-8.5 cursor-pointer items-center justify-center rounded-full bg-surface text-foreground hover:bg-subtle disabled:opacity-35"
          >
            <Redo2 className="size-3.5" />
          </button>

          <input
            ref={fileInputRef}
            type="file"
            accept="image/png,image/webp,image/jpeg"
            onChange={handleImportPng}
            className="hidden"
          />
          <button
            type="button"
            onClick={() => fileInputRef.current?.click()}
            title="导入图片到当前图层"
            className="flex h-8.5 cursor-pointer items-center gap-1 rounded-full bg-surface px-3 text-[12px] font-medium text-foreground hover:bg-subtle"
          >
            <ImagePlus className="size-3.5" />
            <span>导入图</span>
          </button>

          <button
            type="button"
            onClick={() => void handleSaveToProject()}
            disabled={saving}
            className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-full bg-surface px-3 text-[12px] font-medium text-foreground hover:bg-subtle disabled:opacity-50 active:scale-[0.96]"
          >
            {isTauriRuntime() ? (
              <Save className="size-3.5" />
            ) : (
              <Download className="size-3.5" />
            )}
            <span>{saving ? "保存中…" : "导出 PNG"}</span>
          </button>

          {isTauriRuntime() && (
            <button
              type="button"
              onClick={openPublishDialog}
              className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-full bg-accent px-3.5 text-[12px] font-medium text-accent-fg hover:opacity-92 active:scale-[0.96]"
            >
              <Shirt className="size-3.5" />
              <span>穿戴 / 导出部件</span>
            </button>
          )}
        </div>
      </div>

      <YgDialog
        open={publishOpen}
        onOpenChange={setPublishOpen}
        title="发布为游戏服装部件"
      >
        <form onSubmit={handlePublishGarment} className="space-y-3.5">
          <div>
            <label className="mb-1 block text-[12px] font-medium text-secondary">
              服装名称
            </label>
            <input
              type="text"
              value={pubName}
              onChange={(e) => setPubName(e.target.value)}
              placeholder="输入服装名称…"
              className="h-9.5 w-full rounded-xl border border-line bg-subtle/50 px-3 text-[13px] text-foreground focus:border-accent focus:outline-none"
            />
          </div>

          <div className="grid grid-cols-2 gap-2.5">
            <div>
              <label className="mb-1 block text-[12px] font-medium text-secondary">
                服装部位
              </label>
              <YgSelect
                ariaLabel="服装部位"
                value={pubPart}
                onValueChange={setPubPart}
                options={PART_TABS.filter((p) => p.id !== "all").map((p) => ({
                  value: p.id,
                  label: p.label,
                }))}
              />
            </div>
            <div>
              <label className="mb-1 block text-[12px] font-medium text-secondary">
                适用性别
              </label>
              <YgSelect
                ariaLabel="适用性别"
                value={String(pubSex)}
                onValueChange={(v) => setPubSex(Number(v))}
                options={[
                  { value: "2", label: "女" },
                  { value: "1", label: "男" },
                  { value: "0", label: "通用" },
                ]}
              />
            </div>
          </div>

          <div className="space-y-2 rounded-xl bg-subtle/45 p-3 text-[12.5px] text-foreground">
            <label className="flex cursor-pointer items-center gap-2">
              <input
                type="checkbox"
                checked={pubActionPoses}
                onChange={(e) => setPubActionPoses(e.target.checked)}
                className="accent-accent"
              />
              <span>自动补全游戏动帧（可选，用于导出游戏动作包）</span>
            </label>
            <label className="flex cursor-pointer items-center gap-2">
              <input
                type="checkbox"
                checked={pubWearNow}
                onChange={(e) => setPubWearNow(e.target.checked)}
                className="accent-accent"
              />
              <span>立即穿到右侧角色并加入图鉴</span>
            </label>
            <label className="flex cursor-pointer items-center gap-2">
              <input
                type="checkbox"
                checked={pubExportPkg}
                onChange={(e) => setPubExportPkg(e.target.checked)}
                className="accent-accent"
              />
              <span>同时导出标准服装部件包 (.zip)</span>
            </label>
          </div>

          <div className="flex justify-end gap-2 pt-1">
            <button
              type="button"
              onClick={() => setPublishOpen(false)}
              className="h-9 cursor-pointer rounded-xl px-3.5 text-[12.5px] font-medium text-secondary hover:bg-subtle hover:text-foreground"
            >
              取消
            </button>
            <button
              type="submit"
              disabled={!pubName.trim() || publishing}
              className="h-9 cursor-pointer rounded-xl bg-accent px-4 text-[12.5px] font-medium text-accent-fg hover:opacity-92 disabled:opacity-45"
            >
              {publishing ? "合成中…" : "生成并穿戴"}
            </button>
          </div>
        </form>
      </YgDialog>

      <YgDialog
        open={Boolean(overwriteConfirm)}
        onOpenChange={(open) => {
          if (!open) setOverwriteConfirm(null);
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

      {/* Main canvas + side palette/layers */}
      <div className="flex min-h-0 flex-1 overflow-hidden">
        <div
          onPointerDown={handlePointerDown}
          onPointerMove={handlePointerMove}
          onPointerUp={handlePointerUp}
          onPointerCancel={handlePointerUp}
          onPointerLeave={() => setHoverPixel(null)}
          onWheel={handleWheel}
          style={{ touchAction: "none" }}
          className={cn(
            "relative flex min-w-0 flex-1 items-center justify-center overflow-hidden bg-stage select-none",
            tool === "pan" || spacePanning
              ? "cursor-grab active:cursor-grabbing"
              : tool === "eyedropper"
                ? "cursor-crosshair"
                : hoverPixel
                  ? "cursor-none"
                  : "cursor-crosshair",
          )}
        >
          <div
            style={{
              transform: `translate(${pan.x}px, ${pan.y}px)`,
              width: `${width * zoom}px`,
              height: `${height * zoom}px`,
              backgroundColor: "#ffffff",
              backgroundImage:
                "linear-gradient(45deg, #eef0f5 25%, transparent 25%), linear-gradient(-45deg, #eef0f5 25%, transparent 25%), linear-gradient(45deg, transparent 75%, #eef0f5 75%), linear-gradient(-45deg, transparent 75%, #eef0f5 75%)",
              backgroundSize: "16px 16px",
              backgroundPosition: "0 0, 0 8px, 8px -8px, -8px 0",
            }}
            className="relative shrink-0 shadow-md ring-1 ring-black/15 dark:ring-white/15"
          >
            {/* Onion-skin underlay (previous frame at 30% opacity) */}
            <canvas
              ref={onionCanvasRef}
              width={width}
              height={height}
              className="pixelated pointer-events-none absolute inset-0 block h-full w-full opacity-30"
            />
            <canvas
              ref={canvasRef}
              width={width}
              height={height}
              className="pixelated relative block h-full w-full"
            />
            {showGrid && zoom >= 4 && (
              <div
                className="pointer-events-none absolute inset-0"
                style={{
                  backgroundImage:
                    "linear-gradient(to right, oklch(0.5 0 0 / 0.16) 1px, transparent 1px), linear-gradient(to bottom, oklch(0.5 0 0 / 0.16) 1px, transparent 1px)",
                  backgroundSize: `${zoom}px ${zoom}px`,
                }}
              />
            )}
            {/* Movable & draggable symmetry axis */}
            {symmetryX && (
              <div
                style={{ left: `${symmetryAxisX * zoom}px` }}
                className="pointer-events-none absolute inset-y-0 w-px bg-accent/85"
              >
                <div
                  onPointerDown={(e) => {
                    e.stopPropagation();
                    draggingAxisRef.current = true;
                  }}
                  title="左右拖动调整对称轴位置"
                  className="pointer-events-auto absolute -top-2.5 -left-2.5 flex size-5 cursor-ew-resize items-center justify-center rounded-full border border-accent bg-surface text-[9px] font-bold text-accent shadow-sm"
                >
                  ↔
                </div>
              </div>
            )}
            {/* Live pixel-snapped brush cursor + mirrored ghost cursor */}
            {hoverPixel &&
              !spacePanning &&
              (tool === "pencil" || tool === "eraser" || tool === "fill") && (() => {
                const half = Math.floor(brushSize / 2);
                const bx = (hoverPixel.x - half) * zoom;
                const by = (hoverPixel.y - half) * zoom;
                const bsz = (tool === "fill" ? 1 : brushSize) * zoom;
                const mirrorX = Math.round(
                  symmetryAxisX * 2 - 1 - (hoverPixel.x - half) - (brushSize - 1),
                ) * zoom;
                return (
                  <>
                    <div
                      style={{
                        left: `${bx}px`,
                        top: `${by}px`,
                        width: `${bsz}px`,
                        height: `${bsz}px`,
                        backgroundColor:
                          tool === "pencil" ? `${color}66` : "transparent",
                      }}
                      className={cn(
                        "pointer-events-none absolute box-border",
                        tool === "eraser"
                          ? "border border-dashed border-red-500 bg-white/35"
                          : "border border-black/80 ring-1 ring-white/80",
                      )}
                    />
                    {symmetryX && tool !== "fill" && (
                      <div
                        style={{
                          left: `${mirrorX}px`,
                          top: `${by}px`,
                          width: `${bsz}px`,
                          height: `${bsz}px`,
                          backgroundColor:
                            tool === "pencil" ? `${color}40` : "transparent",
                        }}
                        className="pointer-events-none absolute box-border border border-dashed border-accent"
                      />
                    )}
                  </>
                );
              })()}
          </div>

          <div
            data-canvas-ui="true"
            onPointerDown={(e) => e.stopPropagation()}
            onWheel={(e) => e.stopPropagation()}
            className="glass-pill absolute bottom-3 left-3 z-20 flex items-center gap-1.5 rounded-xl px-2.5 py-1 text-[11.5px]"
          >
            <button
              type="button"
              onClick={() => setZoom((z) => Math.max(1.5, Number((z / 1.25).toFixed(2))))}
              aria-label="缩小画布"
              className="flex size-6 cursor-pointer items-center justify-center rounded-lg text-secondary hover:bg-subtle hover:text-foreground"
            >
              <ZoomOut className="size-3.5" />
            </button>
            <span className="min-w-[40px] text-center tabular-nums text-foreground">
              {Math.round(zoom * 100)}%
            </span>
            <button
              type="button"
              onClick={() => setZoom((z) => Math.min(24, Number((z * 1.25).toFixed(2))))}
              aria-label="放大画布"
              className="flex size-6 cursor-pointer items-center justify-center rounded-lg text-secondary hover:bg-subtle hover:text-foreground"
            >
              <ZoomIn className="size-3.5" />
            </button>
            <span className="mx-1 h-3.5 w-px bg-line-strong" />
            {CANVAS_PRESETS.map((p) => (
              <button
                key={p.label}
                type="button"
                onClick={() => resizeCanvas(p.w, p.h)}
                className={cn(
                  "cursor-pointer rounded-lg px-2 py-0.5 tabular-nums transition-colors",
                  width === p.w && height === p.h
                    ? "bg-accent text-accent-fg"
                    : "text-secondary hover:bg-subtle hover:text-foreground",
                )}
              >
                {p.label}
              </button>
            ))}
            {hoverPixel && (
              <>
                <span className="mx-1 h-3.5 w-px bg-line-strong" />
                <span className="font-mono text-[11px] tabular-nums text-muted">
                  {hoverPixel.x}, {hoverPixel.y}
                </span>
              </>
            )}
          </div>
        </div>

        {/* Right dock: Colors + Layers */}
        <div className="flex w-[184px] shrink-0 flex-col bg-surface p-3">
          <div className="mb-2 flex items-center justify-between gap-2">
            <span className="text-[11.5px] font-semibold text-foreground">
              调色板
            </span>
            <label className="flex cursor-pointer items-center gap-1.5">
              <input
                type="color"
                value={color}
                onChange={(e) => setColor(e.target.value)}
                className="size-5.5 cursor-pointer rounded-full border border-line bg-transparent p-0"
              />
              <span className="font-mono text-[11px] text-secondary">
                {color.toUpperCase()}
              </span>
            </label>
          </div>
          <div className="grid grid-cols-4 gap-1.5">
            {STARTER_PALETTE.map((swatch) => (
              <button
                key={swatch}
                type="button"
                onClick={() => {
                  setColor(swatch);
                  if (tool === "eraser" || tool === "pan") setTool("pencil");
                }}
                className={cn(
                  "h-6 w-full cursor-pointer rounded-[8px] border transition-transform active:scale-90",
                  color.toLowerCase() === swatch.toLowerCase()
                    ? "border-accent ring-2 ring-accent/35"
                    : "border-black/12 dark:border-white/15",
                )}
                style={{ backgroundColor: swatch }}
                aria-label={swatch}
              />
            ))}
          </div>

          <div className="mt-3.5 flex min-h-0 flex-1 flex-col border-t border-line pt-2.5">
            <div className="mb-2 flex items-center justify-between">
              <div className="flex items-center gap-1.5 text-[11.5px] font-semibold text-foreground">
                <Layers className="size-3.5 text-secondary" />
                <span>图层 ({layers.length})</span>
              </div>
              <button
                type="button"
                onClick={addLayer}
                title="新建图层"
                className="flex size-6 cursor-pointer items-center justify-center rounded-full bg-subtle text-foreground hover:bg-subtle/80"
              >
                <Plus className="size-3.5" />
              </button>
            </div>
            <div
              className="min-h-0 flex-1 space-y-1 overflow-y-auto"
              style={{ overscrollBehavior: "contain" }}
            >
              {layers.map((layer, li) => {
                const active = li === safeLayerIdx;
                return (
                  <div
                    key={layer.id}
                    onClick={() => setActiveLayerIdx(li)}
                    className={cn(
                      "flex cursor-pointer items-center justify-between gap-1 rounded-[10px] px-2 py-1.5 text-[11.5px] transition-colors",
                      active
                        ? "bg-accent font-medium text-accent-fg"
                        : "bg-subtle/55 text-secondary hover:bg-subtle hover:text-foreground",
                    )}
                  >
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        toggleLayerVisible(li);
                      }}
                      className={cn(
                        "shrink-0 cursor-pointer",
                        active ? "text-accent-fg" : "text-secondary hover:text-foreground",
                      )}
                    >
                      {layer.visible ? (
                        <Eye className="size-3.5" />
                      ) : (
                        <EyeOff className="size-3.5 opacity-50" />
                      )}
                    </button>
                    <span
                      className="min-w-0 flex-1 truncate"
                      title={layer.name}
                    >
                      {layer.name}
                    </span>
                    {layers.length > 1 && (
                      <button
                        type="button"
                        onClick={(e) => {
                          e.stopPropagation();
                          deleteLayer(li);
                        }}
                        className={cn(
                          "shrink-0 cursor-pointer",
                          active ? "text-accent-fg/75 hover:text-accent-fg" : "text-muted hover:text-red-500",
                        )}
                      >
                        <Trash2 className="size-3" />
                      </button>
                    )}
                  </div>
                );
              })}
            </div>
          </div>
        </div>
      </div>

      {/* Bottom Animation Timeline Strip */}
      <div className="flex shrink-0 items-center justify-between gap-3 px-3 py-2 select-none">
        <div className="flex shrink-0 items-center gap-1.5">
          <button
            type="button"
            onClick={() => setPlaying((v) => !v)}
            disabled={frames.length <= 1}
            title={playing ? "暂停动画" : "播放帧动画"}
            className={cn(
              "flex h-8 cursor-pointer items-center gap-1 rounded-full px-3 text-[12px] font-medium disabled:opacity-40 active:scale-[0.96]",
              playing
                ? "bg-accent text-accent-fg"
                : "bg-surface text-foreground hover:bg-subtle",
            )}
          >
            {playing ? (
              <Pause className="size-3.5" />
            ) : (
              <Play className="size-3.5" />
            )}
            <span>{playing ? "暂停" : "播放"}</span>
          </button>

          <label className="flex h-8 items-center gap-1 rounded-full bg-surface px-2.5 text-[11.5px] text-secondary">
            <span>帧时长</span>
            <input
              type="number"
              min={40}
              max={5000}
              step={10}
              value={currentFrame?.durationMs ?? 150}
              onChange={(e) =>
                updateFrameDuration(Number(e.target.value) || 150)
              }
              className="w-11 bg-transparent text-center font-mono text-[11.5px] text-foreground focus:outline-none"
            />
            <span>ms</span>
          </label>
        </div>

        {/* Frame pills */}
        <div className="flex min-w-0 flex-1 items-center gap-1 overflow-x-auto py-0.5">
          {frames.map((fr, idx) => (
            <button
              key={fr.id}
              type="button"
              onClick={() => {
                setPlaying(false);
                setActiveFrameIdx(idx);
              }}
              className={cn(
                "h-7 min-w-[34px] shrink-0 cursor-pointer rounded-full px-2.5 text-[11.5px] font-medium tabular-nums transition-colors",
                idx === safeFrameIdx
                  ? "bg-accent text-accent-fg"
                  : "bg-surface text-secondary hover:text-foreground",
              )}
            >
              {idx + 1}
            </button>
          ))}
        </div>

        <div className="flex shrink-0 items-center gap-1">
          <button
            type="button"
            onClick={addBlankFrame}
            title="新增空白帧"
            className="flex h-8 cursor-pointer items-center gap-1 rounded-full bg-surface px-2.5 text-[11.5px] font-medium text-foreground hover:bg-subtle active:scale-[0.96]"
          >
            <Plus className="size-3.5" />
            <span>加帧</span>
          </button>
          <button
            type="button"
            onClick={duplicateCurrentFrame}
            title="复制当前帧"
            className="flex size-8 cursor-pointer items-center justify-center rounded-full bg-surface text-secondary hover:bg-subtle hover:text-foreground"
          >
            <CopyPlus className="size-3.5" />
          </button>
          <button
            type="button"
            onClick={deleteCurrentFrame}
            disabled={frames.length <= 1}
            title="删除当前帧"
            className="flex size-8 cursor-pointer items-center justify-center rounded-full bg-surface text-secondary hover:bg-subtle hover:text-red-500 disabled:opacity-40"
          >
            <Trash2 className="size-3.5" />
          </button>
        </div>
      </div>
    </div>
  );
}
