# 状态
2026-12-24 用户授权全量 Rust 重构。独立仓库，未替换原软件。
- 锁定 208 份源码/配置/构建入口；24 项 dirty；原 0.2.3 SHA 保持。
- R003：appearance、studio headless、catalog filter 开始迁移。
- 未迁移：wardrobe 文件兼容/批量/DIY、catalog 图像和资源、assets/cache/network、导入导出、编辑器及 ASE/动画渲染、UI 全部、Light CEF/Flash/Bridge、配置/更新/安装、Web 实际集成、原版真实操作回归。严禁为清单变绿删功能。
- 不锁定 Tauri 或原生 GUI，Rust 核心先行，真实宿主原型后选择；第三方编辑器/Flash/私有 Bridge 仍需合法适配。


## 2026-12-24 | Dot | VERIFIED_RESULT | R003/R004 Rust 全量迁移
用户已授权整个软件 Rust 重构；UI 最后，六边形架构；独立目录 G:\Documents\GitHub\YeGuo Rust，缓存 F:\Rust\YeGuoRustBuild。旧项目和正式发行包不修改。
- R003: 外观蓝图（P/Light 各自口径）、撤销重做、动画时间轴/帧选择、图鉴 ASCII 筛选共 55,617 条原 C# 差分零差异；生产 Unicode/文化排序仍待接入。证据 F:\Rust\YeGuoRustBuild\evidence\r003-parity.json。
- R004: 衣柜 domain Service/Repository 与独立 JSON 文件适配器，12 个原版对照场景零差异，C#/Rust 双向导入成功；55,617 条回归、Clippy 通过。证据 F:\Rust\YeGuoRustBuild\evidence\wardrobe-r004-retry1\result.json。
- 历史房间光影源位于 YeGuo UI Prototype/RoomStudio，后续独立冻结、wgpu/WGSL 适配比较；尚未迁移。当前 P 与历史项目不要混淆。
- 后续：文化排序、DIY、资源、导入导出/ASE、Light/平台/网络、更新配置、渲染及 UI；逐项冻结验证，保留全部功能。不启动用户 Work/Codex，不发布新版本。


## 2026-12-24 | Dot | VERIFIED_RESULT | R005 YeGuo Light Dress
用户最新决定：先迁移当前 P 全部非 UI 功能（含 Light），允许更好的实现；完成全部行为验收后汇报并暂停，再决定 UI。历史 RoomStudio 单独保留候选，当前不冒充 P 功能。
R005 已验证 2207 个解析、10 个文件场景、4 个文件逐字节相同，原版兼容基线 0 差异。另定位 C# SaveShare 接受椰果半角冒号但 TryParse/LoadShare 错误使用乱码前缀；Rust 修正，原版实际失败、Rust 成功返回原字符串，除此之外 0 差异。Cargo test/Clippy PASS。F:\Rust\YeGuoRustBuild\evidence\dress-r005-retry1\result.json 与 dress-r005-fixed\result.json；新架构静态 gate 5 核心 crate 禁止依赖与平台调用均 0。文件适配器尚待 UTF16/32 BOM、更多 Unicode 路径、真实宿主验证。下一步 Light GameStateStore/ScopedGameStateSession 与其余模块。


## 2026-12-24 | Dot | VERIFIED_RESULT | R006 YeGuo Light state
Light 真实/本地显示分层账本、事件 revision、角色会话绑定及本地虚拟外观已迁移纯核心。原始 C# 4013 个顺序操作差分零差异，Cargo test/clippy 通过；用结构化 domain/key 替代分隔符拼接，隔离键冲突负例通过。证据 F:\Rust\YeGuoRustBuild\evidence\light-r006\result.json。宿主必须负责串行化事件和线程安全，不认为实际网络/Light 浏览器/Flash 已完成。下一步 ModuleHost、资源管理和剩余功能，当前 P+Light 核心完成才汇报，不开始 UI。


