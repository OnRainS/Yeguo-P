# 第三方组件与素材分发审查（公开发布阻塞项）

本清单用于公开分发前的许可证和素材来源核验。完成逐项核验前，构建包只可作为内部预览或经授权的封闭测试包。

## 公开源码发布方案
- 自有程序源码拟按 GPL-2.0-only 发布（LICENSE、LICENSE-SCOPE.md），原开发仓库与 Git 历史继续私有。保留第三方原有声明，不将此许可证扩大到游戏素材或其他非自有作品。
- 实际内嵌 host DLL 与本地 native build 的 SHA-256 一致；源码头声明 GPL 第2版，不能擅自改成 GPLv3。
- Tools/Collect-ReleaseInventory.py 生成 NuGet 与原生文件待审核清单；当前 SukiUI 源码化后 restore graph 含35个 NuGet 包，按包元数据未发现 Apache-2.0 冲突。旧版原生目录的92个可执行文件/DLL不代表最终 win-x64 发布清单。
- SukiUI 7.0.1 固定上游版本的 MIT 源码已纳入 ThirdParty/SukiUI，并移除未使用的 ConditionalXAML 功能及其 System.Linq.Dynamic.Core 依赖。保留 MIT、Quicksand OFL 和修改说明。Release 托管编译已通过，尚待完整运行测试与最终包清单核验。
- 原生内核独立候选构建采用 libarchive 禁用 crypto、curl Windows SSPI/Schannel，移除 Pixman 在 Windows 上的可选 pthreads 依赖（候选配置）。独立 Release host DLL 与批处理 EXE 已成功重建；18 个 DLL 的导入表无 OpenSSL/pthreads，19 个 PE 文件脱敏扫描通过。17 个依赖源码归档均与固定 port SHA-512 一致，并保留其 copyright 原文。仍需完成逐项许可证审查与对应源码独立构建验证，不替换现有运行版。
- Tools/Prepare-SourceReview.py 生成本地源码审阅候选，排除未获授权的游戏美术、Git 历史、应用会话与本机状态；仅纳入负责人确认的 Assets/ActorBase 精确文件集及必要上游资源/构建工具源码。R20 候选 2449 个文件，隐私扫描扣留 0 个，2459 个文件/归档成员的机械审计通过；这不等于许可证及完整对应源码审查通过。
- 许可依据：GNU GPLv2（https://www.gnu.org/licenses/old-licenses/gpl-2.0.html）、GNU 许可证兼容性说明（https://www.gnu.org/licenses/license-compatibility.html）、LibreSprite 上游（https://github.com/LibreSprite/LibreSprite）。

## LibreSprite
- 应用内嵌修改后的 LibreSprite 原生绘图内核，随包包含 ThirdParty/LibreSprite/LICENSE-GPL-2.0.txt。
- 公开分发时必须提供与实际发布 DLL 对应的完整、可构建源代码及本项目所作修改（包括 YeGuo bridge 和适配补丁），保留 GPL-2.0 声明、版权声明和许可文本。
- 当前源代码仓库位置、提交版本、补丁完整性和可复现构建尚未完成发布核验。不得只放一个上游链接代替对应修改源码。

## 皮卡堂相关素材
- Assets/ActorBase 是项目负责人确认的官方公开人物底模素材；Assets/ActorDirections 是由该底模素材整理出的方向参考/遮罩。二者仅按负责人确认的范围作为窄范围例外，具体文件与哈希见各自 SOURCES.md。Tools/PicaTemplate/output 中仅公开 10 类 compact 模板及配套映射，模板为本项目制作，官方底模仅作为锁定且不可导出的参考层；排除面饰模板和其他游戏美术资源。官方原始发布页仍需补入许可档案。
- 软件可以读取用户本机已有的游戏缓存，不代表可以公开再分发缓存中的官方图片、服装、角色素材或官方 ZIP。
- 项目负责人确认 22 种基础表情及其预览可随创作工具提供（Assets/FaceLooks、FaceLooksDirectional、FacePreviews、FaceIconPreviews、data/facelook_names.json）；范围及哈希见 Assets/FaceLooks/SOURCES.md。其他服装、动态服装、游戏目录、家具、面饰模板等未获确认素材仍不纳入发布包。

## 通用资源
- 男女通用图标来源见 Assets/UiIcons/SOURCES.md；对应 Wikimedia Commons 页面分别声明简单几何公有领域、作者主动释放为公有领域。当前 PNG 哈希已固定。
- Assets/LibreSpriteUI 中的图标为从 LibreSprite 默认 Neutral Dark skin 图集中裁切的上游像素图标，三个画笔形状图标为本项目自行重绘；保留 Assets/LibreSpriteUI/README.md 的来源坐标与归属说明，并随 LibreSprite GPL-2.0 源码和许可文本分发。29 个文件均已固定 SHA-256。
- LibreSprite 的五个 Noto TTF 字体 metadata 均声明 OFL 1.1，保留 data/fonts/OFL.txt。SukiUI 的 Quicksand 字体保留 OFL 文本及原版权声明。

