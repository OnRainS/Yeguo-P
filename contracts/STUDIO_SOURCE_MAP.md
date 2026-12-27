# Studio source obligations mapping
PARTIAL = migrated/verified independent core, real editor/GUI pending; HOST = UI/native bridge/workflow adapter not fully verified; GAP = uncovered concrete obligation. Root receipt names refer contracts/parallel_receipts; staging evidence explicitly identified. No root source-obligations changes.
| Frozen source | Status | Root crate/API / evidence / remaining |
|---|---|---|
| ActionPoseExpander.cs | PARTIAL | pica-export-plan/action, pica-export-raster::render, pica-export-001 32/26 PNG; real assets host. |
| ClothingRigGenerator.cs | PARTIAL | hair-rig-core::rig::{read_rig,generate,warp}, adapter::generate_atlas, hair-rig-workflow::create; hair-rig-001 + workflow-001 150/12 scenes/152 ASE frames; host call. |
| CustomStudioTemplateActions.cs | PARTIAL | studio-custom-publish::templates::{save,list,working_copy}, studio-custom-publish-001; dialogs/active editor host. |
| CustomStudioTemplates.cs | PARTIAL | same templates APIs/receipt; native open host. |
| DiyStudioActions.cs | HOST | opening UI and garment choice; diy-core/diy-files/p-catalog business separate. |
| DiyStudioInline.cs | HOST | view/layout/hide/show. |
| LibreSpriteBridge.cs | PARTIAL | editor-core::request/parse_state/poll_policy/localize_error, editor-fs::bridge::{Bridge,read_shared}; editor-runtime-001; actual native ACK not tested. |
| LibreSpriteExchange.cs | PARTIAL | editor-fs::exchange::{copy_template,export_clean,snapshot_directory}, hair-rig-adapter::split_file, Pica exporter, studio-custom-publish, DIY/import; native export/try-on host. |
| LibreSpriteInlineStudio.cs | HOST | start/stop/poll/interface/export/import UI; editor-fs/runtime/bridge/exit, studio-files/session, document-usecases support. Actual host pending. |
| LibreSpriteNativeHost.cs | HOST | HWND/native lifecycle, keyboard/drop/resize/shutdown; retained engine, no real embed test. |
| LibreSpriteRuntime.cs | PARTIAL | editor-fs::runtime::{discover,prepare}, editor-core::chinese_ini/preferences; editor-runtime-001; package launch host. |
| LibreSpriteSkinAtlas.cs | HOST | UI skin atlas, shared raster available. |
| MotionFrameSelector.cs | PARTIAL | studio-core::motion::{select_frame,preview_steps,frame_file_name}; R003 aggregate. |
| SidebarIcons.cs | HOST | icon UI. |
| StudioActorPose.cs | PARTIAL | studio-format::pose::read_pose, hair-rig-adapter::actor::{reference_mask,replace_reference,decode_reference_canvas,encode_reference_canvas}, actor_direction; pose-003/hair-actor-reference-001; preview host. |
| StudioAnimatedPublish.cs | PARTIAL | studio-custom-publish::animation::{publish,export_snapshot,Bridge,References}, studio-native-protocol::animation_bridge; custom-publish-001; native editor host. |
| StudioBlankDocument.cs | PARTIAL | studio-format::ase::BlankDocument, studio-files::create_blank; studio-format-001 90 exact decompressed ASE. |
| StudioCanvasDialogs.cs | GAP(host protocol) | dialog-request.txt 8 kinds (close, filters, cel, palette), validation/de-dupe missing in studio-native-protocol Event (Alert/Picker/Options/Progress only); host dispatch required, not verified. |
| StudioCelDrag.cs | PARTIAL | studio-core::timeline::is_cel_in_range; engine owns actual move/copy; mouse/autoscroll/routing host. |
| StudioCelProperties.cs | HOST | native celProperties/userdata state/opacity clamps/debounce/commands; bridge/color primitives available; full dialog/router not tested. |
| StudioColorSpectrum.cs | PARTIAL | studio-color::{spectrum_color,spectrum_apply,map_hue,tone,harmony,spectrum_pick,wheel_pick}; color evidence-001 8582 aggregate, normalized picks Rust unit only; geometry/render host. |
| StudioContextStatus.cs | HOST | context/status labels. |
| StudioCurveEditor.cs | PARTIAL | studio-color::{normalize_curve,move_curve,curve_string}; 240 actual cases; pointer/render host. |
| StudioDocumentClose.cs | PARTIAL | studio-document-usecases::close_documents,CloseHost,Live/SessionPort; evidence-004 33 exact traces; existing editor-fs ExitProtocol for full exit. Real dialog/owned shutdown host. |
| StudioDocuments.cs | PARTIAL | studio-format::session::document_order, studio-files::session_files, document-usecases; tab display/native command sync host. |
| StudioDrawingOptions.cs | HOST | settings/commands to UI; actual brush/symmetry/opacity/fill native engine authority; host command mapping not tested. |
| StudioErgonomics.cs | HOST | tool glyph, fit, compact layout. |
| StudioFilterDialogs.cs | PARTIAL | studio-color::curve_string; convolution/invert/despeckle native engine, filter target/presets/dialog encoding host not proven. |
| StudioFloatingPreview.cs | HOST | preview docking/floating/ownership. |
| StudioFrameProperties.cs | HOST | native frame duration dialog/command; studio-format Document set_frame_duration for separate sidecar model. |
| StudioHelp.cs | HOST | static help. |
| StudioIcons.cs | HOST | icon UI. |
| StudioInteractionLogic.cs | PARTIAL | studio-core::timeline::{resolve_frame_release,tag_frame_delta,is_cel_in_range}; R003 aggregate. |
| StudioLayerManifest.cs | PARTIAL | studio-format::layer_manifest::update, studio-files::layer_manifest_files::update; studio-format-001. |
| StudioLayerProperties.cs | HOST | layer state/userdata color/opacity dialog; actual native engine ownership, shared color API, no complete dialog oracle. |
| StudioLayout.cs | HOST | responsive panel sizing/docking. |
| StudioLivePreview.cs | HOST | engine preview state/playback sync; studio-core motion and p-actor-preview support; actual UI pending. |
| StudioNativeUiBridge.cs | PARTIAL | studio-native-protocol::alert/picker/progress/options/response, locale/Session/animation_bridge; 38 actual protocol cases; CanvasDialogs/NewDocument separate events. |
| StudioNewDocument.cs | PARTIAL | studio-files::create_blank/studio-format::ase; new-document command and new-document-request.txt dedupe/defaults 240x250, clamps 1–65535, modes 0–2 host; event/defaults not yet proven. |
| StudioPaletteDrag.cs | HOST | pointer/drop index/native palette movement. |
| StudioPaletteEditor.cs | PARTIAL | studio-color::{absolute,relative,channels,payload,hex_rgb}; 6036 exact edits/channels+100 payload among 8582. UI debounce/serial/flush/begin/end host. |
| StudioPaletteOperations.cs | HOST | select/range clamping, serial and foreground resync, color mode mapping, native import/save/remap/quantize parameters; studio-color/ai-policy palette and editor bridge primitives; optimistic state not independently proven. |
| StudioPalettePresets.cs | PARTIAL | studio-ai-policy::palette/local::{read_palette,load_palettes}; ai-policy-001 40 read+4 index. Non-GPL indexes only, as original. |
| StudioPreferences.cs | HOST | engine settings/style/value dialog; editor-fs runtime language/preferences. |
| StudioPresetBrowser.cs | PARTIAL | studio-ai-policy palette read/index; native save/import/delete/search/menu user palette host. |
| StudioPreviewInteraction.cs | HOST | mouse pan/zoom/geometry. |
| StudioProjectFiles.cs | PARTIAL | editor-core::project_file, editor-fs::exchange::{save_workspace,read_resume}, studio-project-tracker::Tracker::sync ordinary SaveAs sidecar, document-usecases binder. Picker/open/remember pointer/folder reveal host. |
| StudioProperties.cs | HOST | native tool/settings/layer/cel matrix state projection, commands; studio-format Document core separate; presentation state not replayed. |
| StudioPyxel.cs | PARTIAL | editor-fs::pyxel::{PyxelService,RenderResult}, studio-ai-policy::policy Session/target; runtime-001/AI-001; renderer/apply dialog/bridge host. |
| StudioPyxelAi.cs | PARTIAL | studio-ai-policy::local/policy::{start_session,claim_request,context,contact_sheet,Session,commit_args,parse_receipt}; ai-policy-001, positive editor commit host. |
| StudioPyxelService.cs | PARTIAL | editor-fs::pyxel::{read_result,discover_python,PyxelService}; runtime-001 synthetic renderer; actual installed runtime pending. |
| StudioRigActions.cs | PARTIAL | hair-rig-workflow::{generate,EditorPort}, workflow-port-001 6 exact traces; real host. |
| StudioSessionRestore.cs | PARTIAL | editor-fs::exchange::{save_workspace,close_saved,cancel_exit,read_resume}, studio-files/session and studio-format/session; native reopen/activation host. |
| StudioSessionState.cs | PARTIAL | studio-format::session::document_order, studio-files::session_files::{resolve,resolve_from_directory}; format-001. |
| StudioSettingCatalog.cs | HOST | 45 fixed setting ID/range/choices/visibility metadata; preserve in UI option contract, not engine rewrite. No independent oracle. |
| StudioShortcuts.cs | HOST | parse entries, platform KeyGesture normalization, import/export commands/dialog; native engine authority, input adapter not replayed. |
| StudioSizeDialogs.cs | HOST | size/canvas dialog constraints and command encoding; actual native transform engine; blank format does not prove resize. |
| StudioSnapshot.cs | PARTIAL | editor-fs::exchange::snapshot_directory + revision check, export_clean stop/save; studio-files snapshot loader. Live native snapshot untested. |
| StudioTemplateBinding.cs | PARTIAL | studio-document-usecases::bind_template/Live 12 exact binding traces, evidence-004; host pointer/UI state updates. |
| StudioTimeline.cs | PARTIAL | studio-core::timeline::{resolve_frame_release,select_frame_range,transfer_frame_range,move_tag_range,visible_tag_range,tag_frame_delta}; R003 aggregate; native commands/mouse geometry/display host. |
| StudioUiState.cs | HOST | framework-neutral presentation model, not domain authority; recreate for UI using engine snapshot. No domain logic. |
| StudioWorkspace.cs | HOST | interface-to-UI state/menus/localizer/tools; editor bridge, protocol locale, timeline and color support; actual sync/routing pending. |
| YeGuoNativeStudio.cs | PARTIAL | studio-format::document, studio-files::document_files (8197 operations/1136 exact files); native tool ownership/playback/render binding host. |
| YeGuoStudioCanvas.cs | HOST | coordinate transform, draw path geometry/raster display; engine retained, sidecar document pixel edit model tested; no standalone canvas port. |
| YeGuoStudioDocument.cs | PARTIAL | studio-format::document + studio-files::document_files, studio-document-001 8197 ops/1136 files; sidecar safe path rejection. |