## 2026-12-24 | Dot | VERIFIED_RESULT | R007 R008
- R007 Light ModuleHost：模块依赖拓扑排序、版本/能力许可校验、注册生命周期、启动失败回滚和逆序停止。1204 组原 C# 行为对照零差异，Cargo test/clippy PASS；F:\Rust\YeGuoRustBuild\evidence\light-r007\result.json。
- R008 资源重试策略与自适应限流纯核心：509 分类、256 pacing、7 延迟范围、240 组共43185 次限流状态操作，全部原 C# 对照零差异；另有优先级、窗口、冷却、节流确定性测试，Cargo test/clippy PASS。证据 F:\Rust\YeGuoRustBuild\evidence\resource-r008\result.json。来源 ResourceRetryPolicy.cs；仅完成纯决策，真正异步并发/下载取消/时钟适配仍待验证，无网络请求。
- 下一步 resource package、官方资源快照、路径/缓存/导入，以及其余 P/Light 非 UI 业务。仅在全部核心验收后汇报并暂停等待 UI 选型。


## 2026-12-24 | Dot | VERIFIED_RESULT | R009 and parallel migration
R009 软件更新纯策略：735 个版本解析、3000 个优先级比较、301 个 URL 生成场景，对实际冻结 C# + Velopack 1.2.161 零未解释差异。7 个明确的仓库 dot-segment URL 路径安全拒绝（旧代码许可，Rust拒绝）。状态/单飞 gate、完整性校验 Rust tests，Clippy PASS。证据 F:\Rust\YeGuoRustBuild\evidence\update-r009\result.json；下载/安装/进程适配未完成，未触及真实更新。
用户授权六个 Dot 原生助手并行：resource_pack、resource_manifest、ase_studio、storage_config、catalog_diy、light_platform，分别写 F:\Rust\YeGuoRustBuild\parallel 下各自目录。主控制统一验收及集成，禁止 Work/Codex、禁止改旧项目；UI 最后。已得到若干工作组初步真实对照通过，未合并前不计入正式验收。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel batch A+B
6 个 Dot 原生助手在独立 F 盘 staging 并行，当前独立主仓库已合并并复验：
- Light viewport 4026 份原 C# 对照，包括五服 canonical URL、HTML/JS 与过滤决策，零差异。真实 CEF/Flash DOM 未验收。
- Studio-format/files 初批 1110 份原 C# 对照，90 份 ASE 头/块/解压像素一致，非UI文档/层清单已通过；后续原生文档、模板/pose worker 已有 staging 成果，待集成。
- Resource-pack 194 行、20 双向实读与4个 ZIP payload哈希完全一致，保留小包内存和大包磁盘路径。Root replay 已消除 CP936 测试读出误差，冻结 expected SHA 完全一致。
- Manifest 1453 场景，3个明确的非规范URL安全拒绝（未解释差异0）；实际 manifest-json ↔ PackStore 通过流式 digest bridge，真实合成 .ygc 测试通过。存储 56、Light 路径26及4文件全部原 C# 对照一致。真实网络/平台/宿主机待验收。
- 证据 F:\Rust\YeGuoRustBuild\evidence\parallel-integrated-a、parallel-integrated-pack-retry1、parallel-integrated-b/result.json；根 workspace test/clippy、11 个纯核心架构闸门均通过。并行包原始回执在 contracts/parallel_receipts；原项目保持冻结。继续集成 DIY、预览、ASE第二三四批、资源导入/编排/H5等。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel batch C+D
六个原生助手继续分组。C批已合入并通过 cargo workspace test/clippy：DIY 2042、图集721、资源更新420、原生文档8197顺序操作+1136文件重新在根 replay 通过，旧冻结55,617条全部通过。Light Preview 缓存422原C#独立对照零差异，根合入构建通过；Studio模板24/pose最终21场景204帧（161 linked cels）/reference29场景的原版独立验收通过，根集成 workspace test/clippy通过，仍待根完整像素复验。
D批已合入 H5 package（原C#24状态0差、438PNG 7,674,010像素位置无未解释差异；16主图原版透明缺失3815810像素，Rust与原ZIP PNG精确匹配），资源import 44原C#场景0差（处理器仍需实际端口联调）；根 workspace test/clippy/15纯核心架构闸门 PASS。现有 P/Light 未宣称整软件完成。
文化适配：NLS 原C# 13456场景名称排序1710差；Windows system ICU 加 .NET IgnoreCase-only width/kana tailoring，Rust实际四种文化 zh-CN/en-US/tr-TR/ja-JP 共13456行零差异（名称、OrdinalIgnoreCase等值/包含），无新正式第三方依赖；F:\Rust\YeGuoRustBuild\evidence\culture-icu-rust\result.json。跨平台/真实宿主接入待验。
用户最新决定：浏览器核心不强行重写，成熟开源 Rust 可替代，保留现有 Flash 兼容，worker 正评估 CEF84 隔离适配或 Ruffle/H5；绘图原 LibreSprite 不强制重写，先评估 MIT Rust PixelCraft（https://github.com/asad-albadi/PixelCraft，独立引擎与 headless CLI，ASE）及 OniAnvil（https://github.com/rbm13s/OniAnvil），实际功能/文件兼容验收后再决定；用户等待全部非UI功能完成再一起选UI。
下一步：集成独立已通过资源索引926/Light离屏119状态107 PNG、SWF、PicaLayerExporter、资源导入真实H5/DIY/pack端口、共享像素decoder统一，继续独立模块验证与全量真实宿主接入。禁止直接改原软件或发布。
C replay: F:\Rust\YeGuoRustBuild\evidence\parallel-integrated-c-679c1a06\result.json


