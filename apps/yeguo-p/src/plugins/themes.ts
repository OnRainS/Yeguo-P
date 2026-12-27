import type { ExternalThemeFileDto } from "@/lib/types";
import type { ThemePlugin, ThemeTokens } from "./types";

export const DEFAULT_THEME_ID = "palette-7-sky-indigo";

interface HexRgb {
  r: number;
  g: number;
  b: number;
}

function hexToRgb(hex: string): HexRgb {
  const clean = hex.replace("#", "").trim();
  const n = Number.parseInt(clean, 16);
  return { r: (n >> 16) & 255, g: (n >> 8) & 255, b: n & 255 };
}

function rgba(hex: string, alpha: number): string {
  const { r, g, b } = hexToRgb(hex);
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

function mixHex(hexA: string, hexB: string, weightB: number): string {
  const a = hexToRgb(hexA);
  const b = hexToRgb(hexB);
  const w = Math.max(0, Math.min(1, weightB));
  const r = Math.round(a.r * (1 - w) + b.r * w);
  const g = Math.round(a.g * (1 - w) + b.g * w);
  const bl = Math.round(a.b * (1 - w) + b.b * w);
  return `#${[r, g, bl].map((v) => v.toString(16).padStart(2, "0")).join("")}`;
}

function relativeLuminance(hex: string): number {
  const { r, g, b } = hexToRgb(hex);
  const toLin = (c: number) => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * toLin(r) + 0.7152 * toLin(g) + 0.0722 * toLin(b);
}

function contrastRatio(hexA: string, hexB: string): number {
  const l1 = relativeLuminance(hexA);
  const l2 = relativeLuminance(hexB);
  const hi = Math.max(l1, l2);
  const lo = Math.min(l1, l2);
  return (hi + 0.05) / (lo + 0.05);
}

/** Ensure filled light-mode primary CTA has >= 5.2:1 contrast with white text */
function ensureAccessibleLightAccent(hex: string): string {
  let candidate = hex;
  for (let step = 0; step < 12; step++) {
    if (contrastRatio(candidate, "#ffffff") >= 5.2) return candidate;
    candidate = mixHex(candidate, "#161d2e", 0.14);
  }
  return candidate;
}

/** Ensure filled dark-mode primary CTA has >= 6.5:1 contrast with dark ink text */
function ensureAccessibleDarkAccent(hex: string): string {
  let candidate = hex;
  for (let step = 0; step < 12; step++) {
    if (contrastRatio(candidate, "#101420") >= 6.5) return candidate;
    candidate = mixHex(candidate, "#eef4ff", 0.16);
  }
  return candidate;
}

interface PaletteSpec {
  id: string;
  index: number;
  name: string;
  description: string;
  /** Original 3 user-specified hex colors, preserved verbatim */
  palette: [string, string, string];
  /** Which color anchors the primary action (will be contrast-guarded if needed) */
  primaryHex: string;
  /** Which color gives the scenic sky/mesh primary glow */
  skyHex: string;
  /** Which color gives the warm/secondary atmospheric halo */
  haloHex: string;
  /** Subtle neutral canvas tint base */
  canvasBase?: string;
}

function buildPaletteTheme(spec: PaletteSpec): ThemePlugin {
  const [c1, c2, c3] = spec.palette;
  // Map the three swatches to actions, panel tint and the solid preview.
  const [action, panel, stage] = [
    [c2, c1, c1], [c1, mixHex(c1, c2, 0.45), mixHex(c1, c2, 0.65)], [c1, c1, c1],
    [c3, c2, c2], [c3, c1, c3], [c1, c2, c3],
    [c2, c1, c1], [c2, c1, c2], [c3, c3, c1],
  ][spec.index - 1];
  const lightAccent = ensureAccessibleLightAccent(action);
  const darkAccent = ensureAccessibleDarkAccent(action);
  const bgCanvas = mixHex(spec.canvasBase ?? "#f7f8fb", panel, 0.075);
  const bgSubtle = mixHex("#f8f9fc", panel, 0.11);
  const bgStage = mixHex("#f8f9fc", stage, 0.16);
  const fgPrimary = mixHex("#161a26", spec.primaryHex, 0.18);
  const fgSecondary = mixHex("#555d70", spec.primaryHex, 0.12);
  const fgMuted = mixHex("#8992a6", spec.skyHex, 0.1);

  const tokens: ThemeTokens = {
    bgCanvas,
    bgSurface: "#ffffff",
    bgSubtle,
    bgStage,
    fgPrimary,
    fgSecondary,
    fgMuted,
    borderSubtle: rgba(fgPrimary, 0.075),
    borderStrong: rgba(fgPrimary, 0.16),
    accent: lightAccent,
    accentSoft: rgba(lightAccent, 0.1),
    accentFg: "#ffffff",
  };

  const darkCanvas = mixHex("#0e1118", panel, 0.14);
  const darkSurface = mixHex("#161a25", panel, 0.11);
  const darkSubtle = mixHex("#1f2535", panel, 0.2);
  const darkStage = mixHex("#131824", stage, 0.24);
  const darkFgPrimary = mixHex("#f4f5f8", panel, 0.06);
  const darkFgSecondary = mixHex("#a6aebf", panel, 0.1);
  const darkFgMuted = mixHex("#70798e", panel, 0.1);
  const darkTokens: ThemeTokens = {
    bgCanvas: darkCanvas,
    bgSurface: darkSurface,
    bgSubtle: darkSubtle,
    bgStage: darkStage,
    fgPrimary: darkFgPrimary,
    fgSecondary: darkFgSecondary,
    fgMuted: darkFgMuted,
    borderSubtle: rgba(darkFgPrimary, 0.085),
    borderStrong: rgba(darkFgPrimary, 0.17),
    accent: darkAccent,
    accentSoft: rgba(darkAccent, 0.16),
    accentFg: "#101420",
  };

  const stageMeshLight = [
    `radial-gradient(115% 85% at 14% 10%, ${rgba(spec.skyHex, 0.58)} 0%, ${rgba(spec.skyHex, 0)} 62%)`,
    `radial-gradient(95% 80% at 88% 18%, ${rgba(spec.haloHex, 0.54)} 0%, ${rgba(spec.haloHex, 0)} 58%)`,
    `radial-gradient(105% 80% at 50% 96%, ${rgba(c1, 0.42)} 0%, ${rgba(c1, 0)} 64%)`,
    `radial-gradient(70% 60% at 78% 78%, ${rgba(c3, 0.24)} 0%, ${rgba(c3, 0)} 62%)`,
    `linear-gradient(160deg, ${mixHex("#ffffff", spec.skyHex, 0.34)} 0%, ${mixHex("#ffffff", spec.haloHex, 0.24)} 52%, ${mixHex("#ffffff", c1, 0.28)} 100%)`,
  ].join(", ");

  const stageMeshDark = [
    `radial-gradient(115% 85% at 14% 10%, ${rgba(spec.skyHex, 0.46)} 0%, ${rgba(spec.skyHex, 0)} 62%)`,
    `radial-gradient(95% 80% at 88% 20%, ${rgba(spec.haloHex, 0.4)} 0%, ${rgba(spec.haloHex, 0)} 58%)`,
    `radial-gradient(105% 85% at 50% 96%, ${rgba(c2, 0.34)} 0%, ${rgba(c2, 0)} 64%)`,
    `linear-gradient(160deg, ${mixHex("#0f1421", spec.skyHex, 0.22)} 0%, ${mixHex("#131624", spec.primaryHex, 0.24)} 54%, #101420 100%)`,
  ].join(", ");

  const bentoAuraLight = [
    `radial-gradient(90% 115% at 92% 6%, ${rgba(spec.skyHex, 0.38)} 0%, ${rgba(spec.skyHex, 0)} 62%)`,
    `radial-gradient(75% 95% at 70% 96%, ${rgba(spec.haloHex, 0.36)} 0%, ${rgba(spec.haloHex, 0)} 60%)`,
    `linear-gradient(135deg, #ffffff 0%, ${mixHex("#ffffff", c3, 0.14)} 100%)`,
  ].join(", ");

  const bentoAuraDark = [
    `radial-gradient(90% 115% at 92% 6%, ${rgba(spec.skyHex, 0.32)} 0%, ${rgba(spec.skyHex, 0)} 62%)`,
    `radial-gradient(75% 95% at 70% 96%, ${rgba(spec.haloHex, 0.28)} 0%, ${rgba(spec.haloHex, 0)} 60%)`,
    `linear-gradient(135deg, ${darkSurface} 0%, ${darkStage} 100%)`,
  ].join(", ");

  return {
    id: spec.id,
    name: ["晴空", "雾海", "暖砂", "杏花", "暮樱", "初雪", "云间", "星夜", "桃雨"][spec.index - 1],
    description: spec.description,
    author: "YeGuo Curated Palette",
    version: "3.0.0",
    mode: "light",
    builtIn: true,
    palette: spec.palette,
    tokens,
    darkTokens,
    stageMeshLight,
    stageMeshDark,
    bentoAuraLight,
    bentoAuraDark,
  };
}

const CURATED_SPECS: PaletteSpec[] = [
  {
    id: "palette-1-azure-indigo-blush",
    index: 1,
    name: "青蓝 · 深蓝 · 粉白",
    description: "晴朗青蓝与深蓝重心，舞台晕染柔和粉白晨光。",
    palette: ["#7094c0", "#333173", "#f4d3cf"],
    primaryHex: "#333173",
    skyHex: "#7094c0",
    haloHex: "#f4d3cf",
  },
  {
    id: "palette-2-cerulean-moss-camel",
    index: 2,
    name: "青蓝 · 灰白 · 粉棕",
    description: "沉静青蓝主选、松灰细部与温润粉棕舞台层次。",
    palette: ["#385a9e", "#444a43", "#a47d5a"],
    primaryHex: "#385a9e",
    skyHex: "#385a9e",
    haloHex: "#a47d5a",
  },
  {
    id: "palette-3-camel-indigo-moss",
    index: 3,
    name: "粉棕 · 深蓝 · 灰白",
    description: "温润粉棕光影搭配深蓝主控与克制松灰中性面。",
    palette: ["#a47d5a", "#333173", "#444a43"],
    primaryHex: "#333173",
    skyHex: "#a47d5a",
    haloHex: "#444a43",
  },
  {
    id: "palette-4-cerulean-blush-camel",
    index: 4,
    name: "青蓝 · 粉白 · 粉棕",
    description: "清透青蓝主控，轻盈粉白与暖粉棕交织温柔画廊。",
    palette: ["#385a9e", "#f4d3cf", "#a47d5a"],
    primaryHex: "#385a9e",
    skyHex: "#f4d3cf",
    haloHex: "#a47d5a",
  },
  {
    id: "palette-5-indigo-azure-rose",
    index: 5,
    name: "深蓝 · 青蓝 · 玫红",
    description: "深靛蓝高对比控件、青蓝天幕与克制玫红舞台光晕。",
    palette: ["#333173", "#7094c0", "#cc6875"],
    primaryHex: "#333173",
    skyHex: "#7094c0",
    haloHex: "#cc6875",
  },
  {
    id: "palette-6-cerulean-blush-mist",
    index: 6,
    name: "青蓝 · 粉白 · 灰白",
    description: "纯净雾白基底，青蓝主选与一抹轻透粉白微光。",
    palette: ["#385a9e", "#f4d3cf", "#f4f6f8"],
    primaryHex: "#385a9e",
    skyHex: "#f4d3cf",
    haloHex: "#385a9e",
    canvasBase: "#f4f6f8",
  },
  {
    id: "palette-7-sky-indigo",
    index: 7,
    name: "浅蓝 · 青蓝 · 深蓝",
    description: "澄澈浅蓝天空城氛围、青蓝过渡与深蓝高对比控件（默认）。",
    palette: ["#c4d6f0", "#7094c0", "#333173"],
    primaryHex: "#333173",
    skyHex: "#c4d6f0",
    haloHex: "#7094c0",
    canvasBase: "#f4f7fb",
  },
  {
    id: "palette-8-azure-cerulean-mist",
    index: 8,
    name: "青蓝 · 深蓝 · 灰白",
    description: "清爽雾白画布、深青蓝主控与轻盈晴空渐变舞台。",
    palette: ["#7094c0", "#385a9e", "#f4f6f8"],
    primaryHex: "#385a9e",
    skyHex: "#7094c0",
    haloHex: "#385a9e",
    canvasBase: "#f4f6f8",
  },
  {
    id: "palette-9-sky-azure-rose",
    index: 9,
    name: "浅蓝 · 青蓝 · 玫红",
    description: "柔和浅蓝晴空与玫红落日微晕，兼顾高对比易读控件。",
    palette: ["#c4d6f0", "#7094c0", "#cc6875"],
    primaryHex: "#7094c0",
    skyHex: "#c4d6f0",
    haloHex: "#cc6875",
    canvasBase: "#f5f7fb",
  },
];

export const BUILTIN_THEMES: ThemePlugin[] = CURATED_SPECS.map(buildPaletteTheme);

const CUSTOM_STYLE_EL_ID = "yeguo-theme-plugin-css";

export function parseExternalThemes(files: ExternalThemeFileDto[]): ThemePlugin[] {
  const result: ThemePlugin[] = [];
  for (const file of files) {
    try {
      const parsed = JSON.parse(file.content) as Partial<ThemePlugin>;
      if (
        parsed &&
        typeof parsed.id === "string" &&
        typeof parsed.name === "string" &&
        parsed.tokens &&
        typeof parsed.tokens.bgCanvas === "string" &&
        typeof parsed.tokens.accent === "string"
      ) {
        const baseFallback =
          BUILTIN_THEMES.find((t) => t.id === DEFAULT_THEME_ID) ??
          BUILTIN_THEMES[0];
        const fallbackTokens =
          parsed.mode === "dark" && baseFallback.darkTokens
            ? baseFallback.darkTokens
            : baseFallback.tokens;
        result.push({
          id: parsed.id,
          name: parsed.name,
          description: parsed.description ?? `来自外部插件 ${file.filename}`,
          author: parsed.author ?? "Community",
          version: parsed.version ?? "1.0.0",
          mode: parsed.mode === "dark" ? "dark" : "light",
          builtIn: false,
          palette:
            Array.isArray(parsed.palette) && parsed.palette.length === 3
              ? [
                  String(parsed.palette[0]),
                  String(parsed.palette[1]),
                  String(parsed.palette[2]),
                ]
              : [
                  parsed.tokens.bgCanvas,
                  parsed.tokens.accent,
                  parsed.tokens.bgStage ?? parsed.tokens.bgSubtle ?? "#f4f6f8",
                ],
          tokens: {
            ...fallbackTokens,
            ...parsed.tokens,
          },
          customCss:
            typeof parsed.customCss === "string" ? parsed.customCss : undefined,
        });
      }
    } catch {
      // Skip malformed user theme files without breaking startup
    }
  }
  return result;
}

export function applyThemePlugin(
  theme: ThemePlugin,
  colorScheme: "light" | "dark",
): void {
  const root = document.documentElement;
  root.classList.add("theme-switching");

  const useDark = theme.builtIn
    ? colorScheme === "dark"
    : theme.mode === "dark";
  root.classList.toggle("dark", useDark);

  const t = useDark && theme.darkTokens ? theme.darkTokens : theme.tokens;
  root.style.setProperty("--bg-canvas", t.bgCanvas);
  root.style.setProperty("--bg-surface", t.bgSurface);
  root.style.setProperty("--bg-subtle", t.bgSubtle);
  root.style.setProperty("--bg-stage", t.bgStage);
  root.style.setProperty("--fg-primary", t.fgPrimary);
  root.style.setProperty("--fg-secondary", t.fgSecondary);
  root.style.setProperty("--fg-muted", t.fgMuted);
  root.style.setProperty("--border-subtle", t.borderSubtle);
  root.style.setProperty("--border-strong", t.borderStrong);
  root.style.setProperty("--accent", t.accent);
  root.style.setProperty("--accent-soft", t.accentSoft);
  root.style.setProperty("--accent-fg", t.accentFg);

  const [p1, p2, p3] = theme.palette ?? [t.bgStage, t.accent, t.bgSubtle];
  root.style.setProperty("--palette-1", p1);
  root.style.setProperty("--palette-2", p2);
  root.style.setProperty("--palette-3", p3);

  const fallbackDefault =
    BUILTIN_THEMES.find((x) => x.id === DEFAULT_THEME_ID) ?? BUILTIN_THEMES[0];
  const stageMesh = useDark
    ? (theme.stageMeshDark ?? fallbackDefault.stageMeshDark!)
    : (theme.stageMeshLight ?? fallbackDefault.stageMeshLight!);
  const bentoAura = useDark
    ? (theme.bentoAuraDark ?? fallbackDefault.bentoAuraDark!)
    : (theme.bentoAuraLight ?? fallbackDefault.bentoAuraLight!);
  root.style.setProperty("--stage-mesh", stageMesh);
  root.style.setProperty("--bento-aura", bentoAura);

  let styleEl = document.getElementById(
    CUSTOM_STYLE_EL_ID,
  ) as HTMLStyleElement | null;
  if (theme.customCss && theme.customCss.trim()) {
    if (!styleEl) {
      styleEl = document.createElement("style");
      styleEl.id = CUSTOM_STYLE_EL_ID;
      document.head.appendChild(styleEl);
    }
    styleEl.textContent = theme.customCss;
  } else if (styleEl) {
    styleEl.remove();
  }

  window.requestAnimationFrame(() => {
    window.requestAnimationFrame(() => {
      root.classList.remove("theme-switching");
    });
  });
}

export const SAMPLE_THEME_TEMPLATE = JSON.stringify(
  {
    id: "custom-sky-meadow",
    name: "青空草甸（自定义皮肤）",
    description: "浅蓝与深青点缀的自定义三色皮肤包。",
    author: "You",
    version: "1.0.0",
    mode: "light",
    palette: ["#c4d6f0", "#385a9e", "#f4f6f8"],
    tokens: {
      bgCanvas: "#f4f6f8",
      bgSurface: "#ffffff",
      bgSubtle: "#ebf0f7",
      bgStage: "#edf3fb",
      fgPrimary: "#182032",
      fgSecondary: "#525e75",
      fgMuted: "#8793aa",
      accent: "#385a9e",
      accentFg: "#ffffff",
    },
    customCss: "",
  },
  null,
  2,
);
