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

export const CURRENT_CHANGELOG_VERSION = "0.3.1";
export const SEEN_VERSION_STORAGE_KEY = "yeguo-seen-version-v1";

export const CHANGELOG_RELEASES: ChangelogRelease[] = [
  {
    version: "0.3.1",
    date: "2026-12-28",
    headline: "静/动双模板、统一覆盖确认、高清导出与全新安装卸载器",
    sections: [
      {
        title: "创作画布与自制服装",
        items: [
          "官方模板与右键「导入画布」全面拆分为静态模板（极简首帧）与动画模板（完整动作帧），静态仅保留单底模与必要绘制层",
          "自制发布、导出部件包、同人切图、画布导出 PNG、衣柜保存遇到同名文件统一弹出「确认覆盖」弹窗，支持平滑原子覆盖",
          "修复删除自制服装后残留与未自动脱下的问题，动帧跳过时给出明确中文原因提示",
        ],
      },
      {
        title: "预览、试穿与资源管理",
        items: [
          "大人物预览自动播放动画并加装帧节流防卡顿，移除多余播放按钮；导出透明 PNG 同时保存 1× 原生与 2× 整数倍锐利图",
          "穿戴蓝图、套装、衣柜方案前自动清空原有穿搭；修复套装页重复/残留对勾",
          "资源同步全面中文化并实时显示下载进度与文件计数",
        ],
      },
      {
        title: "安装与卸载体验",
        items: [
          "安装向导支持自定义安装目录，自动生成桌面、开始菜单与根目录快捷方式",
          "内置轻量卸载器，卸载时可自由选择保留或一并清理 UserData，安装与卸载过程静默不误弹软件",
        ],
      },
    ],
  },
  {
    version: "0.3.0",
    date: "2026-12-27",
    headline: "全新 UI 重设计、多套皮肤、色系筛选与 Rust + Tauri 2 架构",
    sections: [
      {
        title: "全新界面、皮肤与色系筛选",
        items: [
          "全新现代化 UI 重设计，卡片式图鉴与实时试穿舞台更轻快清爽",
          "内置多套明/暗皮肤主题随心切换，支持加载自定义外部主题",
          "图鉴与套装新增 12 色系主色筛选，找同色搭配一步直达，支持精准单品穿戴高亮",
        ],
      },
      {
        title: "内置创作工作室与插件化架构",
        items: [
          "内置跨端像素画布与同人展示图智能切图，支持图鉴右键导入二次创作与导出标准部件包",
          "核心与后端全面迁移至 Rust，安装包体积较 0.2.3 缩减约 42%；9 个功能模块支持独立启停",
        ],
      },
      {
        title: "内置纯净游戏与自动更新",
        items: [
          "内置纯 Rust Flash 游戏宿主，默认 1× 原生清晰画框、零黑边，支持多档整窗缩放与沉浸模式（Esc 退出）",
          "优化官服、腾讯服、4399、7k7k、2144 五服裁切，拦截腾讯服在线咨询浮窗、移除 2144 顶栏，进服显示角色名",
          "接入 Velopack 自动更新与 SHA-256 校验，旧版可原地升级并完整保留 UserData",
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
