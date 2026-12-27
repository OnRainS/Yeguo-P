import { memo, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Check, Sparkles } from "lucide-react";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { api, isTauriRuntime, setPreviewUrl } from "@/lib/api";
import { cn } from "@/lib/cn";

import { prefetchImages } from "@/lib/imageLoader";
import { PaginationBar } from "@/components/PaginationBar";
import { ProgressiveCardImage } from "@/components/ProgressiveCardImage";

import type { RelatedOutfitDto } from "@/lib/types";

interface SetsViewProps {
  active: boolean;
  previewRevision: number;
  equippedIds: Set<number>;
  search: string;
  showAll: boolean;
  slot?: number;
  available: Set<number> | null;
  hideUnavailable: boolean;
  colors: Record<number,string> | null;
  color: string;
  failed: boolean;
  onApplySet: (setType: number, name: string) => void;
}

const CARD_MIN_W = 114;
const CARD_TARGET_H = 176;
const GAP = 8;

export function SetsView({
  active,
  previewRevision,
  equippedIds,
  search, showAll, slot, available, hideUnavailable, colors, color, failed,
  onApplySet,
}: SetsViewProps) {
  const reducedMotion = useReducedMotion();
  const viewportRef = useRef<HTMLDivElement | null>(null);
  const [grid, setGrid] = useState({ cols: 5, rows: 3, rowHeight: 204 });
  const [allSets, setSets] = useState<RelatedOutfitDto[]>([]);
  const filtered = useMemo(() => allSets.filter(s =>
    (!hideUnavailable || (s.ids.length === s.totalCount && s.ids.every(id => available?.has(id)))) &&
    (color === "all" || s.ids.some(id => (colors?.[id] ?? "unknown") === color))
  ), [allSets, available, hideUnavailable, colors, color]);
  const sets = useMemo(() => slot === undefined ? filtered : filtered.filter(s => s.slots.includes(slot)), [filtered, slot]);
  const [loading, setLoading] = useState(false);
  const [page, setPage] = useState(1);
  const [direction, setDirection] = useState<1 | -1>(1);
  const [pageInput, setPageInput] = useState("1");

  useEffect(() => {
    const el = viewportRef.current;
    if (!el) return;
    const measure = (w: number, h: number) => {
      if (w <= 0 || h <= 0) return;
      const cols = Math.max(2, Math.floor((w + GAP) / (CARD_MIN_W + GAP)));
      const rows = Math.max(1, Math.floor((h + GAP) / (CARD_TARGET_H + GAP)));
      const rawRowH = Math.floor((h - (rows - 1) * GAP) / rows);
      const rowHeight = Math.max(164, Math.min(246, rawRowH));
      setGrid((prev) =>
        prev.cols === cols &&
        prev.rows === rows &&
        prev.rowHeight === rowHeight
          ? prev
          : { cols, rows, rowHeight },
      );
    };
    measure(el.clientWidth, el.clientHeight);
    const observer = new ResizeObserver((entries) => {
      for (const entry of entries) {
        measure(entry.contentRect.width, entry.contentRect.height);
      }
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  const matchRev = showAll ? 0 : previewRevision;
  useEffect(() => {
    if (!active || !isTauriRuntime()) return;
    let cancelled = false;
    const timer = window.setTimeout(
      async () => {
        setLoading(true);
        try {
          const list = await api.listRelatedOutfits(
            showAll,
            search.trim() ? search : null,
          );
          if (!cancelled) setSets(list);
        } finally {
          if (!cancelled) setLoading(false);
        }
      },
      search ? 100 : 0,
    );
    return () => { cancelled = true; window.clearTimeout(timer); };
  }, [active, showAll, search, matchRev]);

  const pageSize = grid.cols * grid.rows;
  const totalPages = Math.max(1, Math.ceil(sets.length / pageSize));
  const safePage = Math.min(page, totalPages);

  useEffect(() => {
    setPage(1);
    setDirection(1);
    setPageInput("1");
  }, [showAll, search, slot, hideUnavailable, color]);

  useEffect(() => {
    setPageInput(String(safePage));
  }, [safePage]);

  const pageStart = (safePage - 1) * pageSize;
  const pageSets = useMemo(
    () => sets.slice(pageStart, pageStart + pageSize),
    [sets, pageStart, pageSize],
  );

  const [pageAbort, setPageAbort] = useState<AbortController>(
    () => new AbortController(),
  );
  const pageKey = `${showAll ? "all" : "match"}-${search}:${safePage}`;

  useEffect(() => {
    const controller = new AbortController();
    setPageAbort(controller);

    const prefetchAbort = new AbortController();
    const timer = window.setTimeout(() => {
      if (!active || sets.length === 0) return;
      const urls: string[] = [];
      const nextStart = safePage * pageSize;
      const prevStart = (safePage - 2) * pageSize;
      if (nextStart < sets.length) {
        for (const s of sets.slice(nextStart, nextStart + pageSize)) {
          urls.push(setPreviewUrl(s.setType));
        }
      }
      if (prevStart >= 0) {
        for (const s of sets.slice(prevStart, prevStart + pageSize)) {
          urls.push(setPreviewUrl(s.setType));
        }
      }
      prefetchImages(urls, prefetchAbort.signal);
    }, 160);

    return () => {
      window.clearTimeout(timer);
      controller.abort();
      prefetchAbort.abort();
    };
  }, [pageKey, active, sets, safePage, pageSize]);

  const goToPage = useCallback(
    (next: number) => {
      const clamped = Math.max(1, Math.min(totalPages, next));
      setPage((prev) => {
        if (clamped !== prev) {
          setDirection(clamped > prev ? 1 : -1);
        }
        return clamped;
      });
      setPageInput(String(clamped));
    },
    [totalPages],
  );

  const slideOffset = reducedMotion ? 0 : 8;
  return (
    <>
      <div
        ref={viewportRef}
        className="relative min-h-0 flex-1 overflow-hidden"
      >
        {pageSets.length === 0 ? (
          <div className="flex h-full min-h-[220px] flex-col items-center justify-center gap-2.5 text-center">
            <div className="flex size-11 items-center justify-center rounded-full bg-subtle text-muted">
              <Sparkles className="size-5" strokeWidth={1.5} />
            </div>
            <p className="text-[13.5px] font-medium text-foreground">
              {failed && hideUnavailable ? "资源索引读取失败，可关闭有资源筛选" : loading || (hideUnavailable && !available) ? "正在加载套装…" : "没有符合条件的套装"}
            </p>
          </div>
        ) : (
          <AnimatePresence
            mode="popLayout"
            initial={false}
            custom={direction}
          >
            <motion.div
              key={pageKey}
              custom={direction}
              initial={{ opacity: 0, x: direction * slideOffset }}
              animate={{
                opacity: 1,
                x: 0,
                transition: {
                  duration: reducedMotion ? 0.1 : 0.16,
                  ease: [0.2, 0, 0, 1],
                },
              }}
              exit={{
                opacity: 0,
                x: -direction * slideOffset,
                transition: {
                  duration: 0.1,
                  ease: "easeOut",
                },
              }}
              className="grid w-full"
              style={{
                gridTemplateColumns: `repeat(${grid.cols}, minmax(0, 1fr))`,
                gap: `${GAP}px`,
              }}
            >
              {pageSets.map((set) => {
                const liveMatched = set.ids.reduce(
                  (acc, id) => acc + (equippedIds.has(id) ? 1 : 0),
                  0,
                );
                const fullyEquipped =
                  set.totalCount > 0 && liveMatched === set.totalCount;
                return (
                  <SetCard
                    key={set.setType}
                    showName={!!search.trim()}
                    selected={fullyEquipped}
                    matchedCount={liveMatched}
                    set={set}
                    rowHeight={grid.rowHeight}
                    abortSignal={pageAbort.signal}
                    onApplySet={onApplySet}
                  />
                );
              })}
            </motion.div>
          </AnimatePresence>
        )}
      </div>

      <PaginationBar
        page={safePage}
        totalPages={totalPages}
        pageInput={pageInput}
        onPageInputChange={setPageInput}
        onGoToPage={goToPage}
        keyboardActive={active}
        rangeText={`共 ${sets.length.toLocaleString()} 套`}
      />
    </>
  );
}

const SetCard = memo(function SetCard({
  set,
  showName,
  selected,
  matchedCount,
  rowHeight,
  abortSignal,
  onApplySet,
}: {
  set: RelatedOutfitDto;
  showName: boolean;
  selected: boolean;
  matchedCount: number;
  rowHeight: number;
  abortSignal: AbortSignal;
  onApplySet: (setType: number, name: string) => void;
}) {
  return (
    <button
      type="button"
      title={set.name}
      onClick={() => onApplySet(set.setType, set.name)}
      style={{ height: `${rowHeight}px` }}
      className={cn(
        "group relative flex min-w-0 cursor-pointer flex-col items-center rounded-[16px] px-2 pt-2.5 pb-2 text-center transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-accent active:scale-[0.97]",
        selected
          ? "bg-accent-soft/85 ring-1.5 ring-inset ring-accent/55"
          : "bg-subtle/55 hover:bg-subtle/75",
      )}
    >
      {/* Full-body lookbook silhouette at exact 1× integer pixels */}
      <div className="relative flex w-full flex-1 items-center justify-center overflow-hidden">
        <ProgressiveCardImage
          src={setPreviewUrl(set.setType)}
          alt={set.name}
          abortSignal={abortSignal}
          fallbackText="预览失败"
          integerScaleBox={{ maxW: 112, maxH: 156, maxScale: 1 }}
          imgClassName="transition-transform duration-150 ease-out group-hover:-translate-y-0.5"
          skeletonClassName="h-[100px] w-[54px] rounded-[10px]"
        />
        {selected ? (
          <span
            className="absolute top-0 right-0 flex size-5 items-center justify-center rounded-full bg-accent text-accent-fg shadow-xs"
            title="已穿戴"
          >
            <Check className="size-3" strokeWidth={2.6} />
          </span>
        ) : (
          matchedCount > 0 && (
            <span className="absolute top-0 right-0 rounded-full bg-accent px-1.5 py-0.5 text-[10px] font-medium text-accent-fg tabular-nums">
              {matchedCount}/{set.totalCount}
            </span>
          )
        )}
      </div>

      <span className={showName
        ? "mt-1 w-full truncate text-xs"
        : "glass-pill absolute inset-x-2 bottom-2 truncate rounded-full px-2 py-1 text-xs opacity-0 transition-opacity group-hover:opacity-100 group-focus-visible:opacity-100"}>
        {set.name.split("（")[0]}
      </span>
    </button>
  );
});
