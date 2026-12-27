import { useState } from "react";
import {
  BookmarkCheck,
  Copy,
  Download,
  Pencil,
  Trash2,
  Upload,
} from "lucide-react";
import { wardrobeThumbUrl } from "@/lib/api";
import { cn } from "@/lib/cn";
import { ProgressiveCardImage } from "@/components/ProgressiveCardImage";
import type { NavTab, WardrobeEntryDto } from "@/lib/types";

interface WardrobeViewProps {
  entries: WardrobeEntryDto[];
  enabledPlugins: Record<NavTab, boolean>;
  diyCount: number;
  onSelectTab: (tab: NavTab) => void;
  onApply: (id: string) => void;
  onRename: (id: string, name: string) => Promise<void>;
  onDelete: (id: string, name: string) => Promise<void>;
  onExportJson: () => Promise<void>;
  onImportJson: (json: string) => Promise<void>;
  onCopyCode: (code: string) => void;
}

export function WardrobeView({
  entries,
  onSelectTab,
  onApply,
  onRename,
  onDelete,
  onExportJson,
  onImportJson,
  onCopyCode,
}: WardrobeViewProps) {
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [renameText, setRenameText] = useState("");
  const [importOpen, setImportOpen] = useState(false);
  const [importJson, setImportJson] = useState("");
  const [busy, setBusy] = useState(false);

  const commitRename = async (id: string) => {
    const trimmed = renameText.trim();
    if (!trimmed) return;
    await onRename(id, trimmed);
    setRenamingId(null);
    setRenameText("");
  };

  const handleImportSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!importJson.trim() || busy) return;
    setBusy(true);
    try {
      await onImportJson(importJson);
      setImportJson("");
      setImportOpen(false);
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="bento-card flex h-full min-w-0 flex-1 flex-col overflow-hidden rounded-[24px] px-4 pt-3.5 pb-3.5 min-[1180px]:px-5 min-[1180px]:pt-4">
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-2 pb-3.5">
        <div className="flex items-center gap-3">
          <div className="flex h-8.5 items-center gap-0.5 rounded-[11px] bg-subtle p-0.5">
            <button
              type="button"
              onClick={() => onSelectTab("wardrobe")}
              className="flex h-full cursor-pointer items-center gap-1.5 rounded-[9px] bg-surface px-3 text-[12px] font-semibold text-foreground shadow-[0_1px_3px_rgba(15,23,42,0.08)]"
            >
              <span>我的衣柜</span>
              <span className="text-[10.5px] tabular-nums text-muted">
                {entries.length}
              </span>
            </button>
          </div>
        </div>

        <div className="flex items-center gap-1.5">
          <button
            type="button"
            onClick={() => setImportOpen((v) => !v)}
            className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-xl bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 active:scale-[0.96]"
          >
            <Upload className="size-3.5" />
            <span>批量导入 JSON</span>
          </button>
          <button
            type="button"
            onClick={() => void onExportJson()}
            disabled={entries.length === 0}
            className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-xl bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 disabled:opacity-40 active:scale-[0.96]"
          >
            <Download className="size-3.5" />
            <span>复制导出</span>
          </button>
        </div>
      </header>

      <div
        className="min-h-0 flex-1 space-y-4 overflow-y-auto pr-0.5"
        style={{ overscrollBehavior: "contain" }}
      >
        {importOpen && (
          <form
            onSubmit={handleImportSubmit}
            className="rounded-[18px] border border-line bg-subtle/40 p-4"
          >
            <div className="mb-2 text-[13px] font-semibold text-foreground">
              批量导入衣柜 JSON（兼容原版 YeGuo.Wardrobe 格式）
            </div>
            <textarea
              rows={5}
              value={importJson}
              onChange={(e) => setImportJson(e.target.value)}
              placeholder='{"Format":"YeGuo.Wardrobe","Version":1,"Outfits":[...]}'
              className="w-full resize-y rounded-[14px] border border-line bg-surface/90 p-3 font-mono text-[11.5px] text-foreground focus:border-accent focus:outline-none"
            />
            <div className="mt-2.5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setImportOpen(false)}
                className="h-8 cursor-pointer rounded-full px-3 text-[12px] text-secondary hover:bg-subtle"
              >
                取消
              </button>
              <button
                type="submit"
                disabled={!importJson.trim() || busy}
                className="h-8 cursor-pointer rounded-full bg-accent px-4 text-[12px] font-medium text-accent-fg disabled:opacity-45"
              >
                {busy ? "导入中…" : "开始导入"}
              </button>
            </div>
          </form>
        )}

        {entries.length === 0 ? (
          <div className="flex h-full min-h-[280px] flex-col items-center justify-center gap-3 text-center">
            <div className="flex size-12 items-center justify-center rounded-full bg-subtle text-muted">
              <BookmarkCheck className="size-5" strokeWidth={1.6} />
            </div>
            <div className="space-y-1">
              <p className="text-[14px] font-semibold text-foreground">
                衣柜还是空的
              </p>
              <p className="max-w-[300px] text-[12.5px] text-secondary">
                在右侧舞台搭配好造型后，点击「保存搭配」即可永久收藏到这里。
              </p>
            </div>
          </div>
        ) : (
          <div className="grid grid-cols-[repeat(auto-fill,minmax(168px,1fr))] gap-3">
            {entries.map((entry) => (
              <div
                key={entry.id}
                role="button"
                tabIndex={0}
                onClick={() => onApply(entry.id)}
                onKeyDown={(e) => {
                  if (e.key === "Enter" || e.key === " ") {
                    e.preventDefault();
                    onApply(entry.id);
                  }
                }}
                className={cn(
                  "group flex cursor-pointer flex-col rounded-[18px] bg-subtle/55 p-2.5 transition-colors duration-150 hover:bg-subtle/75 active:scale-[0.98]",
                )}
              >
                <div className="flex h-[156px] items-center justify-center overflow-hidden rounded-[12px]">
                  <ProgressiveCardImage
                    src={wardrobeThumbUrl(entry.id)}
                    alt={entry.name}
                    fallbackText="预览失败"
                    integerScaleBox={{ maxW: 112, maxH: 156, maxScale: 1 }}
                    imgClassName="transition-transform duration-150 ease-out group-hover:-translate-y-0.5"
                    skeletonClassName="h-[92px] w-[52px] rounded-[10px]"
                  />
                </div>
                <div className="mt-2 px-0.5">
                  {renamingId === entry.id ? (
                    <div
                      className="flex items-center gap-1"
                      onClick={(e) => e.stopPropagation()}
                    >
                      <input
                        autoFocus
                        type="text"
                        value={renameText}
                        onChange={(e) => setRenameText(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === "Enter") void commitRename(entry.id);
                          if (e.key === "Escape") setRenamingId(null);
                        }}
                        className="h-7 min-w-0 flex-1 rounded-full border border-accent bg-surface px-2.5 text-[12px] text-foreground focus:outline-none"
                      />
                      <button
                        type="button"
                        onClick={() => void commitRename(entry.id)}
                        className="h-7 shrink-0 cursor-pointer rounded-full bg-accent px-2.5 text-[11px] font-medium text-accent-fg"
                      >
                        存
                      </button>
                    </div>
                  ) : (
                    <div className="flex items-center justify-between gap-1">
                      <div
                        className="min-w-0 flex-1 truncate text-[12.5px] font-medium text-foreground"
                        title={entry.name}
                      >
                        {entry.name}
                      </div>
                      <div
                        className="flex shrink-0 items-center gap-0.5 opacity-60 transition-opacity group-hover:opacity-100"
                        onClick={(e) => e.stopPropagation()}
                      >
                        {entry.shareCode && (
                          <button
                            type="button"
                            onClick={() => onCopyCode(entry.shareCode!)}
                            title="复制分享码"
                            className="flex size-6 cursor-pointer items-center justify-center rounded-full text-secondary hover:bg-surface hover:text-foreground"
                          >
                            <Copy className="size-3.5" />
                          </button>
                        )}
                        <button
                          type="button"
                          onClick={() => {
                            setRenamingId(entry.id);
                            setRenameText(entry.name);
                          }}
                          title="重命名"
                          className="flex size-6 cursor-pointer items-center justify-center rounded-full text-secondary hover:bg-surface hover:text-foreground"
                        >
                          <Pencil className="size-3.5" />
                        </button>
                        <button
                          type="button"
                          onClick={() => void onDelete(entry.id, entry.name)}
                          title="删除"
                          className="flex size-6 cursor-pointer items-center justify-center rounded-full text-secondary hover:bg-surface hover:text-red-500"
                        >
                          <Trash2 className="size-3.5" />
                        </button>
                      </div>
                    </div>
                  )}
                </div>
              </div>
            ))}
          </div>
        )}
      </div>
    </section>
  );
}