## 2026-12-24 | Dot | VERIFIED_RESULT / USER_DECISION | 浏览器与绘画引擎取舍
用户允许成熟 Rust 开源替代，不强行重写 CEF/绘画内核；成熟优先，最好中文，有可独立替换的语言包也可以。用户回复“可以”同意保留成熟 LibreSprite 与 CEF 兼容后备，继续验证新平台。
- 浏览器：原 CEF84.4.1/Chromium84 ABI与官方4147头一致，Rust FFI 16MiB栈实际版本探针通过（初次默认栈崩溃留证）；Ruffle0.8.0 实际本地合成 AVM1/AVM2 执行、双向 ExternalInterface、AS3 SocketProxy 经127.0.0.1 WebSocket 往返，128 handler组合/10子进程IPC测试通过。CEF/私桥、真实五服尚未验收，不碰真实账号。报告 F:\Rust\YeGuoRustBuild\parallel\browser_adapter_study\BROWSER_ADAPTER_REPORT.md。
- 绘画：实际 PixelCraft 0.13.1 Windows headless core/CLI/MCP 编译，27/27 原始 ASE 普通图、10/10 Aseprite像素与层概要通过；9个文件完整Document差异为header长度/调色板/元数据顺序规范化，关键帧2层→1层烘焙确实丢编辑性。INI语言包仅顶层菜单使用，不能完整汉化。OniAnvil 简中1266/1266独立JSON keys（37语言），但两候选发布史仅约2个月，后者代码还对 linked cel/offset/z-order 存编辑保真风险。本轮不强换 LibreSprite（已具中文），等 UI 选型时一起评估。报告 F:\Rust\YeGuoRustBuild\parallel\editor_candidate_study\REPORT.md。
- 共享 raster 从 H5 pixels 模块提取并保留原 API re-export，Windows Skia 原解码格式特殊舍入规则（普通 premul round/WebP floor、16bit高字节、fixed24 inverse、资源和studio不同上限）；实际13/13原RGBA精确。根H5 replay 24状态、438PNG/7,674,010像素、46文件/3包全一致，源头只有一个 decoder；workspace test/clippy PASS。证据 F:\Rust\YeGuoRustBuild\evidence\raster-actual\result.json 与 root-h5-raster-*。
- E批资源索引（926原C#差分0）和Light离屏预览（119状态、107PNG实际WPF差分0）已复制并workspace test/clippy/16纯核心架构门通过；F批已复制 SWF/H5 symbol/Pica/editor/face，正在根workspace验收，不将未验收宿主标为通过。

