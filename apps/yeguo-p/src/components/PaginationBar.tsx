import { useEffect, useMemo, useState } from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { cn } from "@/lib/cn";

interface PaginationBarProps {
  page: number;
  totalPages: number;
  pageInput: string;
  onPageInputChange: (v: string) => void;
  onGoToPage: (next: number) => void;
  hint?: string;
  rangeText?: string;
  keyboardActive?: boolean;
}

type PageToken = number | "ellipsis-left" | "ellipsis-right";

function buildPageTokens(page: number, total: number): PageToken[] {
  if (total <= 7) {
    return Array.from({ length: total }, (_, i) => i + 1);
  }
  const out: PageToken[] = [1];
  if (page <= 4) {
    out.push(2, 3, 4, 5, "ellipsis-right", total);
  } else if (page >= total - 3) {
    out.push(
      "ellipsis-left",
      total - 4,
      total - 3,
      total - 2,
      total - 1,
      total,
    );
  } else {
    out.push(
      "ellipsis-left",
      page - 1,
      page,
      page + 1,
      "ellipsis-right",
      total,
    );
  }
  return out;
}

export function PaginationBar({
  page,
  totalPages,
  pageInput,
  onPageInputChange,
  onGoToPage,
  rangeText,
  keyboardActive = false,
}: PaginationBarProps) {
  const [jumping, setJumping] = useState(false);

  useEffect(() => {
    if (!keyboardActive) return;
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      const inInput =
        target?.tagName === "INPUT" ||
        target?.tagName === "TEXTAREA" ||
        target?.tagName === "SELECT" ||
        target?.isContentEditable;
      if (inInput || e.ctrlKey || e.metaKey || e.altKey) return;
      if (e.key === "ArrowLeft" && page > 1) {
        e.preventDefault();
        onGoToPage(page - 1);
      } else if (e.key === "ArrowRight" && page < totalPages) {
        e.preventDefault();
        onGoToPage(page + 1);
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [keyboardActive, page, totalPages, onGoToPage]);

  const tokens = useMemo(
    () => buildPageTokens(page, totalPages),
    [page, totalPages],
  );

  const commitJump = () => {
    const parsed = Number.parseInt(pageInput.trim(), 10);
    if (!Number.isNaN(parsed)) {
      onGoToPage(parsed);
    } else {
      onPageInputChange(String(page));
    }
    setJumping(false);
  };

  return (
    <footer className="@container mt-1.5 flex shrink-0 items-center justify-between gap-2 pt-2 select-none">
      {/* Left spacer to keep page numbers centered cleanly on wide layouts */}
      <div className="hidden min-w-[76px] @[520px]:block" />

      {/* Reference-style numbered pagination: <  [1]  2  3  4  5  ...  730  > */}
      <nav
        aria-label="分页导航"
        className="mx-auto flex shrink-0 items-center gap-1 @[520px]:mx-0"
      >
        <button
          type="button"
          onClick={() => onGoToPage(page - 1)}
          disabled={page <= 1}
          aria-label="上一页"
          className="flex size-7.5 shrink-0 cursor-pointer items-center justify-center rounded-full border border-line bg-surface text-secondary transition-colors duration-150 hover:border-line-strong hover:bg-subtle hover:text-foreground disabled:cursor-not-allowed disabled:opacity-35 enabled:active:scale-[0.94]"
        >
          <ChevronLeft className="size-3.5" />
        </button>

        {jumping ? (
          <div className="flex items-center gap-1 px-1">
            <input
              autoFocus
              type="text"
              inputMode="numeric"
              value={pageInput}
              onChange={(e) => onPageInputChange(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter") commitJump();
                if (e.key === "Escape") {
                  onPageInputChange(String(page));
                  setJumping(false);
                }
              }}
              onBlur={commitJump}
              aria-label="跳转页码"
              className="h-7 w-14 rounded-full border border-accent bg-surface text-center text-[12px] font-medium tabular-nums text-foreground focus:outline-none"
            />
            <span className="text-[11.5px] tabular-nums text-muted">
              / {totalPages}
            </span>
          </div>
        ) : (
          <div className="flex items-center gap-0.5 px-0.5">
            {tokens.map((tok) => {
              if (typeof tok !== "number") {
                return (
                  <button
                    key={tok}
                    type="button"
                    onClick={() => setJumping(true)}
                    title="点击输入页码快速跳转"
                    className="flex h-7 min-w-[26px] cursor-pointer items-center justify-center rounded-full px-1 text-[12px] text-muted transition-colors hover:bg-subtle hover:text-foreground"
                  >
                    …
                  </button>
                );
              }
              const isCurrent = tok === page;
              return (
                <button
                  key={tok}
                  type="button"
                  aria-current={isCurrent ? "page" : undefined}
                  onClick={() => {
                    if (isCurrent) {
                      setJumping(true);
                    } else {
                      onGoToPage(tok);
                    }
                  }}
                  title={isCurrent ? "点击输入页码快速跳转" : `第 ${tok} 页`}
                  className={cn(
                    "flex h-7 min-w-[28px] cursor-pointer items-center justify-center rounded-full px-2 text-[12px] tabular-nums transition-colors duration-150 active:scale-[0.94]",
                    isCurrent
                      ? "bg-accent font-semibold text-accent-fg shadow-[0_2px_8px_rgba(15,23,42,0.16)]"
                      : "font-medium text-secondary hover:bg-subtle hover:text-foreground",
                  )}
                >
                  {tok}
                </button>
              );
            })}
          </div>
        )}

        <button
          type="button"
          onClick={() => onGoToPage(page + 1)}
          disabled={page >= totalPages}
          aria-label="下一页"
          className="flex size-7.5 shrink-0 cursor-pointer items-center justify-center rounded-full border border-line bg-surface text-secondary transition-colors duration-150 hover:border-line-strong hover:bg-subtle hover:text-foreground disabled:cursor-not-allowed disabled:opacity-35 enabled:active:scale-[0.94]"
        >
          <ChevronRight className="size-3.5" />
        </button>

        {/* Keep a hidden input synced for keyboard/test parity */}
        <input
          type="hidden"
          aria-label="当前页码"
          value={String(page)}
          readOnly
        />
      </nav>

      <span className="hidden shrink-0 text-[11.5px] tabular-nums whitespace-nowrap text-muted @[430px]:inline">
        {rangeText}
      </span>
    </footer>
  );
}
