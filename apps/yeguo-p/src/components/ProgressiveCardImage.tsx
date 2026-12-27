import { snapScale, usePixelRatio } from "@/lib/pixelScale";
import { memo, useEffect, useState } from "react";
import { RotateCw } from "lucide-react";
import { cn } from "@/lib/cn";
import { getCachedImage, requestImage } from "@/lib/imageLoader";

interface IntegerScaleBox {
  maxW: number;
  maxH: number;
  maxScale?: number;
}

interface ProgressiveCardImageProps {
  src: string;
  alt: string;
  abortSignal?: AbortSignal;
  fallbackText?: string;
  allowRetry?: boolean;
  /** When set, snaps pixel art to an exact integer multiplier (1×, 2×, 3×) so pixels stay 100% uniform */
  integerScaleBox?: IntegerScaleBox;
  imgClassName?: string;
  skeletonClassName?: string;
}

export const ProgressiveCardImage = memo(function ProgressiveCardImage({
  src,
  alt,
  abortSignal,
  fallbackText = "暂无图",
  allowRetry = true,
  integerScaleBox,
  imgClassName,
  skeletonClassName,
}: ProgressiveCardImageProps) {
  const initialCached = getCachedImage(src);
  const [resolvedUrl, setResolvedUrl] = useState<string | null>(initialCached);
  const [fromCache, setFromCache] = useState<boolean>(initialCached !== null);
  const [failed, setFailed] = useState(false);
  const [retrySeq, setRetrySeq] = useState(0);
  const [natSize, setNatSize] = useState<{ w: number; h: number } | null>(null);

  useEffect(() => {
    const cached = retrySeq === 0 ? getCachedImage(src) : null;
    if (cached) {
      setResolvedUrl(cached);
      setFromCache(true);
      setFailed(false);
      return;
    }

    setResolvedUrl(null);
    setFromCache(false);
    setFailed(false);
    setNatSize(null);

    const localAbort = new AbortController();
    const forwardAbort = () => localAbort.abort();
    if (abortSignal) {
      if (abortSignal.aborted) {
        localAbort.abort();
      } else {
        abortSignal.addEventListener("abort", forwardAbort, { once: true });
      }
    }

    let cancelled = false;
    requestImage(src, {
      priority: "high",
      signal: localAbort.signal,
      forceRetry: retrySeq > 0,
    })
      .then((objectUrl) => {
        if (!cancelled) {
          setResolvedUrl(objectUrl);
          setFailed(false);
        }
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        if (err instanceof DOMException && err.name === "AbortError") return;
        setFailed(true);
      });

    return () => {
      cancelled = true;
      localAbort.abort();
      if (abortSignal) {
        abortSignal.removeEventListener("abort", forwardAbort);
      }
    };
  }, [src, abortSignal, retrySeq]);

  const dpi = usePixelRatio();
  const snappedStyle = (() => {
    if (!integerScaleBox || !natSize) return undefined;
    const { maxW, maxH, maxScale = 2 } = integerScaleBox;
    const scale = snapScale(maxScale, Math.min(maxW / natSize.w, maxH / natSize.h), dpi);
    return { width: natSize.w * scale, height: "auto", maxWidth: "none" };
  })();

  if (failed) {
    return (
      <div className="flex flex-col items-center justify-center gap-1 text-center">
        <span className="text-[10.5px] text-muted">{fallbackText}</span>
        {allowRetry && (
          <button
            type="button"
            onClick={(e) => {
              e.stopPropagation();
              setRetrySeq((n) => n + 1);
            }}
            title="点击重新加载预览图"
            className="flex h-5 cursor-pointer items-center gap-1 rounded-full border border-line bg-surface px-2 text-[10px] text-secondary transition-colors hover:border-line-strong hover:text-foreground enabled:active:scale-[0.96]"
          >
            <RotateCw className="size-2.5 shrink-0" />
            <span>重试</span>
          </button>
        )}
      </div>
    );
  }

  return (
    <>
      {!resolvedUrl && (
        <div
          aria-hidden="true"
          className={cn(
            "rounded-[8px] bg-subtle/85 motion-safe:animate-pulse",
            skeletonClassName ?? "size-11",
          )}
        />
      )}
      {resolvedUrl && (
        <img
          src={resolvedUrl}
          alt={alt}
          decoding="async"
          draggable={false}
          onLoad={(e) => {
            const img = e.currentTarget;
            if (img.naturalWidth > 0 && img.naturalHeight > 0) {
              setNatSize((prev) =>
                prev &&
                prev.w === img.naturalWidth &&
                prev.h === img.naturalHeight
                  ? prev
                  : { w: img.naturalWidth, h: img.naturalHeight },
              );
            }
          }}
          style={snappedStyle}
          className={cn(
            "pixelated shrink-0 select-none",
            !snappedStyle && "h-auto w-auto",
            fromCache ? "opacity-100" : "yg-img-fade-in",
            imgClassName,
          )}
        />
      )}
    </>
  );
});
