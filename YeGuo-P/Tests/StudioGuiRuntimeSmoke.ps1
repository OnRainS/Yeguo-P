param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite'),
    [string]$ManagedOutput = (Join-Path $ProjectRoot 'bin/Compile/Release/net10.0'),
    [string]$NativeOutput = (Join-Path (Split-Path -Parent $ProjectRoot) 'Build/LibreSpriteTestNative/cmake-release/bin')
)
$ErrorActionPreference = 'Stop'
function Require([bool]$condition, [string]$label) {
    if (-not $condition) { throw "FAIL: $label" }
}
$engine = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$mirrorPath = Join-Path $ProjectRoot 'Tools/LibreSprite/YeGuoBridge.h'
$ergonomics = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioErgonomics.cs'))
$floating = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioFloatingPreview.cs'))
$layout = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioLayout.cs'))
$studio = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/DiyStudioInline.cs'))
[xml]$markup = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml'))
if (Test-Path -LiteralPath $mirrorPath) {
    $mirror = [IO.File]::ReadAllText($mirrorPath)
    Require ([string]::Equals($engine,$mirror,[StringComparison]::Ordinal)) 'native and packaged bridge sources agree'
} else {
    Write-Output 'SKIP: duplicate development bridge header is intentionally absent from the source-review snapshot; canonical native header is checked below.'
}
Require ($engine.Contains('ui::Timer(50)')) 'native bridge checks commands every 50ms'
Require ($engine.Contains('int fastTickCount = 4')) 'native bridge keeps a separate slow-refresh cadence'
Require ($engine.Contains('bool slowRefresh = (++fastTickCount >= 5)')) 'normal preview/interface refresh remains near 250ms'
Require ($engine.Contains('bool force = false, handledRequest = false')) 'native bridge distinguishes command acknowledgement from idle refresh'
Require ($engine.Contains('if (slowRefresh || handledRequest || force)')) 'handled commands publish interface/state immediately without 50ms preview spam'
Require ($engine.Contains('(slowRefresh || force) && live && doc')) 'snapshot generation keeps the slower cadence unless explicitly forced'
Require ($engine.Contains('action == "view-center"')) 'native canvas center command exists'
Require ($engine.Contains('editor->centerInSpritePoint(gfx::Point(')) 'native center calculation uses real sprite center'
Require ($ergonomics.Contains('await bridge.SendAsync("view-center")')) 'first fit and numerical zoom request view centering'
Require ($floating.Contains('WindowStartupLocation = WindowStartupLocation.Manual')) 'first floating preview does not overlay workbench center'
Require ($floating.Contains('ClientSize.Width - _studioFloatingPreviewWidth - 24 - toolRailReservation')) 'floating preview defaults to the clear canvas area left of the tool rail'
Require ($floating.Contains('StudioCanvasWorkspace.ColumnDefinitions[4].ActualWidth')) 'floating preview adapts to current right toolbar width'
Require ($floating.Contains('StudioTimelineShell.PointToScreen')) 'floating preview stays above the timeline on short windows'
Require ($floating.Contains('floatingWindow.Height = Math.Max(320, Math.Min(_studioFloatingPreviewHeight, availableHeight))')) 'floating preview height fits available editor area'
Require ($floating.Contains('floatingWindow.SizeChanged +=') -and $floating.Contains('UpdatePreviewStageMetrics();')) 'floating preview updates stage metrics on window resize'
Require ($floating.Contains('StudioNativePreviewView.Height = double.NaN')) 'docked preview restores automatic size'
Require (-not $markup.OuterXml.Contains('StudioProjectTitle') -and -not $markup.OuterXml.Contains('StudioWindowCaption')) 'header has no duplicate document title'
Require ($studio.Contains('studio ? 48 : 240')) 'workbench header reserves only logo space'
Require ($layout.Contains('available * 0.16 / 8')) 'timeline default height frees canvas space'
$nativeHost = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/LibreSpriteNativeHost.cs'))
$runtime = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/LibreSpriteRuntime.cs'))
$startup = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml.cs'))
$session = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/LibreSpriteInlineStudio.cs'))
$toolCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
$bridgeCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/LibreSpriteBridge.cs'))
$timelineCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioTimeline.cs'))
$matrixCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioProperties.cs'))
Require ($matrixCode.Contains('string signature=start+":"+end+":"+string.Join')) 'cel matrix rebuild signature only tracks page and layer structure'
Require (-not $matrixCode.Contains('layers.GetRawText()+cells.GetRawText()')) 'cel matrix does not rebuild for every layer/cel state mutation'
Require ($matrixCode.Contains('_studioLayerVisibilityButtons')) 'layer visibility updates reuse existing timeline controls'
Require ($matrixCode.Contains('cell.Tag=(l,f,kind);')) 'cel kind changes update existing buttons in place'
Require ($timelineCode.Contains('string signature = state.FrameCount + ":" + state.FramePageStart;')) 'frame strip rebuild signature only tracks frame-page structure'
Require (-not $timelineCode.Contains('durations.GetRawText()+":"+root.GetProperty("cels").GetRawText()')) 'frame strip does not rebuild for duration or cel-content changes'
Require ($timelineCode.Contains('_studioFrameButtons.TryGetValue(item.Index, out var button)') -and $timelineCode.Contains('button.Content = label;') -and $timelineCode.Contains('item.DurationMs')) 'frame strip content and duration update existing buttons in place'
Require ($toolCode.Contains('_studioGenerateActionsMenuItem.Click += GenerateStudioActions_Click;')) 'action draft remains available after document-row cleanup'
Require ($toolCode.Contains('_studioPublishMenuItem.Click += ExportAndTryOnLibreSprite_Click;')) 'publish workflow remains available after document-row cleanup'
Require ($toolCode.Contains('flyout.ShowAt(button);')) 'left-click grouped-tool button opens native-style horizontal icon strip'
Require (-not $toolCode.Contains('button.Flyout = flyout;')) 'tool click must not double-trigger attached Flyout plus manual ShowAt'
Require ($toolCode.Contains('if (ids.Length > 1) _studioGroupedToolButtons.Add(button);')) 'group icon state is cached without full tool enumeration'
Require ($toolCode.Contains('_studioGroupedToolButtons.Contains(selectedButton)')) 'active tool rendering preserves grouped arrow without flyout property'
Require ($toolCode.Contains('ids.Length > 1')) 'single-tool buttons still activate without opening empty menus'
Require ($toolCode.Contains('Orientation = Orientation.Horizontal')) 'original tool subgroup has horizontal strip'
Require ($toolCode.Contains('_studioUiState.ActiveToolId = active;')) 'native selected tool is stored for each group icon and reused on click'
Require ($toolCode.Contains('flyout.Hide();')) 'choosing subgroup icon closes only its tool popup'
Require ($toolCode.Contains('choice.PointerMoved += async')) 'tool strip handles held-left-pointer movement'
Require ($toolCode.Contains('Properties.IsLeftButtonPressed')) 'drag selection only runs while left mouse is held'
Require ($toolCode.Contains('choice.PointerReleased +=')) 'tool strip closes on a held-pointer release'
Require ($toolCode.Contains('draggedTool = null;')) 'new tool-strip opening resets transient drag selection state'
Require ($toolCode.Contains('Placement = PlacementMode.LeftEdgeAlignedTop')) 'subgroup expands to left of the rail'
Require ($toolCode.Contains('if (_studioUiState.ActiveToolId != selected')) 'selected-group tool is reused without duplicate native commands'
Require ($toolCode.Contains('if (rawText != _studioLayerSignature)')) 'layer metadata reconciliation uses changed-layer signature'
Require ($bridgeCode.Contains('command is "tool" or "palette-pick" or "palette-range"')) 'interactive tool and palette commands use fast acknowledgement polling'
Require ($session.Contains('if (command == "tool" && ReferenceEquals(_studioBridge, bridge)) SyncStudioToolContext(bridge);')) 'tool switch refreshes native ContextBar immediately after command acknowledgement'
Require ($toolCode.Contains('private void SyncStudioToolContext(LibreSpriteBridge bridge)')) 'tool switch has a dedicated lightweight interface reader'
Require ($toolCode.Contains('SyncStudioActiveToolContext(rootElement, syncInspector: true)')) 'full poll and lightweight path share one active-tool renderer'
Require ($toolCode.Contains('SyncStudioDrawingOptions(rootElement, active);')) 'lightweight tool path updates native ContextBar options'
Require ($toolCode.Contains('_studioInterfaceText = text;')) 'full interface sync acknowledges its snapshot'
Require (-not $session.Contains('command == "tool" && ReferenceEquals(_studioBridge, bridge)) SyncStudioInterface(bridge)')) 'tool command never re-enters the full menu palette timeline interface sync'
Require ($nativeHost.Contains('public event Action? EditorResized;')) 'native SDL host reports actual client size changes'
Require ($nativeHost.Contains('EditorResized?.Invoke();')) 'SDL resize event fires after real MoveWindow, not on every polling tick'
Require ($session.Contains('QueueStudioResizeRecenter(')) 'embedded host schedules a deferred native recenter after resizing'
Require ($session.Contains('await Task.Delay(420);')) 'resize recenter is debounced to prevent repeated commands while dragging'
Require ($session.Contains('serial != _studioResizeSerial')) 'obsolete resize callbacks do not overwrite a later window size'
Require ($session.Contains('await bridge.SendAsync("view-center");')) 'native resize preserves selected zoom and recenters actual sprite viewport'
Require ($startup.Contains('catalogByCode.TryGetValue(code, out string? localCatalog)')) 'garment lookup uses one indexed image inventory instead of six File.Exists per row'
Require ($runtime.Contains('Path.GetFullPath(Path.GetDirectoryName(bundledExe)!)') -and $runtime.Contains('return Path.Combine(runtime, Path.GetFileName(bundledExe));') -and -not $runtime.Contains('Directory.GetFiles(')) 'engine uses its canonical bundle directly without copying user or parent trees'
Require ($runtime.Contains('Path.Combine(runtime, "InProcessDeps", "yeguo-editor-host.dll")') -and $runtime.Contains('PortableData.NativeEditor')) 'canonical native host is required and preferences are kept outside the engine bundle'
Require (-not $session.Contains('await Task.Delay(400);')) 'native startup no longer incurs an unconditional 400ms post-embed pause'
Require ($nativeHost.Contains('TotalMilliseconds < 300')) 'embedded SDL window is observed stable before reparenting'
Require ($nativeHost.Contains('process.WaitForExit(250)')) 'embedded SDL closing does not wait 1200ms after a confirmed SaveFile'
Require ($session.Contains('await SaveStudioWorkspaceForExitAsync(bridge);') -and $session.Contains('SendAsync("exit-close-saved", savedDocuments)')) 'host saves all documents before ending the owned native editor'
Require ($engine.Contains('void exitState(UIContext* ctx)') -and $engine.Contains('if (!closingWorkspace && (slowRefresh || force) && live && doc')) 'exit uses lightweight state and skips snapshot rendering'
Require ($engine.Contains('expected.size() != ctx->documents().size()') -and $engine.Contains('editGeneration(document) != expected.at(document->id())')) 'native batch verifies every saved document identity and edit generation'
$ownerCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/YeGuoNativeStudio.cs'))
$pollOwnership = $ownerCode.Substring($ownerCode.IndexOf('private void ApplyYeGuoNativeToolOwnership'), $ownerCode.IndexOf('bool nativeOwns')-$ownerCode.IndexOf('private void ApplyYeGuoNativeToolOwnership'))
Require (-not $pollOwnership.Contains('FocusEditor()')) 'native ownership polling never steals focus from host controls'
Require ($toolCode.Contains('PaintStudioToolSelection(active);') -and $toolCode.Contains('if (_studioToolSelectionPending) return;') -and $toolCode.Contains('serial == _studioToolSelectionSerial')) 'optimistic tool selection is protected from stale acknowledgement'
$paletteOps = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioPaletteOperations.cs'))
$paletteDrag = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioPaletteDrag.cs'))
Require ($paletteDrag.Contains('await SelectStudioPaletteEntryAsync(source);') -and $paletteOps.Contains('serial == _studioPaletteSelectionSerial')) 'palette selects immediately and reconciles only the latest acknowledgement'
Require ($paletteOps.Contains('ApplyStudioForegroundState();') -and $paletteOps.Contains('SyncStudioPaletteEditor(snapshot.RootElement);')) 'palette acknowledgement refreshes color only, without preview export'
$uiExe=Join-Path $ManagedOutput 'YeGuo.P.exe'
$hostExe=Join-Path $ManagedOutput 'ThirdParty\LibreSprite\libresprite.exe'
$nativeExe=Join-Path $NativeOutput 'libresprite.exe'
Require (Test-Path $uiExe) 'Release host exists'
Require (Test-Path $hostExe) 'Release native engine exists'
Require ((Get-FileHash $hostExe).Hash -eq (Get-FileHash $nativeExe).Hash) 'latest native engine is bundled'
Write-Output 'PASS: post-GUI canvas centering, right floating preview, resizing, no duplicate caption, compact timeline, native/bundled hash.'
