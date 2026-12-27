import * as DialogPrimitive from "@radix-ui/react-dialog";
import { Sparkles, X } from "lucide-react";
import { CHANGELOG_RELEASES } from "@/lib/changelog";

interface ChangelogModalProps {
  open: boolean;
  justUpdated: boolean;
  onOpenChange: (open: boolean) => void;
}

export function ChangelogModal({
  open,
  justUpdated,
  onOpenChange,
}: ChangelogModalProps) {
  const latest = CHANGELOG_RELEASES[0];

  return (
    <DialogPrimitive.Root open={open} onOpenChange={onOpenChange}>
      <DialogPrimitive.Portal>
        <DialogPrimitive.Overlay className="fixed inset-0 z-50 bg-foreground/25 backdrop-blur-sm data-[state=open]:animate-in data-[state=closed]:animate-out" />
        <DialogPrimitive.Content
          aria-describedby={undefined}
          className="bento-card fixed top-1/2 left-1/2 z-50 flex max-h-[82vh] w-[min(560px,calc(100vw-32px))] -translate-x-1/2 -translate-y-1/2 flex-col overflow-hidden rounded-[24px] border border-line bg-surface shadow-[0_24px_64px_rgba(15,23,42,0.22)] focus:outline-none"
        >
          <div className="flex items-center justify-between gap-3 border-b border-line/70 px-5 py-4">
            <div className="flex items-center gap-2.5">
              <div className="flex size-8 items-center justify-center rounded-xl bg-accent-soft text-accent">
                <Sparkles className="size-4" strokeWidth={1.9} />
              </div>
              <div>
                <DialogPrimitive.Title className="text-[15.5px] font-semibold tracking-[-0.02em] text-foreground">
                  {justUpdated ? `已更新至 v${latest.version}` : "更新日志"}
                </DialogPrimitive.Title>
                <p className="text-[12px] text-muted">{latest.headline}</p>
              </div>
            </div>
            <DialogPrimitive.Close
              aria-label="关闭"
              className="flex size-8 cursor-pointer items-center justify-center rounded-xl text-secondary transition-colors hover:bg-subtle hover:text-foreground"
            >
              <X className="size-4" />
            </DialogPrimitive.Close>
          </div>

          <div
            className="min-h-0 flex-1 space-y-5 overflow-y-auto px-5 py-4"
            style={{ overscrollBehavior: "contain" }}
          >
            {CHANGELOG_RELEASES.map((rel, idx) => (
              <div
                key={rel.version}
                className={idx > 0 ? "border-t border-line/70 pt-4" : ""}
              >
                <div className="mb-3 flex items-center justify-between">
                  <div className="flex items-center gap-2">
                    <span className="rounded-lg bg-accent-soft px-2 py-0.5 font-mono text-[12px] font-semibold text-accent">
                      v{rel.version}
                    </span>
                    {idx === 0 && (
                      <span className="rounded-md bg-subtle px-1.5 py-0.5 text-[10.5px] font-medium text-secondary">
                        当前版本
                      </span>
                    )}
                  </div>
                  <span className="font-mono text-[11.5px] text-muted">
                    {rel.date}
                  </span>
                </div>

                <div className="space-y-3">
                  {rel.sections.map((sec) => (
                    <div
                      key={sec.title}
                      className="rounded-2xl bg-subtle/50 px-3.5 py-3"
                    >
                      <div className="mb-1.5 text-[12.5px] font-semibold text-foreground">
                        {sec.title}
                      </div>
                      <ul className="space-y-1.5 text-[12.5px] leading-relaxed text-secondary">
                        {sec.items.map((item) => (
                          <li key={item} className="flex items-start gap-2">
                            <span className="mt-[7px] size-1.5 shrink-0 rounded-full bg-accent/70" />
                            <span>{item}</span>
                          </li>
                        ))}
                      </ul>
                    </div>
                  ))}
                </div>
              </div>
            ))}
          </div>

          <div className="flex items-center justify-end border-t border-line/70 px-5 py-3">
            <button
              type="button"
              onClick={() => onOpenChange(false)}
              className="h-8.5 cursor-pointer rounded-xl bg-accent px-5 text-[12.5px] font-medium text-accent-fg transition-opacity hover:opacity-92 active:scale-[0.97]"
            >
              {justUpdated ? "开始使用" : "关闭"}
            </button>
          </div>
        </DialogPrimitive.Content>
      </DialogPrimitive.Portal>
    </DialogPrimitive.Root>
  );
}
