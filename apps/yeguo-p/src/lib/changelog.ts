export interface ChangelogSection {
  title: string;
  items: string[];
}

export interface ChangelogRelease {
  version: string;
  date: string;
  headline: string;
  sections: ChangelogSection[];
}

export const CURRENT_CHANGELOG_VERSION = "0.3.0";
export const SEEN_VERSION_STORAGE_KEY = "yeguo-seen-version-v1";

export const CHANGELOG_RELEASES: ChangelogRelease[] = [
  {
    version: "0.3.0",
    date: "2026-12-27",
    headline: "全新 Rust + Tauri 2 架构与内置纯净游戏体验",
    sections: [
      {
        title: "全新底层与轻量体积",
        items: [
          "核心与后端全面迁移至 Rust，安装包体积较 0.2.3 缩减约 42%，启动与翻页更轻快",
          "升级为插件式后端架构，收藏、套装、衣柜、DIY、创作、主题、游戏与资源模块支持独立启停",
        ],
      },
      {
        title: "内置游戏与五服适配",
        items: [
          "内置纯 Rust Flash 游戏宿主，默认 1× 原生清晰画框、零黑边，支持 1× / 适配 / 1.5× / 2× 整窗比例缩放",
          "新增「沉浸」模式，一键收起导航与右侧栏只留纯净游戏窗口（按 Esc 随时退出）",
          "优化官服、腾讯服、4399、7k7k、2144 裁切，拦截腾讯服在线咨询浮窗、移除 2144 顶栏，进服显示角色名",
        ],
      },
      {
        title: "自动更新与数据无缝衔接",
        items: [
          "支持 Velopack 自动检查与 SHA-256 校验更新，完整保留原有 UserData、衣柜与已下载服装资源",
          "图鉴与套装支持 12 色系筛选、原生整数倍像素渲染与精准单品穿戴高亮",
        ],
      },
    ],
  },
  {
    version: "0.2.3",
    date: "2026-12-22",
    headline: "旧版 C# 维护更新",
    sections: [
      {
        title: "修复",
        items: [
          "恢复原始穿搭修复",
          "修复 Light 预览底模路径与发布资源索引",
        ],
      },
    ],
  },
];
