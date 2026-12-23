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
