/**
 * Priority-scheduled, abortable, LRU-cached image loader for `yeguo://` thumbnails & set previews.
 * - Limits concurrent fetches to avoid saturating the Rust worker thread during rapid paging.
 * - Cancels stale page fetches immediately via AbortSignal when the user turns pages quickly.
 * - Deduplicates identical URL requests and pre-decodes images for zero-flicker paint.
 * - Supports low-priority adjacent-page prefetching.
 */

const MAX_CONCURRENT = 6;
const MAX_CACHE_ENTRIES = 640;

type Priority = "high" | "low";

interface QueueTask {
  url: string;
  priority: Priority;
  controller: AbortController;
  subscribers: Set<Subscriber>;
  started: boolean;
}

interface Subscriber {
  resolve: (objectUrl: string) => void;
  reject: (err: Error) => void;
  signal?: AbortSignal;
  onAbort?: () => void;
}

const lruCache = new Map<string, string>();
const activeTasks = new Map<string, QueueTask>();
const highQueue: QueueTask[] = [];
const lowQueue: QueueTask[] = [];
let inFlightCount = 0;

const metrics = {
  cacheHits: 0,
  networkLoads: 0,
  cancelled: 0,
  errors: 0,
};

export function getCachedImage(url: string): string | null {
  const hit = lruCache.get(url);
  if (!hit) return null;
  // Refresh LRU recency
  lruCache.delete(url);
  lruCache.set(url, hit);
  return hit;
}

function storeInCache(url: string, objectUrl: string) {
  const existing = lruCache.get(url);
  if (existing && existing !== objectUrl) {
    URL.revokeObjectURL(existing);
    lruCache.delete(url);
  }
  lruCache.set(url, objectUrl);
  while (lruCache.size > MAX_CACHE_ENTRIES) {
    const oldestKey = lruCache.keys().next().value;
    if (oldestKey === undefined) break;
    const oldUrl = lruCache.get(oldestKey);
    lruCache.delete(oldestKey);
    if (oldUrl) URL.revokeObjectURL(oldUrl);
  }
}

function removeFromQueues(task: QueueTask) {
  const hi = highQueue.indexOf(task);
  if (hi >= 0) highQueue.splice(hi, 1);
  const lo = lowQueue.indexOf(task);
  if (lo >= 0) lowQueue.splice(lo, 1);
}

function pumpQueue() {
  while (inFlightCount < MAX_CONCURRENT) {
    const next = highQueue.shift() ?? lowQueue.shift();
    if (!next) return;
    if (next.subscribers.size === 0 || next.controller.signal.aborted) {
      activeTasks.delete(next.url);
      continue;
    }
    startTask(next);
  }
}

function startTask(task: QueueTask) {
  task.started = true;
  inFlightCount += 1;

  fetch(task.url, { signal: task.controller.signal })
    .then(async (res) => {
      if (!res.ok) {
        throw new Error(`HTTP ${res.status}`);
      }
      const blob = await res.blob();
      if (task.controller.signal.aborted) {
        throw new DOMException("Aborted", "AbortError");
      }
      const objectUrl = URL.createObjectURL(blob);
      // Pre-decode off main paint path so the image appears in one clean frame.
      try {
        const img = new Image();
        img.decoding = "async";
        img.src = objectUrl;
        await img.decode();
      } catch {
        // Fallback: browser still renders the blob URL cleanly even if decode rejects.
      }
      if (task.controller.signal.aborted) {
        URL.revokeObjectURL(objectUrl);
        throw new DOMException("Aborted", "AbortError");
      }
      storeInCache(task.url, objectUrl);
      metrics.networkLoads += 1;

      activeTasks.delete(task.url);
      for (const sub of task.subscribers) {
        if (sub.signal && sub.onAbort) {
          sub.signal.removeEventListener("abort", sub.onAbort);
        }
        sub.resolve(objectUrl);
      }
      task.subscribers.clear();
    })
    .catch((err: unknown) => {
      activeTasks.delete(task.url);
      const isAbort =
        err instanceof DOMException && err.name === "AbortError";
      if (!isAbort) {
        metrics.errors += 1;
      }
      const errorObj =
        err instanceof Error ? err : new Error(String(err ?? "Load error"));
      for (const sub of task.subscribers) {
        if (sub.signal && sub.onAbort) {
          sub.signal.removeEventListener("abort", sub.onAbort);
        }
        sub.reject(errorObj);
      }
      task.subscribers.clear();
    })
    .finally(() => {
      inFlightCount = Math.max(0, inFlightCount - 1);
      pumpQueue();
    });
}

export function requestImage(
  url: string,
  options?: {
    priority?: Priority;
    signal?: AbortSignal;
    forceRetry?: boolean;
  },
): Promise<string> {
  const priority = options?.priority ?? "high";
  const signal = options?.signal;

  if (signal?.aborted) {
    return Promise.reject(new DOMException("Aborted", "AbortError"));
  }

  if (!options?.forceRetry) {
    const cached = getCachedImage(url);
    if (cached) {
      metrics.cacheHits += 1;
      return Promise.resolve(cached);
    }
  } else {
    const stale = lruCache.get(url);
    if (stale) {
      URL.revokeObjectURL(stale);
      lruCache.delete(url);
    }
  }

  return new Promise<string>((resolve, reject) => {
    let task = activeTasks.get(url);
    if (!task) {
      task = {
        url,
        priority,
        controller: new AbortController(),
        subscribers: new Set(),
        started: false,
      };
      activeTasks.set(url, task);
      if (priority === "high") {
        highQueue.push(task);
      } else {
        lowQueue.push(task);
      }
    } else if (priority === "high" && task.priority === "low" && !task.started) {
      // Promote pending low-priority prefetch task to high priority when card becomes visible.
      task.priority = "high";
      const idx = lowQueue.indexOf(task);
      if (idx >= 0) lowQueue.splice(idx, 1);
      highQueue.push(task);
    }

    const sub: Subscriber = { resolve, reject, signal };
    if (signal) {
      const onAbort = () => {
        if (!task) return;
        task.subscribers.delete(sub);
        signal.removeEventListener("abort", onAbort);
        reject(new DOMException("Aborted", "AbortError"));
        if (task.subscribers.size === 0) {
          metrics.cancelled += 1;
          removeFromQueues(task);
          task.controller.abort();
          activeTasks.delete(task.url);
        }
      };
      sub.onAbort = onAbort;
      signal.addEventListener("abort", onAbort, { once: true });
    }

    task.subscribers.add(sub);
    pumpQueue();
  });
}

export function prefetchImages(urls: string[], signal?: AbortSignal) {
  for (const url of urls) {
    if (signal?.aborted) return;
    if (lruCache.has(url) || activeTasks.has(url)) continue;
    void requestImage(url, { priority: "low", signal }).catch(() => {
      // Silent background prefetch
    });
  }
}

export function getImageLoaderMetrics() {
  return {
    ...metrics,
    cacheSize: lruCache.size,
    inFlight: inFlightCount,
    queuedHigh: highQueue.length,
    queuedLow: lowQueue.length,
  };
}
