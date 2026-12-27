import { useCallback, useEffect, useRef, useState } from "react";
import {
  ExternalLink,
  FileCode2,
  FolderOpen,
  Image as ImageIcon,
  Paintbrush,
  Plus,
  X,
} from "lucide-react";
import { PixelCanvas } from "@/components/PixelCanvas";
import { YgSelect } from "@/components/ui/Primitives";
import {
  api,
  isTauriRuntime,
  projectPreviewUrl,
  templatePreviewUrl,
} from "@/lib/api";
import { cn } from "@/lib/cn";
import {
  PART_LABELS,
  PART_TABS,
  sexLabel,
  type AppSnapshotDto,
  type DecodedAseTemplateDto,
  type GarmentDto,
  type OfficialTemplateDto,
  type StudioProjectDto,
} from "@/lib/types";

interface StudioViewProps {
  active: boolean;
  projectsDir: string | undefined;
  pendingGarment: {
    garment: GarmentDto;
    mode: "static" | "animated";
  } | null;
  onConsumePendingGarment: () => void;
  pendingTemplate?: {
    title: string;
    part: string;
    sex: number;
    template: DecodedAseTemplateDto;
  } | null;
  onConsumePendingTemplate?: () => void;
  onSnapshotChange: (snap: AppSnapshotDto) => void;
  onToast: (msg: string, action?: { label: string; onClick: () => void }) => void;
}

interface StudioDoc {
  id: string;
  /** Deduplication key (e.g. template:<mode>:<filename>, project:<path>, garment:<id>) */
  sourceKey?: string;
  title: string;
  part?: string;
  sex?: number;
  templateMode?: "static" | "animated";
  projectDir?: string;
  initialTemplate?: DecodedAseTemplateDto | null;
}

