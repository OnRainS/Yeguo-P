import { Keyboard, Puzzle, ShieldCheck } from "lucide-react";

export function GuideView() {
  const cards = [
    {
      icon: Keyboard,
      title: "常用快捷键",
      wide: true,
      aurora: true,
      items: [
        "按 / 键快速聚焦图鉴搜索框，← / → 方向键流畅连续翻页",
        "Ctrl + Z 撤销上一步穿戴，Ctrl + Y 重做",
        "点击图鉴像素单品即试穿/卸下，右键可将服装直接导入创作画布",
        "悬停角色可转向、播放或复位，滚轮缩放，放大后可拖动",
      ],
    },
    {
      icon: Puzzle,
      title: "主题与插件",
      wide: false,
      aurora: false,
      items: [
        "在「更多 → 外观主题」中切换主题",
        "将自定义 .json 皮肤包放入 UserData/Plugins/Themes/ 即可热加载",
        "在「更多 → 插件管理」中启用或停用功能",
      ],
    },
    {
      icon: ShieldCheck,
      title: "关于 YeGuo P",
      wide: false,
      aurora: false,
      items: [
        "程序、衣柜、资源与 WebView2 缓存全部集中在安装盘目录",
        "所有试穿渲染与数据规则由 Rust 核心执行，兼容原版穿搭蓝图与衣柜 JSON",
      ],
    },
  ];

  return (
    <section
      className="min-h-0 flex-1 overflow-y-auto px-1 pb-2"
      style={{ overscrollBehavior: "contain" }}
    >
      <div className="mx-auto max-w-[1040px] space-y-4">
        <header className="pt-1">
          <h1 className="text-[22px] font-semibold tracking-[-0.025em] text-foreground">
            帮助与关于
          </h1>

        </header>

        <div className="grid grid-cols-1 gap-4 md:grid-cols-12">
          {cards.map((card) => {
            const Icon = card.icon;
            return (
              <div
                key={card.title}
                className={`${card.aurora ? "aurora-bento" : "bento-card"} ${card.wide ? "md:col-span-12" : "md:col-span-6"} rounded-[24px] p-5`}
              >
                <div className="mb-3 flex items-center gap-2.5">
                  <span className="flex size-8 items-center justify-center rounded-[11px] bg-accent text-accent-fg">
                    <Icon className="size-4" strokeWidth={1.8} />
                  </span>
                  <h2 className="text-[15px] font-semibold tracking-tight text-foreground">
                    {card.title}
                  </h2>
                </div>
                <ul className="space-y-2 text-[13px] leading-relaxed text-secondary">
                  {card.items.map((line) => (
                    <li key={line} className="flex items-start gap-2.5">
                      <span className="mt-2 size-1.5 shrink-0 rounded-full bg-foreground/45" />
                      <span>{line}</span>
                    </li>
                  ))}
                </ul>
              </div>
            );
          })}
        </div>
      </div>
    </section>
  );
}
