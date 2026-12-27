import type { LucideIcon } from "lucide-react";
import type { AppSnapshotDto, NavTab } from "@/lib/types";

export interface FeaturePlugin {
  id: NavTab;
  name: string;
  description: string;
  version: string;
  author: string;
  icon: LucideIcon;
  section: "core" | "studio" | "system";
  /** Core plugins like catalog / plugins / settings cannot be permanently disabled */
  removable: boolean;
  defaultEnabled: boolean;
  badgeCount?: (snapshot: AppSnapshotDto | null) => number | undefined;
}

export interface ThemeTokens {
  bgCanvas: string;
  bgSurface: string;
  bgSubtle: string;
  bgStage: string;
  fgPrimary: string;
  fgSecondary: string;
  fgMuted: string;
  borderSubtle: string;
  borderStrong: string;
  accent: string;
  accentSoft: string;
  accentFg: string;
}

export interface ThemePlugin {
  id: string;
  name: string;
  description: string;
  author: string;
  version: string;
  mode: "light" | "dark";
  builtIn?: boolean;
  /** Original 3-color palette preserved verbatim for user-selected themes */
  palette?: [string, string, string];
  /** Optional dark-mode token override so any palette toggles cleanly between light & dark */
  darkTokens?: ThemeTokens;
  stageMeshLight?: string;
  stageMeshDark?: string;
  bentoAuraLight?: string;
  bentoAuraDark?: string;
  tokens: ThemeTokens;
  customCss?: string;
}