## ImportExport Studio files
| StudioAnimationImporter.cs | PARTIAL | studio-format::template::combine_animation, studio-template-001 actual animated fixture. |
| StudioAssetImport.cs | PARTIAL | import-core/import-fs/import-bridge, catalog PNG exporter/resource materialization, diy-atlas, studio-format/reference/import flow; catalog archive/download fallback and picker/open/try-on host unverified. |
| StudioAssetImporter.cs | PARTIAL | studio-format::reference::{supports,supports_reference,template_kind,encode}, studio-files::reference_files, import bridge; reference-001 29 actual cases. |
| StudioPoseImporter.cs | PARTIAL | studio-format::pose::{append_poses,share_portrait_cels,read_pose,refresh_actor_references}, hair-rig-workflow; pose-003 21/204 frames, full workflow 12/152. |
| StudioTemplateImporter.cs | PARTIAL | studio-format::template::import_template, studio-template-001 24 actual fixtures. |

Conclusion: material SaveAs sidecar mapping gap covered by tracker. Native dialog dispatch/defaults, optimistic presentation state, native dialog command payloads are concrete remaining host-phase obligations, not verified today. Root engine remains authority. Real native lifecycle/open/close and user UI command end-to-end acceptance required; no duplicate rendering/parser/asset implementation proposed.