H5 root replay: F:\Rust\YeGuoRustBuild\evidence\root-h5-raster-5475f295\result.json


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel E/F integrated
根工作区已合入39个 crate（另有 contract-runner），17纯核心+3纯格式模块架构闸门 0 禁止依赖/平台调用，Cargo workspace test/clippy PASS。独立冻结原C#工作组证据见 contracts/parallel_receipts：
- SWF 1629 对照、H5 ZIP symbol328（142成功 BGRA逐字节一致），仅文件解码，不执行 ActionScript；Light 既有预览与语义保持，真实数据待验。
- Pica export/动作扩展32真实 Skia 对照、26 PNG逐像素0差异；Catalog face 154行为、198 PNG/9,463,122像素独立原版对照0差异。
- Editor runtime 34真实 C#对照0差，实际 synthetic Python worker协议、4独立Rust保存/退出测试，真实LibreSprite原生 HWND/第三方程序未验收。
- 资源索引926、Light离屏渲染119状态107 PNG验收，workspace test/clippy通过。共享 raster decoder 13实测原 Skia字节完全一致，H5 root replay 438PNG全相同（含明确旧错修正）。根合入后各组件详细原版 replay 正逐步补；尚未宣布完整迁移。用户确认保留 LibreSprite 稳定中文方案并验证 Ruffle+现代WebView，旧CEF后备。
- 已授权原生6助手继续剩余模块：browser port、编辑器候选与非UI功能树审核、hair/rig、资源导入真实H5/pack适配、DIY atlas及实际H5桥、SWF全量导出；后续按真实证据逐项收口。原项目/正式包保持保护。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel G + Nanolize shared text
新增 Light SWF 完整表格/提取、Atlas IO、Browser port，工作区 cargo test/clippy PASS，17纯核心+4纯格式闸门通过。独立原C#对照：SWF tables 504案例；extract 3流程24 CSV/42 JSON/15 strings；Atlas 138场景64 PNG/37,632,000像素零差；Browser 128组合/5单测/11 IPC/4路径拒绝，实际隔离 Ruffle AVM1/AVM2/JS；真实五服和私有CEF桥仍需宿主验收。
Nanolize 按同功能代码统一 BOM decoder 为 yeguo-text::decode_bom，6文件官方 tokenizer 6649→5940 tokens（-10.66%），无删测试。根 cargo test/clippy 和原版重放 manifest1453、storage56、light path26/文件4，未解释差异0；Light BOM 21文件零差。证据 F:/Rust/YeGuoRustBuild/evidence/nano-shared-text-001/result.json，任务329/331 exit 0。完成全部非UI功能后再做全项目同功能 token 验收。仍在整合 hair/rig、DIY-H5、Light preview桥、RoomBlueprint、ResourceImport、P actor、Studio custom publish 等冻结模块；不把 crate 数量当作完成率，UI 最后。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel H integrated
根工作区 52 crate、17纯核心+5纯格式架构门，workspace test/clippy PASS。新增 DIY-H5 bridge、HairRig core/adapter、Light preview bridge、RoomBlueprint、Import bridge、P actor preview、Studio custom publish 共8 crate。各独立真实原C#验收的9份冻结回执已保存 contracts/parallel_receipts；根重新编译通过，根全量 fixture replay 和宿主真实 asset port 仍待验，绝不宣布全功能完成。用户数据、原208源码、0.2.3正式包原样。六助手继续各自独立任务，UI不开始。注意历史光影在 YeGuo UI Prototype 分支，当前冻结 P 仅 RoomBlueprint 导出，不把未来渲染需求伪装成现有迁移。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel I integrated
55 crate，17纯核心+5纯格式，workspace test/clippy PASS。新增 Studio PyxelAI/palette（89实际C#，12图530059像素）、Light穿搭管理（80场景9文件哈希）、P catalog coordinator（2100实际C#，2440索引行1000穿搭状态）。H import 根实际原证据重放通过：官方19/93PNG/1953600像素/44文件/8复制，DIY8/31PNG/318600像素/12文件，无未解释差异，随机ID规范化仅限有效 yg Code。证据 F:/Rust/YeGuoRustBuild/evidence/root-import-bridge-4cf7aa55。H preview bridge 20/9图与 RoomBlueprint 40/13文件根复验通过，P actor 仍在执行。App bootstrap、Studio native protocol、Light session port、P Assets host、hair rig 编排、DIY管理下一批。原208、正式包和Git状态保护。UI仍最后；全量功能、真正宿主和同功能整体精简尚待验收。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel J integrated
58 crate，17纯核心+5纯格式闸门；首次全 workspace --all-features test/clippy PASS。新增 app bootstrap（11实际C#+4负例）、Studio native→host协议+实际合成文件ACK和双向动画桥（38原C#+5测试）、Light session port（46状态，38完全相同和8安全增强）。Root H preview/Room/P actor 20/40/180 实际原证据重放完成；P actor 885600像素零差，166绝对路径签名仅归一复制fixture前缀后180全一致；证据 F:/Rust/YeGuoRustBuild/evidence/root-h-render-d5b5270b/result.json。原208和正式包保护通过。Hair rig workflow 与 DIY manage已真实独立验收，P Assets host合成真实10 pack与180双模式像素初验通过；等待最终收据合并。六助手继续最后真实功能缺口、应用层编排和精简审计。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel K integrated
62 crate，workspace all-features test/clippy 与17纯核心+5格式闸门全部PASS。Hair rig全事务12实际C#（152 ASE帧/4704000像素）+6编辑器trace，复用 studio-format 单一parser；DIY 620实际C#和真实Windows锁回滚；P Assets host真实10个ygc、180图两模式每885600像素一致、36 baked、20缩略图、12索引；Light 1501路径+32配置+3真实Win32跨进程互斥/激活。合并测试已实际运行 P Assets physical fixture；其它详细根replay有待补。Light完整闭环宿主差距清单在 contracts/LIGHT_NON_UI_CLOSURE.md。原208/正式包/Git dirty核验未改。仍待收尾增量：Light PE版本查询64、色彩/曲线8582、资源单飞8、DIY H5扫描合一、P组合与正式Nanolize去重。不可宣布生产/真实私桥和UI已经完成。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel L integrated + Nanolize
65 crate，18纯核心+5纯格式闸门，workspace all-features test/clippy PASS。Light PE version 64实际.NET对照、Studio color 8582实际C#计算、resource update singleflight 8真实C#并发对照均零差。Nanolize 共用BOM及DIY H5权威路径，根官方 tokenizer 同8源/配置文件9958→8531，净1427/-14.33%（CRLF统一前后；不算全库），新增453216字节旧算法冻结对照及114实际.NET编码fixture做成默认自动测试，根 targeted test/clippy PASS。独立89原C# palette、530059 Skia像素及6crate测试通过。证据 root-nano-dedup-002/result.json。K p-asset fixture迁F并从Git清理、temp唯一目录用完清理，根实际重测全PASS；原208/dirty/正式包没动。PApp/Light composition、Studio bind-close45、transfer8已独立冻结待合并。最终 mixed DIY组合发现真实透明PNG差异：GetPixel fixed24 与 SKImage.Encode float32 是两种API，保留前者、正确复用后者为共享输出权威，正修复及全量重放，不放宽阈值。用户期待全部非UI收口后再选UI。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel M root headless composition
68生产/适配crate（另Light与通用验收工具），18纯核心+5纯格式，workspace all-features test/clippy PASS。PApp真实10ygc/原C#2400像素、收藏衣柜持久化/重启、DIY真实H5入库及覆盖原衣服缓存重绘的三端到端组合已运行根测试。Light根CLI F:/Rust/YeGuoRustBuild/evidence/root-light-headless-011896bf/result.json：真实Win32激活、WPF 15000px完全一致、保存/读取/缓存、5路由、4改写、3过期拦截、实际私桥明示UNAVAILABLE_NOT_APPLIED；不伪造成功。Studio 45绑定/普通关闭、资源8真实localhost/C#传输及169200px均已合入。新增ARCHITECTURE.md与Studio/Light/Resource宿主明确范围。不动原208/dirty/正式包。最终 alpha fix 已在独立实际Skia穷举458752px、混合DIY 15/121PNG/1797600px、H5 438/Pica26/Catalog198实际原证据重放零差；将统一patch并与scanner共同合入。剩最后少量P actions/asset prep、Studio普通SaveAs、Resource headless组合，之后冻结核心并明确真实宿主欠项。