function makeBlankDoc(index: number): StudioDoc {
  return {
    id: `doc-blank-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
    title: index <= 1 ? "空白画布" : `空白画布 ${index}`,
    initialTemplate: null,
  };
}

export function StudioView({
  active,
  projectsDir,
  pendingGarment,
  onConsumePendingGarment,
  pendingTemplate,
  onConsumePendingTemplate,
  onSnapshotChange,
  onToast,
}: StudioViewProps) {
  const [mode, setMode] = useState<"canvas" | "templates" | "projects">(
    "canvas",
  );
  const [templateMode, setTemplateMode] = useState<"static" | "animated">(
    "static",
  );
  const [projects, setProjects] = useState<StudioProjectDto[]>([]);
  const [templates, setTemplates] = useState<OfficialTemplateDto[]>([]);
  const [previewRev, setPreviewRev] = useState(0);

  const blankSeqRef = useRef(1);
  const [docs, setDocs] = useState<StudioDoc[]>(() => [makeBlankDoc(1)]);
  const [activeDocId, setActiveDocId] = useState<string>(() => docs[0].id);

  const [name, setName] = useState("");
  const [part, setPart] = useState("cset");
  const [sex, setSex] = useState(2);
  const [creating, setCreating] = useState(false);

  const activeDoc = docs.find((d) => d.id === activeDocId) ?? docs[0];

  const openOrFocusDoc = useCallback(
    (doc: Omit<StudioDoc, "id">) => {
      setDocs((prev) => {
        if (doc.sourceKey) {
          const existing = prev.find((d) => d.sourceKey === doc.sourceKey);
          if (existing) {
            setActiveDocId(existing.id);
            return prev;
          }
        }
        const created: StudioDoc = {
          ...doc,
          id: `doc-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
        };
        // Replace an untouched single initial blank doc cleanly if only 1 blank tab exists?
        // Keep all open docs so users never lose prior tabs!
        setActiveDocId(created.id);
        return [...prev, created];
      });
      setMode("canvas");
    },
    [],
  );

  const closeDoc = (id: string) => {
    setDocs((prev) => {
      if (prev.length <= 1) {
        blankSeqRef.current += 1;
        const fresh = makeBlankDoc(1);
        setActiveDocId(fresh.id);
        return [fresh];
      }
      const idx = prev.findIndex((d) => d.id === id);
      const next = prev.filter((d) => d.id !== id);
      if (activeDocId === id) {
        const fallback = next[Math.min(idx, next.length - 1)] ?? next[0];
        setActiveDocId(fallback.id);
      }
      return next;
    });
  };

  const addBlankDoc = () => {
    blankSeqRef.current += 1;
    const fresh = makeBlankDoc(blankSeqRef.current);
    setDocs((prev) => [...prev, fresh]);
    setActiveDocId(fresh.id);
    setMode("canvas");
  };

  const loadData = useCallback(async () => {
    if (!isTauriRuntime()) return;
    try {
      const [projs, tpls] = await Promise.all([
        api.listStudioProjects(),
        api.listOfficialTemplates(),
      ]);
      setProjects(projs);
      setTemplates(tpls);
    } catch (e) {
      onToast(`加载工坊数据失败：${String(e)}`);
    }
  }, [onToast]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  useEffect(() => {
    if (!pendingGarment || !isTauriRuntime()) return;
    setMode("canvas");
    const { garment: target, mode: importMode } = pendingGarment;
    api
      .importGarmentToStudio(target.id, importMode)
      .then((decoded) => {
        const modeLabel = importMode === "animated" ? "动画" : "静态";
        openOrFocusDoc({
          sourceKey: `garment:${importMode}:${target.id}`,
          title: `${target.name} · ${modeLabel}`,
          part: target.part,
          sex: target.sex,
          templateMode: importMode,
          initialTemplate: decoded,
        });
        const layerCount = decoded.frames[0]?.layers.length ?? 0;
        const frameCount = decoded.frames.length;
        onToast(
          importMode === "static"
            ? `已按静态首帧导入「${target.name}」（${layerCount} 层）`
            : `已按完整动画导入「${target.name}」（${frameCount} 帧 / ${layerCount} 层）`,
        );
      })
      .catch((e) => onToast(`导入到画布失败：${String(e)}`))
      .finally(() => onConsumePendingGarment());
  }, [pendingGarment, onConsumePendingGarment, openOrFocusDoc, onToast]);

  useEffect(() => {
    if (!pendingTemplate) return;
    openOrFocusDoc({
      title: pendingTemplate.title,
      part: pendingTemplate.part,
      sex: pendingTemplate.sex,
      initialTemplate: pendingTemplate.template,
    });
    onConsumePendingTemplate?.();
  }, [pendingTemplate, onConsumePendingTemplate, openOrFocusDoc]);

  const handleLoadTemplate = async (
    tpl: OfficialTemplateDto,
    tplMode: "static" | "animated" = templateMode,
  ) => {
    const key = `template:${tplMode}:${tpl.filename}`;
    const existing = docs.find((d) => d.sourceKey === key);
    if (existing) {
      setActiveDocId(existing.id);
      setMode("canvas");
      return;
    }
    try {
      const decoded = await api.loadOfficialTemplate(tpl.filename, tplMode);
      const modeLabel = tplMode === "animated" ? "动画" : "静态";
      openOrFocusDoc({
        sourceKey: key,
        title: `${tpl.label} · ${modeLabel}`,
        part: tpl.part,
        sex: tpl.sex,
        templateMode: tplMode,
        initialTemplate: { ...decoded, name: tpl.label },
      });
    } catch (e) {
      onToast(`加载模板失败：${String(e)}`);
    }
  };

  const handleOpenProjectInCanvas = async (proj: StudioProjectDto) => {
    const existing = docs.find((d) => d.sourceKey === `project:${proj.path}`);
    if (existing) {
      setActiveDocId(existing.id);
      setMode("canvas");
      return;
    }
    try {
      const decoded = await api.loadStudioProject(proj.path);
      openOrFocusDoc({
        sourceKey: `project:${proj.path}`,
        title: proj.name,
        part: proj.part,
        sex: proj.sex,
        projectDir: proj.path,
        initialTemplate: { ...decoded, name: proj.name },
      });
    } catch (e) {
      onToast(`打开工程失败：${String(e)}`);
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim() || creating) return;
    setCreating(true);
    try {
      const created = await api.createStudioProject(name.trim(), part, sex);
      setName("");
      await loadData();
      await handleOpenProjectInCanvas(created);
      onToast(`已创建工程「${created.name}」`);
    } catch (err) {
      onToast(String(err));
    } finally {
      setCreating(false);
    }
  };

  const handleOpenEditor = async (path: string) => {
    try {
      const msg = await api.openExternalEditor(path);
      onToast(msg);
    } catch (err) {
      onToast(String(err));
    }
  };

  return (
    <section className="bento-card flex h-full min-w-0 flex-1 flex-col overflow-hidden rounded-[24px] px-4 pt-3.5 pb-3.5 min-[1180px]:px-5 min-[1180px]:pt-4">
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-2 pb-2.5">
        <div className="flex items-center gap-2.5">
          <div className="flex h-8.5 items-center gap-0.5 rounded-[11px] bg-subtle p-0.5">
            <button
              type="button"
              onClick={() => setMode("canvas")}
              className={cn(
                "flex h-full cursor-pointer items-center gap-1.5 rounded-[9px] px-3 text-[12px] transition-colors",
                mode === "canvas"
                  ? "bg-accent font-medium text-accent-fg"
                  : "font-medium text-secondary hover:text-foreground",
              )}
            >
              <Paintbrush className="size-3.5" />
              <span>跨端画布</span>
            </button>
            <button
              type="button"
              onClick={() => setMode("templates")}
              className={cn(
                "flex h-full cursor-pointer items-center gap-1.5 rounded-[9px] px-3 text-[12px] transition-colors",
                mode === "templates"
                  ? "bg-accent font-medium text-accent-fg"
                  : "font-medium text-secondary hover:text-foreground",
              )}
            >
              <FileCode2 className="size-3.5" />
              <span>官方模板 ({templates.length})</span>
            </button>
            <button
              type="button"
              onClick={() => setMode("projects")}
              className={cn(
                "flex h-full cursor-pointer items-center gap-1.5 rounded-[9px] px-3 text-[12px] transition-colors",
                mode === "projects"
                  ? "bg-accent font-medium text-accent-fg"
                  : "font-medium text-secondary hover:text-foreground",
              )}
            >
              <FolderOpen className="size-3.5" />
              <span>工程 ({projects.length})</span>
            </button>
          </div>
        </div>

        <div className="flex items-center gap-1.5">
          {activeDoc?.projectDir && (
            <button
              type="button"
              onClick={() => void handleOpenEditor(activeDoc.projectDir!)}
              className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-xl bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 active:scale-[0.96]"
            >
              <ExternalLink className="size-3.5" />
              <span>外部 LibreSprite</span>
            </button>
          )}
          {projectsDir && (
            <button
              type="button"
              onClick={() => void api.openFolder(projectsDir)}
              className="flex h-8.5 cursor-pointer items-center gap-1.5 rounded-xl bg-subtle px-3 text-[12px] font-medium text-foreground transition-colors hover:bg-subtle/80 active:scale-[0.96]"
            >
              <FolderOpen className="size-3.5" />
              <span>工程目录</span>
            </button>
          )}
        </div>
      </header>

      {/* Multi-document tab bar (visible in canvas mode) */}
      {mode === "canvas" && (
        <div className="scrollbar-none mb-2 flex shrink-0 items-center gap-1 overflow-x-auto select-none">
          {docs.map((doc) => {
            const isCurrent = doc.id === activeDoc.id;
            return (
              <div
                key={doc.id}
                onClick={() => setActiveDocId(doc.id)}
                role="tab"
                aria-selected={isCurrent}
                className={cn(
                  "group flex h-8 max-w-[180px] shrink-0 cursor-pointer items-center gap-1.5 rounded-xl px-2.5 text-[12px] transition-colors",
                  isCurrent
                    ? "bg-accent-soft font-semibold text-accent"
                    : "bg-subtle/60 font-medium text-secondary hover:bg-subtle hover:text-foreground",
                )}
              >
                <span className="truncate">{doc.title}</span>
                <button
                  type="button"
                  onClick={(e) => {
                    e.stopPropagation();
                    closeDoc(doc.id);
                  }}
                  aria-label={`关闭 ${doc.title}`}
                  className={cn(
                    "flex size-4.5 shrink-0 cursor-pointer items-center justify-center rounded-md transition-colors",
                    isCurrent
                      ? "text-accent/70 hover:bg-accent/15 hover:text-accent"
                      : "text-muted opacity-60 group-hover:opacity-100 hover:bg-surface hover:text-foreground",
                  )}
                >
                  <X className="size-3" />
                </button>
              </div>
            );
          })}
          <button
            type="button"
            onClick={addBlankDoc}
            title="新建空白画布标签页"
            aria-label="新建空白画布"
            className="flex size-8 shrink-0 cursor-pointer items-center justify-center rounded-xl bg-subtle/60 text-secondary transition-colors hover:bg-subtle hover:text-foreground active:scale-[0.95]"
          >
            <Plus className="size-3.5" />
          </button>
        </div>
      )}

      {/* Keep all open PixelCanvas tabs mounted so switching files never loses work */}
      {docs.map((doc) => {
        const visible = mode === "canvas" && doc.id === activeDoc.id;
        return (
          <div
            key={doc.id}
            className={visible ? "flex min-h-0 flex-1 flex-col" : "hidden"}
          >
            <PixelCanvas
              active={active && visible}
              projectDir={doc.projectDir}
              projectName={doc.title}
              defaultPart={doc.part}
              defaultSex={doc.sex}
              defaultActionPoses={doc.templateMode === "animated"}
              loadedTemplate={doc.initialTemplate}
              onSaved={() => {
                setPreviewRev((n) => n + 1);
                void loadData();
              }}
              onSnapshotChange={onSnapshotChange}
              onToast={onToast}
            />
          </div>
        );
      })}

      {mode === "templates" && (
        <div
          className="min-h-0 flex-1 overflow-y-auto pr-0.5"
          style={{ overscrollBehavior: "contain" }}
        >
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <div className="inline-flex rounded-xl bg-subtle/75 p-1">
              <button
                type="button"
                onClick={() => setTemplateMode("static")}
                className={cn(
                  "cursor-pointer rounded-lg px-3 py-1.5 text-[12.5px] font-medium transition-colors",
                  templateMode === "static"
                    ? "bg-surface text-foreground shadow-xs"
                    : "text-secondary hover:text-foreground",
                )}
              >
                静态模板
              </button>
              <button
                type="button"
                onClick={() => setTemplateMode("animated")}
                className={cn(
                  "cursor-pointer rounded-lg px-3 py-1.5 text-[12.5px] font-medium transition-colors",
                  templateMode === "animated"
                    ? "bg-surface text-foreground shadow-xs"
                    : "text-secondary hover:text-foreground",
                )}
              >
                动画模板
              </button>
            </div>
            <span className="text-[12px] text-muted">
              {templateMode === "static"
                ? "极简首帧：仅保留底模与必要绘制层，大/小人物直接可穿"
                : "完整动作：保留下摆/分肢层与游戏动作帧，适合导出游戏包"}
            </span>
          </div>

          {templates.length === 0 ? (
            <div className="flex h-full min-h-[240px] flex-col items-center justify-center gap-2 text-center text-[12.5px] text-muted">
              <p>未检测到 PicaTemplate 模板目录</p>
              <p>请确认资源目录下存在 PicaTemplate 模板文件</p>
            </div>
          ) : (
            <div className="grid grid-cols-[repeat(auto-fill,minmax(148px,1fr))] gap-3">
              {templates.map((tpl) => {
                const staticLayersHint =
                  tpl.part === "hair"
                    ? "前发+后发 · 小人正/背"
                    : tpl.part === "wing"
                      ? "前景+背景 · 小人正/背"
                      : "大人物 · 小人正/背";
                const animatedHint = ["clot", "coat", "cset", "pant"].includes(
                  tpl.part,
                )
                  ? "含动作帧与分肢层"
                  : "完整原始图层";
                return (
                  <button
                    key={tpl.filename}
                    type="button"
                    onClick={() => void handleLoadTemplate(tpl, templateMode)}
                    className="group flex cursor-pointer flex-col items-center rounded-[16px] bg-subtle/55 p-3 text-center transition-colors hover:bg-subtle active:scale-[0.98]"
                  >
                    <div className="flex h-[108px] w-full items-center justify-center overflow-hidden rounded-[12px] bg-surface/75 p-2">
                      <TemplatePreviewThumb
                        src={templatePreviewUrl(tpl.filename)}
                        alt={tpl.label}
                      />
                    </div>
                    <span className="mt-2.5 w-full truncate text-[13px] font-semibold tracking-tight text-foreground">
                      {tpl.label}
                    </span>
                    <span className="mt-0.5 w-full truncate text-[11px] text-muted">
                      {templateMode === "static"
                        ? staticLayersHint
                        : animatedHint}
                    </span>
                  </button>
                );
              })}
            </div>
          )}
        </div>
      )}

      {mode === "projects" && (
        <div
          className="min-h-0 flex-1 space-y-4 overflow-y-auto pr-0.5"
          style={{ overscrollBehavior: "contain" }}
        >
          <form
            onSubmit={handleCreate}
            className="rounded-[20px] border border-line bg-subtle/35 p-4"
          >
            <div className="mb-3 flex items-center gap-2">
              <Plus className="size-4 text-foreground" />
              <h2 className="text-[14px] font-semibold tracking-tight text-foreground">
                新建服装创作工程
              </h2>
            </div>
            <div className="flex flex-wrap items-center gap-2">
              <input
                type="text"
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="输入工程名称，例如：星夜礼服"
                className="h-9 min-w-[200px] flex-1 rounded-xl border border-line bg-surface/90 px-3.5 text-[13px] text-foreground placeholder:text-muted focus:border-accent focus:outline-none"
              />
              <YgSelect
                value={part}
                onValueChange={setPart}
                ariaLabel="选择工程部位"
                options={PART_TABS.filter((p) => p.id !== "all").map((p) => ({
                  value: p.id,
                  label: p.label,
                }))}
                className="h-9"
              />
              <YgSelect
                value={String(sex)}
                onValueChange={(v) => setSex(Number(v))}
                ariaLabel="选择性别"
                options={[
                  { value: "2", label: "女装" },
                  { value: "1", label: "男装" },
                  { value: "0", label: "通用" },
                ]}
                className="h-9"
              />
              <button
                type="submit"
                disabled={!name.trim() || creating}
                className="h-9 cursor-pointer rounded-xl bg-accent px-4.5 text-[12.5px] font-medium text-accent-fg disabled:opacity-45 active:scale-[0.97]"
              >
                {creating ? "创建中…" : "新建并绘画"}
              </button>
            </div>
          </form>

          <div className="rounded-[20px] bg-subtle/45 p-4">
            <h2 className="mb-3 text-[13.5px] font-semibold text-foreground">
              本地创作工程（{projects.length}）
            </h2>
            {projects.length === 0 ? (
              <div className="rounded-[14px] bg-surface/65 py-8 text-center text-[12.5px] text-muted">
                还没有创作工程，可以直接在「跨端画布」或「官方模板」开始绘制
              </div>
            ) : (
              <div className="space-y-2">
                {projects.map((proj) => (
                  <div
                    key={proj.path}
                    className="flex items-center justify-between gap-3 rounded-[14px] bg-surface px-3 py-2.5"
                  >
                    <div className="flex min-w-0 flex-1 items-center gap-3">
                      <div className="flex size-12 shrink-0 items-center justify-center overflow-hidden rounded-[10px] bg-subtle/70">
                        <ProjectPreviewThumb
                          src={projectPreviewUrl(proj.path, previewRev)}
                          alt={proj.name}
                        />
                      </div>
                      <div className="min-w-0 flex-1">
                        <div className="truncate text-[13px] font-medium text-foreground">
                          {proj.name}
                        </div>
                        <div className="mt-0.5 text-[11.5px] text-muted">
                          {PART_LABELS[proj.part] ?? proj.part} ·{" "}
                          {sexLabel(proj.sex)}
                        </div>
                      </div>
                    </div>
                    <div className="flex shrink-0 items-center gap-1.5">
                      <button
                        type="button"
                        onClick={() => void handleOpenProjectInCanvas(proj)}
                        className="h-8 cursor-pointer rounded-xl bg-accent px-3.5 text-[12px] font-medium text-accent-fg active:scale-[0.96]"
                      >
                        内置画布打开
                      </button>
                      <button
                        type="button"
                        onClick={() => void handleOpenEditor(proj.path)}
                        className="flex h-8 cursor-pointer items-center gap-1 rounded-xl bg-subtle px-3 text-[12px] text-foreground hover:bg-subtle/80"
                      >
                        <ExternalLink className="size-3.5" />
                        <span>LibreSprite</span>
                      </button>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
      )}
    </section>
  );
}

function TemplatePreviewThumb({ src, alt }: { src: string; alt: string }) {
  const [failed, setFailed] = useState(false);
  if (failed) {
    return <FileCode2 className="size-6 text-muted" strokeWidth={1.5} />;
  }
  return (
    <img
      src={src}
      alt={alt}
      loading="lazy"
      draggable={false}
      onError={() => setFailed(true)}
      className="pixelated max-h-full max-w-full object-contain select-none transition-transform duration-150 group-hover:scale-105"
    />
  );
}

function ProjectPreviewThumb({ src, alt }: { src: string; alt: string }) {
  const [failed, setFailed] = useState(false);
  if (failed) {
    return <ImageIcon className="size-5 text-muted" strokeWidth={1.5} />;
  }
  return (
    <img
      src={src}
      alt={alt}
      loading="lazy"
      draggable={false}
      onError={() => setFailed(true)}
      className="pixelated max-h-full max-w-full object-contain select-none"
    />
  );
}
