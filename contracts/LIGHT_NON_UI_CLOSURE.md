# Light non-UI closure / frozen source coverage

Scope: F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Components\YeGuoLight, not the private DLL or old source outside freeze. This is a source-level coverage inventory, not a claim of full production functionality.

| Frozen source responsibility | Migration crate(s) | Evidence / remaining boundary |
|---|---|---|
| BlueprintCodec, OutfitState, DressBlueprint, scoped file storage | appearance, light-files | Parent frozen codec/core parity; dress-flow 80 C# scenarios; old core save supports overwrite, UI application SaveNew is explicitly separate and non-overwriting |
| GameStateStore, ScopedGameStateSession, VirtualAppearance, VirtualWorldState, ModuleHost | light-core, light-session-port | Reused real/local layers, app session lease and reset; 46 source-oracle scenarios, 38 identical + 8 explicit rejection improvements; no guessed game state decoding |
| LightPaths, Program launch argument precedence, portable root/import | light-paths, light-runtime-contract | 26 original-path/import cases + four file bytes; Program install-scope hash 1501, actual Win32 mutex/event 3 cross-process tests; actual launcher must dispatch CEF child before mutex, invoke paths initialization, only then create UI |
| Official/4399/QQ/2144/partner viewport, request routing and composite handlers | light-viewport, light-browser-port | 1956 URL routes +700 handler combinations +1365 HTML byte differences zero and 5 scripts; actual DOM/browser host pending; missing frozen PartnerGameViewport.js and PartnerQqConsult.js must be preserved from a separately authorized baseline if available |
| NativeGameAssetIndex / GameVisualAssetSource / GameVisualAssetCache | light-preview | 422 offline C# cases, four files exact; native manifest discovery and request/materialize port; actual network downloads, pending dedup/scheduling, real CEF cache observations not tested |
| OutfitPreviewRenderer | light-preview-render, light-preview-bridge, light-h5-symbols | 119 offscreen actual WPF cases / 107 PNG exact; 20 native-cache+SWF integrated cases / 9 PNG exact; H5 symbol 328 / 142 BGRA exact. Synthetic assets only; actual global official assets/templates and real cache coverage must be host tested |
| SwfCatalogExtractor | light-swf, light-swf-tables, light-swf-extract, light-h5-symbols | 1629 raw SWF/ABC frames, 504 tables, 3 whole extraction pipelines (24 CSV/42 JSON/15 strings); no arbitrary ActionScript execution |
| DressWindow application actions | light-dress-flow, light-session-port | SaveNew, rename, remove, select, two-step delete, restore, cache generation and exact key; 80 original C# workflow cases. Host must validate session lease atomically at command delivery; private local-presentation execution is not implemented by Rust core |
| RoomBlueprintWindow | light-room-blueprint | 40 original save-body scenarios, 13 exact files, 10 deliberate reserved-name rejections. No private room code decoding; IRoomBlueprintSource remains explicit; original class exists but frozen MainWindow has no caller |
| Program instance naming, CEF launch settings, BundledFlashSettings | light-runtime-contract | 1501 hash tests, 32 settings configurations, actual Win32 mutex/event interop. Version probe supplied by real host; runtime binary loading not exercised. Remote debug port only a config field, host must enforce loopback, no network started |
| PrivateBridgeLoader, IGameBridgeFactory, IGameBridge bridge events and original/effective outfit/application | light-session-port (public local appearance contract only), light-browser-port | Private DLL algorithm and request-handler object are not in frozen source; no substitute invented. Host has to connect authorized bridge, enforce local-only and epoch/actor checks, dispatch event/reset/close, prove compatible real runtime. No login/accounts touched |
| CEF/Flash WPF host and wrappers, Chromium* browser, WebView/Flash/JS/Win32 UI event handlers | light-browser-port (contract and fixture) + mature runtime host | Actual CEF ABI probe/Ruffle synthetic execution already by other worker; do not migrate WPF chrome into core. Must complete actual host integration and bridge before production sign-off |
| UI composition/chrome, settings dialogs, native handle focus/drag/icon styles, shutdown orchestration | future host/UI layer | User chose UI last; lifecycle teardown and actual host actions must be tested there, not marked as migrated here |
| EmptyExe helper | retained legacy external helper or platform-defined no-op | Original ComSpec behavior retained as planned child env; helper executable must not unexpectedly change global shell config |

## Production acceptance checklist
- Real authorized native host can start/stop cleanly and dispatch its child processes before claiming single instance; two installs isolated; activation works in actual UI.
- Root verifies source/hash and availability of both omitted JS resources rather than silently replacing scripts.
- Actual private bridge loads its factory and supports local-only appearance on an authorized test session; stale editor denied after actor/connection change, read original/effective distinct, original restore does not affect upstream.
- Actual supported channels and browser content presentation tested under authorized accounts, including five server selection, popups, login pages unmodified, three partner crop toggles, native response filter; no claim made by offline fixtures.
- Actual asset cache and manifest, cache misses/download scheduling/dedup, H5/Flash preview and fallback exercised against authorized asset data; no secret/user data in fixtures or release.
- Real Flash version metadata retrieved by host; CEF resources/locales correctly resolved; no broad debugging listener; process env child scope, original profile untouched.
- Register modules, start/stop and all teardown steps attempted independently; errors are surfaced without inventing success.
- Verify current behavior and final packaging separately, not merely crate count. No release performed.