## 2026-12-24 | Dot | VERIFIED_RESULT | Parallel N integrated, transparent PNG root cause corrected
71 crate + 验收工具，18纯核心+5纯格式，workspace --all-features test/clippy PASS。透明混合DIY实际回归根因：原 Skia GetPixel 用fixed24逆预乘，PNG编码用skcms float32；不能混合两个接口或rational补丁。shared raster 正确独立API，H5/Pica/Catalog共用输出算法，保留GetPixel与各画法。独立真实原版689PNG/30,964,732像素、15实际DIY组合/121PNG/1,797,600px/12ZIP、620旧loose对照、458752原Skia双通道像素0差，根合并test/clippy及新增raster回归全过。P-actions 1280+32真源决策，PApp显式同名覆盖，普通SaveAs 301场景263sync，resource headless真实6snapshot/7ensure/3包原字节、retry/状态落盘。原208/dirty/正式包仍保护。正式完整非UI尚待最后Studio asset prep 840/portrait边界与资源并发 round executor（两助手正在收口）；真实GUI/私桥和production网络验收独立。代表当前规模参考老含UI/CEF 431862 tokens vs Rust不含UI 261210，范围不等绝不称作全系统压缩率；同功能精简见Nanolize实测。


## 2026-12-24 | Dot | HEADLESS_HANDOFF_READY | Final O
独立 G:/Documents/GitHub/YeGuo Rust 72 crate，18纯核心+5纯格式架构闸门，103 Rust tests/0 failed/0 ignored，all-features workspace Clippy、fmt及本地Release编译通过；没有发布。最后两项实际合并：Studio AssetPrep/H5原840×1400及portrait81/82长图、严格alpha 9真源样本/5,973,000像素一致，根3个物理fixture通过；Resource parallel round executor真正受限并发32/3/2、420原C#顺序重放0，root CLI 6snapshot/7ensure/3ZIP和实际重叠2、重试/取消/状态持久化。实际G root DIY mixed重放15/170文件/121PNG1,797,600像素/458752 Skia alpha probe全0。PApp/Light独立headless组合实际根复验通过。原208源码 SHA、dirty状态、原0.2.3正式包均保持原样。UI未开始；真实 CEF/private bridge/LibreSprite native window、五服和production TLS需宿主阶段实机验收；不宣称已有生产新软件。Nanolize同功能两轮净709+1427 tokens，当前72 crate生产src+Cargo 269606 tokens，旧含UI/CEF 431862，不能作严格整体减量对比。具体 docs/边界见 ARCHITECTURE.md、contracts 与 STATUS。等待用户选择UI方案，不自动启动下一阶段或发布。