## NuGet / 原生依赖
- 逐项生成并核验 NuGet 包及原生 DLL 的许可证清单，至少覆盖 Avalonia、SkiaSharp、Newtonsoft.Json、SukiUI、Fluid.Avalonia.Acrylic、SDL2 及 LibreSprite 原生依赖。
- 保留各依赖随包提供的 LICENSE / NOTICE；不得把整套第三方依赖笼统标成 YeGuo 自有版权。

## 可选的旧版 Flash 运行库
- 项目负责人确认，曾用于 YeGuo Light 内测的 Adobe `pepflashplayer.dll` 取自 [Mzying2001/CefFlashBrowser 的发行包](https://github.com/Mzying2001/CefFlashBrowser/releases)。这是来源记录，不是对该 DLL 再分发条款的独立核验；不能把宿主项目的许可证当作 Adobe 对该二进制的授权。CEF、CefSharp 与 Adobe Flash 是不同组件，分别保留各自的许可证或来源说明。
- Flash 不作为构建或项目公开发布检查的独立阻塞项。未设置 `YEGUO_LIGHT_FLASH_RUNTIME` 时照常打包但不附带 Flash；此时依赖 Flash 的旧游戏页面不能游玩。需要验证该功能时可显式提供本地 DLL。编辑器兼容性、对应源码及下列其他发布检查不变。

## 发布前必须完成
- [ ] 固定发布 tag、源代码 commit 和构建环境。
- [ ] 生成对应版本的 LibreSprite 修改源代码包和构建说明。
- [ ] 审核所有游戏素材的权利来源及公开分发授权。
- [ ] 生成 NuGet / DLL SBOM 与逐项许可证清单。
- [ ] 确认软件名称、图标、宣传文案不会暗示获得皮卡堂官方背书。
- [ ] 完成安装、升级、卸载和用户数据保留测试。
- [ ] 完成 Windows 10/11 x64 干净环境测试。


## MS-PL release gate
# License compatibility review - release blocked

The Win-x64 publish dependency manifest has 25 managed/runtime package entries, all with a collected license notice. Inter 3.019 reports OFL 1.1 and upstream commit 0a5106e0b in the bundled font metadata; its matching license is included.

However, the pinned Avalonia 12.1.4 commit 2d79ba55fae1b1e71c69f93a668080c9029e6a31 contains actual MS-PL headers in Avalonia.Controls/AutoCompleteBox, Calendar, CalendarDatePicker, and Utils selection adapter sources. Avalonia NOTICE.md explicitly names Silverlight Toolkit and MS-PL. The Free Software Foundation identifies MS-PL as incompatible with GNU GPL, and Apache-2.0 as incompatible with GPLv2-only. NativeAssets HarfBuzz/Skia and .NET runtime third-party notices also contain Apache text, requiring component-level attribution and scope review.

Sources:
- https://github.com/AvaloniaUI/Avalonia/blob/2d79ba55fae1b1e71c69f93a668080c9029e6a31/NOTICE.md
- https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31/src/Avalonia.Controls
- https://www.gnu.org/licenses/license-list.html#ms-pl
- https://www.gnu.org/licenses/license-compatibility.html
- https://www.gnu.org/licenses/gpl-faq.html#GPLIncompatibleLibs

The current in-process linkage to the GPLv2-only editor makes it inappropriate to mark the combined package legally cleared just by providing source and notices. Do not publish the current combined package until the license question is resolved (e.g. permission from relevant rightsholders, removing incompatible components, or a genuinely independent editor program with a reviewed arm's-length interface). Do not unilaterally relicense LibreSprite or assume that a separate DLL alone establishes independence. This is a technical release risk assessment, not a legal determination.

The R20 private source-review candidate includes the production Features/Resources subtree, the exact owner-confirmed base-model/directional-reference files, and the 10-family compact template source assets. The original R20 archive contains 2,449 selected source/resource files (the revised private repository removes five byte-identical duplicate font files, leaving 2,444 manifest payload files) with zero privacy-scan holdbacks; the 2,459-member source archive mechanical audit passed. It remains explicitly marked NOT FOR DISTRIBUTION: the MS-PL/GPL-2.0-only compatibility gate is unresolved and the official base-model publication URL is still pending. The R20 internal runtime archive audit passed (559 audited files/archive members); the 551-member runtime ZIP was fully read and all 550 payload SHA-256 hashes verified. A fresh same-host source extraction and pinned-cache native rebuild succeeded, and the new runtime passed a synthetic-data GUI startup and shutdown smoke test. A clean Windows VM/cold-cache build and upgrade testing remain outstanding. No Git history, local user data, unrelated game artwork, or face-decoration templates are included.