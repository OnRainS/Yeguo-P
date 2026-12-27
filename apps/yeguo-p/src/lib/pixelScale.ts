import { useSyncExternalStore } from "react";

const ratio = () => window.devicePixelRatio || 1;
// WebView2 can change monitor density without resizing the logical viewport.
// One shared check covers the stage and all mounted catalog thumbnails.
const listeners = new Set<() => void>();
let timer: number | undefined;
let previous = ratio();

function checkDensity() {
  const next = ratio();
  if (next === previous) return;
  previous = next;
  listeners.forEach(update => update());
}

function subscribe(update: () => void) {
  listeners.add(update);
  if (listeners.size === 1) {
    previous = ratio();
    window.addEventListener("resize", checkDensity);
    timer = window.setInterval(checkDensity, 500);
  }
  return () => {
    listeners.delete(update);
    if (!listeners.size) {
      window.clearInterval(timer);
      window.removeEventListener("resize", checkDensity);
    }
  };
}

export function usePixelRatio() {
  return useSyncExternalStore(subscribe, ratio);
}

// Both axes use the same whole number of physical pixels per source pixel.
export function snapScale(request: number, fit: number, dpi: number) {
  const available = Math.floor(fit * dpi);
  if (available < 1) return fit;
  return Math.min(available, Math.max(1, Math.round(request * dpi))) / dpi;
}
