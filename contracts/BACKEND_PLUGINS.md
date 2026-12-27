# YeGuo P 后端插件契约 v1

```text
可替换 UI → Tauri IPC / yeguo 图片协议 → Host 入口鉴权 ← plugin-core（纯 Rust）
                                            ├─ PluginStore → Settings/backend-plugins.json
                                            ├─ 共享命令 → AppWorker → PApp → 领域规则
                                            ├─ 业务命令 → AppWorker / studio
                                            └─ 主题目录、同步服务、游戏适配器
```

注册核心只负责元数据、依赖顺序、能力归属、权限与状态。领域不引用 Tauri、插件宿主或 IO。目录和原子写由宿主提供。PApp 仍是含具体读写的现有编排层，不能视作纯领域。换 UI 可继续使用原命令和 DTO，换掉 Tauri 时要重接 IPC 和图片协议适配器。

|模块|可关闭的入口|编译边界|
|---|---|---|
|favorites、sets|收藏切换和仅收藏过滤、套装查询、套用和图片|运行时|
|wardrobe|衣柜管理、试穿、预览、JSON 导入导出|运行时|
|diy|素材管理、导入、覆盖恢复|运行时|
|export|穿搭 PNG 导出|运行时|
|studio|工程、模板、编辑器、创作导入发布和预览|studio|
|themes|外部 JSON 主题目录与安装|themes|
|light|原游戏窗口和私桥命令|game|
|resources|本地统计、清理及联网同步|sync 仅移除联网部分|

图鉴、颜色、穿搭约束、撤销、蓝图和基本渲染属于多入口共享规则。关闭某个入口不删除已经导入的资产，也不禁止其他用例使用共享格式。装修未接入。帮助为纯界面功能。

## 接入新模块

在 apps/yeguo-p/src-tauri/src/plugins.rs 的 modules! 中声明，例如

```rust
#[cfg(feature = "reports")]
"reports" requires ["wardrobe"] ["data.write"] [] {
    reports::export_report
}
```

无依赖就省略 requires。前一组是权限，后一组是非 IPC 能力。为模块单独配置 grants、Cargo feature、命令实现及对应测试。图片和其他旁路须在读取前调用 Host::check。宿主从同一清单生成命令分发与能力归属。仅注册编译进程序的代码，外部主题只读写 JSON。禁止在配置中提供可执行路径或加载脚本。

backend_plugins 返回 id、api、version、requires、permissions、capabilities、enabled、configured。set_backend_plugin 接受 id 和 enabled。API 仅接受 1，版本必须为正整数。依赖缺失、循环、重复声明和越权在注册时拒绝。配置 schema 1 保存 states，保留未知键。首次启动从既有本地偏好迁移关闭项。坏配置关闭可选入口并保留原文件，修复后重启。

切换先校验和保存，再提交并执行清理。停用游戏关闭托管进程，停用同步发出取消请求。重新授权后按需使用。已获准的异步工作可能完成。权限为可信静态代码的入口约束，不提供进程沙箱、原生崩溃隔离或已写文件回滚。

## 回归

在 Rust 仓库执行 python tests/architecture_gate.py 和 python tests/plugin_matrix.py。先用固定 target-ui 编译 release 的 yeguo-contract-runner，再执行 python tests/plugin_replay.py。静态门禁检查依赖、指定规则归属和路由，不证明所有语义相同。

tests/plugin_sandbox.ps1 需要 Python websocket-client 和指定沙盒的完整构建，不能在正常用户配置上运行。脚本检查无既有插件配置和运行实例，使用本地 9397 端口，启动三次，校验禁用、恢复及重启。正常结束清除测试创建的开关文件。失败后先检查沙盒状态。测试不登录游戏、不下载资源、不执行真实发布。
