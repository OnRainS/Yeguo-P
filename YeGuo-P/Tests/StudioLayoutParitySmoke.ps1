param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite'),
    [string]$ManagedOutput = (Join-Path $ProjectRoot 'bin/Compile/Release/net10.0'),
    [string]$NativeOutput = (Join-Path (Split-Path -Parent $ProjectRoot) 'Build/LibreSpriteTestNative/cmake-release/bin')
)
$ErrorActionPreference = 'Stop'
function Assert([bool]$condition,[string]$label) {
    if (-not $condition) { throw "FAIL: $label" }
}
[xml]$native = Get-Content (Join-Path $LibreSpriteRoot 'data\widgets\main_window.xml') -Raw -Encoding UTF8
[xml]$host = Get-Content (Join-Path $ProjectRoot 'MainWindow.axaml') -Raw -Encoding UTF8
$namespaceUri = 'http://schemas.microsoft.com/winfx/2006/xaml'
$manager = New-Object System.Xml.XmlNamespaceManager($host.NameTable)
$manager.AddNamespace('x', $namespaceUri)
function Element($id) {
    $node=$host.SelectSingleNode("//*[@x:Name='$id']", $manager)
    Assert ($null -ne $node) "XAML element $id exists"
    return $node
}
$nativeSource = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'data\widgets\main_window.xml'))
foreach($placeholder in @('menu_bar_placeholder','tabs_placeholder','context_bar_placeholder','color_bar_placeholder','workspace_placeholder','timeline_placeholder','tool_bar_placeholder','status_bar_placeholder')) {
    Assert ($nativeSource.Contains('id="' + $placeholder + '"')) "LibreSprite native layout placeholder $placeholder"
}
$work = Element 'StudioWorkRows'
$rows = $work.SelectNodes('./*[local-name()="Grid.RowDefinitions"]/*[local-name()="RowDefinition"]')
Assert ($rows.Count -eq 5) "Studio rows contain toolbar, canvas, splitter, timeline and independent status"
Assert ($work.GetAttribute('Margin') -eq '0') 'studio has no redundant outer 8px gutter'
Assert ((Element 'StudioPanel').GetAttribute('CornerRadius') -eq '0') 'drawing editor fills workspace without card-style rounded frame'
$documentsCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioDocuments.cs'))
Assert ($documentsCode.Contains('StudioUndoButton.IsVisible = StudioRedoButton.IsVisible = StudioSaveButton.IsVisible = false;')) 'top-bar undo/redo/save duplicate buttons stay hidden; native menus remain functional'
Assert ($documentsCode.Contains('StudioUndoButton.IsVisible = StudioRedoButton.IsVisible = StudioSaveButton.IsVisible = false;') -and $documentsCode.Contains('StudioFocusButton.IsVisible = visible;') -and $documentsCode.Contains('StudioPublishFlyoutButton.IsVisible = StudioPublishShell.IsVisible = visible;')) 'remove duplicate undo/redo/save shortcuts while focus and publish actions follow workspace visibility'
$inlineCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/LibreSpriteInlineStudio.cs'))
Assert (-not $inlineCode.Contains('StudioSaveStateBadge.IsVisible = state.Dirty;')) 'duplicate unsaved badge disabled; document tabs retain dirty markers'
Assert ((Element 'StudioFrameInfo').ParentNode -eq (Element 'StudioStatusBar')) 'frame count moved out of transport row into independent status bar'
Assert ((Element 'StudioTransformHelp').GetAttribute('IsVisible') -eq 'False') 'transform description removed from active tool row'
$workspaceCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
Assert ($workspaceCode.Contains('StudioPublishHint.IsVisible = animatedTemplate;')) 'critical animation limitation retained but redundant publishing explanation hidden'
$matrixCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioProperties.cs'))
Assert ($matrixCode.Contains('new GridLength(232)') -and $matrixCode.Contains('new GridLength(24)')) 'layer names use a 232px column and frame cells retain their compact 24px width'
Assert ($matrixCode.Contains('new GridLength(24)')) 'dense timeline uses 24px frame cells'
Assert ($matrixCode.Contains('Height=24,MinHeight=24')) 'every dynamically generated timeline button overrides larger global minimum height'
Assert ((Element 'StudioMatrixHeader').ParentNode.ParentNode.GetAttribute('RowDefinitions') -eq '24,*') 'native frame header aligns with 24px layer rows'
$documentBar = Element 'StudioDocumentCommandBar'
$navCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/DiyStudioInline.cs'))
Assert ($navCode.Contains('studio ? 48 : 192')) 'YeGuo left navigation is retained in drawing mode'
$sidebarCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/SidebarIcons.cs'))
Assert ($navCode.Contains('ApplySidebarIcons(studio);') -and $sidebarCode.Contains('NavAll, NavFavorites, NavDiy, NavDiyStudio, NavWardrobe, NavRelated') -and $sidebarCode.Contains('IsVisible = !compact') -and $sidebarCode.Contains('AutomationProperties.SetName(button, names[i])')) 'all six navigation actions retain icons and accessible names in compact mode'
foreach ($nav in @('NavAll','NavFavorites','NavDiy','NavDiyStudio','NavWardrobe','NavRelated')) {
    Assert ((Element $nav).HasAttribute('Click')) "navigation action is wired: $nav"
}
Assert ($documentBar.GetAttribute('Margin') -eq '8,0') 'document tabs retain accessible horizontal padding after outer gutter removal'
$tabs=Element 'StudioDocumentScroll'
$toolOptions=Element 'StudioToolOptionsBar'
$brushSize=Element 'StudioBrushSize'
Assert ($brushSize.GetAttribute('Width') -eq '84' -and $brushSize.GetAttribute('Height') -eq '36') 'brush input has readable 36px height'
Assert ($toolOptions.GetAttribute('Padding') -eq '0') 'native context bar does not waste height on padding'
Assert (-not $toolOptions.HasAttribute('Height') -and $toolOptions.GetAttribute('MinHeight') -eq '46') 'context row measures its children without clipping'
$paletteHeader=Element 'StudioPaletteHeader'
$toolbarColor=Element 'StudioToolbarColor'
$paletteToggle=Element 'StudioPaletteDockToggle'
Assert ($null -ne $paletteHeader -and $paletteHeader.ParentNode.ParentNode -eq $toolOptions) 'palette header is part of the same permanent ContextBar row'
Assert ($null -ne $toolbarColor -and $null -ne $paletteToggle) 'shared row keeps current color and palette collapse controls'
foreach ($topName in @('StudioSaveButton','StudioFocusButton','StudioPublishFlyoutButton')) {
    Assert ((Element $topName).GetAttribute('Height') -eq '24') "compact document action: $topName"
}
foreach ($frameTool in @('StudioFrameMenuButton','StudioFrameCollapseButton')) {
    Assert ((Element $frameTool).GetAttribute('Height') -eq '20') "compact timeline command: $frameTool"
}
Assert ((Element 'StudioFrameDuration').GetAttribute('Height') -eq '24') 'compact frame duration input matches native playback strip'
$transform=Element 'StudioTransformOptions'
Assert ($null -ne $toolOptions.SelectSingleNode(".//*[@x:Name='StudioTransformOptions']", $manager)) "selection transform stays within LibreSprite-style single context bar"
$timeline=Element 'StudioTimelineShell'
$status=Element 'StudioStatusBar'
$statusShell=Element 'StudioStatusBarShell'
Assert ($tabs.ParentNode -eq $documentBar) "document tabs share the command row"
Assert (($statusShell.GetAttribute('Grid.Row') -eq '4')) "status bar uses independent bottom row"
Assert ($statusShell.ParentNode -eq $work) "status bar is attached to studio root"
Assert ($null -eq $timeline.SelectSingleNode(".//*[@x:Name='StudioStatusBar']", $manager)) "status bar independent of timeline collapsing"
$palette=Element 'StudioPaletteDock'
$paletteSplitter=Element 'StudioPaletteSplitter'
Assert ($paletteSplitter.GetAttribute('Grid.Column') -eq '1') "native color bar splitter is between palette and canvas"
$commandRow = Element 'StudioFrameCommandRow'
$body = Element 'StudioFrameBody'
$timelineRoot = Element 'StudioTimelineControls'
Assert ($commandRow.ParentNode -eq $timelineRoot -and $body.ParentNode -eq $timelineRoot) 'timeline transport stays visible when frame matrix is collapsed'
Assert ($commandRow.GetAttribute('ColumnDefinitions') -eq 'Auto,Auto,Auto,*,Auto,Auto') 'transport, duration, more actions, collapse occupy exactly one row'
foreach ($buttonName in @('StudioFrameMenuButton','StudioFrameCollapseButton')) {
    $control = Element $buttonName
    Assert ($control.ParentNode -eq $commandRow) "no stand-alone action header for $buttonName"
    Assert ($control.GetAttribute('Width') -eq '20' -and $control.GetAttribute('Height') -eq '20') "small inline timeline tool $buttonName"
}
Assert ($body.GetAttribute('Grid.Row') -eq '1' -and $body.GetAttribute('RowDefinitions') -eq 'Auto,Auto,*') 'optional frame content is separately collapsible'
$layoutCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioLayout.cs'))
Assert ($layoutCode.Contains('_studioUiState.TimelineExpanded ? _studioUiState.TimelineHeight : 32')) 'collapsed timeline leaves only compact command row'
$ergonomicsCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioErgonomics.cs'))
Assert ($ergonomicsCode.Contains('double timelineMinimum = MinimumStudioTimelineHeight()')) 'reset layout uses responsive minimum, not fixed 192px'
Assert ($ergonomicsCode.Contains('StudioWorkRows.RowDefinitions[3].Height = new GridLength(StudioTimelineShell.IsVisible ? _studioUiState.TimelineHeight : 0)')) 'reset layout restores computed timeline height, not fixed 352px'
Assert (-not $ergonomicsCode.Contains('StudioTimelineShell.IsVisible ? 352 : 0')) 'no obsolete 352px hardcoded reset timeline'
Assert ($ergonomicsCode.Contains('ApplyStudioPaletteDock(false);')) 'restore default layout expands palette instead of retaining a collapsed column'
Assert ($ergonomicsCode.Contains('ClampStudioTimeline();')) 'reset clamps timeline to the available editor height'
Assert ($layoutCode.Contains('row.Height.Value >= MinimumStudioTimelineHeight()')) 'compact timeline height survives hide/show without a 192px hard-coded threshold'
$workspaceCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
Assert ($workspaceCode.Contains('if (MainColumns.Bounds.Width < 1120) FloatStudioPreview();')) 'compact layout reset floats preview instead of squeezing the editor'
$studioEntryCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/DiyStudioInline.cs'))
Assert (-not $studioEntryCode.Contains('if (!_studioPreviewAutoFloatPending) FloatStudioPreview();')) 'drawing workspace opens with unobstructed canvas'
Assert ($studioEntryCode.Contains('if (IsStudioPreviewFloating) DockStudioPreview();') -and $studioEntryCode.Contains('SelectStudioInspector(_studioUiState.InspectorTab)')) 'studio entry restores existing inspector preference without forcing an obstructing preview'
Assert ((Element 'StudioSymmetryEnabled').GetAttribute('Width') -eq '42') 'symmetry toggle is compact'
Assert ((Element 'StudioPixelPerfect').GetAttribute('Height') -eq '36' -and (Element 'StudioPixelPerfect').GetAttribute('Tag') -eq 'pixel-perfect') 'pixel-perfect remains a readable 36px setting control'
$origSprites = @('symmetry_off.png','symmetry_vertical.png','check_off.png','check_on.png','brush_circle.png','brush_square.png','brush_line.png')
foreach ($sprite in $origSprites) { Assert (Test-Path (Join-Path $ProjectRoot "Assets/LibreSpriteUI/$sprite")) "original LibreSprite sprite resource: $sprite" }
$symmetryToggle = Element 'StudioSymmetryEnabled'
Assert ($symmetryToggle.GetAttribute('Content') -eq ([string][char]0x5BF9+[char]0x79F0) -and $symmetryToggle.SelectSingleNode('.//*[local-name()="Image"]') -eq $null) 'compact symmetry toggle has no redundant icon'
Assert ((Element 'StudioSymmetryAxisButton').GetAttribute('Click') -eq 'StudioSymmetryAxis_Click') 'axis setting is exposed directly in symmetry context'
$styles = $host.SelectNodes('//*[local-name()="Style"]')
$drawingState = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioDrawingOptions.cs'))
$toolbarCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
Assert ($drawingState.Contains('ApplyStudioOptionToggle(StudioSymmetryEnabled, state.SymmetryEnabled)')) 'native symmetry checked state is initialized by current code'
Assert ((Element 'StudioPixelPerfect').LocalName -eq 'CheckBox' -and (Element 'StudioPixelPerfect').HasAttribute('AutomationProperties.Name') -and $drawingState.Contains('ApplyStudioOptionToggle(StudioPixelPerfect, state.PixelPerfect)')) 'labelled pixel-perfect checkbox remains accessible and reflects native checked state'
Assert ($drawingState.Contains('bridge.SendAsync("setting", $"symmetry-x=') -and $drawingState.Contains('bridge.SendAsync("setting", $"symmetry-y=')) 'axis edits use native document coordinates'
Assert ($drawingState.Contains('x.Value = width / 2; y.Value = height / 2;')) 'axis reset uses the real canvas center'
$brushShape = Element 'StudioBrushShape'
Assert ($brushShape.GetAttribute('Width') -eq '112') 'original brush sprite and readable name occupy the compact brush row'
Assert ((Element 'StudioBrushShapeIcon').GetAttribute('Source').Contains('brush_circle.png')) 'original brush pictogram appears alongside selected brush name'
Assert ((Element 'StudioBrushShapeButton').GetAttribute('Width') -eq '34') 'brush type uses 34px icon control'
Assert ((Element 'StudioBrushShape').GetAttribute('IsVisible') -eq 'False') 'redundant 112px brush type dropdown hidden'
$brushOptions = $brushShape.SelectNodes('./*[local-name()="ComboBoxItem"]')
Assert ($brushOptions.Count -eq 3) 'all three native brush shapes remain selectable'
foreach($choice in $brushOptions) { Assert (-not [string]::IsNullOrEmpty($choice.GetAttribute('Content'))) 'selected brush name never renders blank' }
$drawCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioDrawingOptions.cs'))
Assert ($drawCode.Contains('SyncStudioBrushShapeIcon();')) 'brush sprite follows the actual native tool setting'
$skinIcons = @('ink_simple','ink_alpha_compositing','ink_copy_color','ink_lock_alpha','ink_shading',
    'selection_replace','selection_replace_selected','selection_add','selection_add_selected','selection_subtract','selection_subtract_selected',
    'symmetry_off','symmetry_horizontal','symmetry_vertical','symmetry_diagonal_45','symmetry_diagonal_135',
    'symmetry_rotation_180','symmetry_rotation_90','symmetry_options')
foreach ($skinIcon in $skinIcons) {
    Assert (Test-Path (Join-Path $ProjectRoot "Assets/LibreSpriteUI/$skinIcon.png")) "original LibreSprite atlas glyph $skinIcon"
}
Assert ((Element 'StudioInkIconButton').SelectSingleNode('./*[local-name()="Image"]') -ne $null) 'native Ink pictogram is a clickable menu button'
$nativeSymmetryValues = @('0','1','2','4','8','16','32')
$nativeSymmetryNames = @('None','Horizontal','Vertical','Diagonal45','Diagonal135','Rotate180','Rotate90')
for ($i=0; $i -lt $nativeSymmetryValues.Count; $i++) {
    $btn = Element ("StudioSymmetry" + $nativeSymmetryNames[$i])
    Assert ($btn.GetAttribute('Tag') -eq $nativeSymmetryValues[$i]) "symmetry native bit value preserved for $($nativeSymmetryNames[$i])"
    Assert ($btn.GetAttribute('Width') -eq '34' -and $btn.GetAttribute('Click') -eq 'StudioSymmetryModeIcon_Click') 'all symmetry pictograms are real working actions'
    Assert ($btn.SelectSingleNode('./*[local-name()="Image"]') -ne $null) 'native symmetry glyph is used'
}
foreach ($name in @('Replace','Add','Subtract')) {
    $btn = Element ("StudioSelection" + $name)
    Assert ($btn.GetAttribute('Click') -eq 'StudioSelectionModeIcon_Click') 'native selection mode icon has a click command'
    Assert ($btn.SelectSingleNode('./*[local-name()="Image"]') -ne $null) 'selection mode has original icon'
}
Assert ((Element 'StudioSelectionMode').GetAttribute('IsVisible') -eq 'False') 'redundant selection text dropdown removed from visual UI'
$contextCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioDrawingOptions.cs'))
Assert ($contextCode.Contains('SyncStudioInkIcon();')) 'Ink glyph follows native selected mode'
Assert ($contextCode.Contains('(_studioUiState.SymmetryFlags & 15) ^ flag')) 'multiple original symmetry axes may combine instead of incorrectly replacing one another'
Assert ($contextCode.Contains('symmetry-mode=')) 'symmetry icons send original native setting'
Assert ((Element 'StudioInkType').GetAttribute('IsVisible') -eq 'False') 'no duplicated Ink text selector beside native Ink menu'
$inkMore = Element 'StudioInkMoreButton'
Assert ($inkMore.GetAttribute('Click') -eq 'StudioContextMenu_Click' -and $inkMore.GetAttribute('Content') -eq ([string][char]0x22EF)) 'native ContextBar ellipsis opens real Ink menu'
$inkProps = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioProperties.cs'))
Assert ($inkProps.Contains('StudioInkMoreButton.ContextMenu=Make("ink");')) 'Ink more menu is sourced from LibreSprite native context menu'
$toolbarOrder = $host.OuterXml
$brushPos = $toolbarOrder.IndexOf('x:Name="StudioBrushExtraOptions"')
$inkPos = $toolbarOrder.IndexOf('x:Name="StudioInkPanel"')
$pixelPos = $toolbarOrder.IndexOf('x:Name="StudioPixelPerfect"')
$symmetryPos = $toolbarOrder.IndexOf('x:Name="StudioSymmetryOptions"')
$morePos = $toolbarOrder.IndexOf('x:Name="StudioInkMoreButton"')
Assert ($brushPos -gt 0 -and $brushPos -lt $inkPos -and $inkPos -lt $pixelPos -and $pixelPos -lt $symmetryPos -and $symmetryPos -lt $morePos) 'native context toolbar order: brush, Ink, pixel perfect, symmetry modes, more'
$statusBar = Element 'StudioStatusBar'
Assert ($statusBar.GetAttribute('ColumnDefinitions') -eq '*,Auto,Auto,Auto,Auto,Auto,Auto') 'bottom status uses native left-info / right-frame-and-zoom layout'
Assert (-not $statusBar.OuterXml.Contains('Tag="out"') -and -not $statusBar.OuterXml.Contains('Tag="in"')) 'wheel and zoom percentage replace redundant clickable +/- buttons'
Assert ((Element 'StudioZoomValue').GetAttribute('Grid.Column') -eq '5') 'zoom percentage sits at far right like native status bar'
Assert ((Element 'StudioPixelGrid').GetAttribute('Tag') -eq 'pixel-grid' -and (Element 'StudioPixelGrid').HasAttribute('AutomationProperties.Name')) 'pixel-grid retains accessible native toggle'
Assert ((Element 'StudioContextInfo').GetAttribute('Grid.Column') -eq '0') 'status/context information stays at far left'
Assert ((Element 'StudioFrameInfo').GetAttribute('Grid.Column') -eq '3') 'frame count shares right-side native status controls'
Assert ((Element 'StudioQuickColorExpander').GetAttribute('Header') -eq '') 'color selector uses native no-heading layout'
Assert ($statusBar.GetAttribute('MinHeight') -eq '24') 'status bar keeps the native-like compact 24px height'
foreach ($name in @('StudioZoomValue','StudioPixelGrid','StudioOnionSkin')) {
    $element = Element $name
    Assert (($element.GetAttribute('Classes') -split '\s+') -contains 'studio-compact') "status item uses compact button template: $name"
    Assert ([int]$element.GetAttribute('MinWidth') -ge 48) "labelled status item reserves legible horizontal space: $name"
    Assert ($element.GetAttribute('Padding') -in @('0','8,0')) "status item retains symmetric compact padding: $name"
}
$canvas=Element 'StudioEditorFrame'
$tools=Element 'StudioToolRail'
Assert ($palette.GetAttribute('Grid.Column') -eq '0') "palette left of canvas"
Assert ($palette.ParentNode -eq $work) "LibreSprite palette is a top-level full-height studio column"
Assert ($palette.GetAttribute('Grid.RowSpan') -eq '3') "palette spans canvas, splitter and timeline heights"
Assert ($timeline.ParentNode -eq $work -and $timeline.GetAttribute('Grid.Column') -eq '2') "timeline stays to the right of the palette"
Assert ((Element 'StudioCanvasWorkspace').ParentNode -eq $work) "canvas and full-height palette are siblings"
Assert ((Element 'StudioFramePreviewToggle').GetAttribute('IsVisible') -eq 'False') "thumbnail toggle absent from compact transport bar"
foreach ($transportName in @('StudioFirstFrame','StudioPreviousFrame','StudioPlayFrame','StudioNextFrame','StudioLastFrame')) {
    $transport = Element $transportName
    Assert ($transport.GetAttribute('Width') -eq '20' -and $transport.GetAttribute('Height') -eq '20') "compact native-size playback button $transportName"
}
Assert ($canvas.GetAttribute('Grid.Column') -eq '2') "canvas in central workspace"
Assert ($tools.GetAttribute('Grid.Column') -eq '4') "toolbar at right of canvas"
$toolList=Element 'StudioTools'
$toolPreview=Element 'StudioPreviewToggleButton'
Assert ($toolList.LocalName -eq 'StackPanel' -and $toolList.GetAttribute('Orientation') -eq 'Vertical') 'native toolbar remains one fixed vertical tool column'
Assert ($toolPreview.ParentNode.ParentNode -eq $tools -and $toolPreview.GetAttribute('Grid.Row') -eq '1') 'preview toggle stays at bottom of the native toolbar, never inside status bar'
Assert ($toolPreview.GetAttribute('Width') -eq '44' -and $toolPreview.GetAttribute('Height') -eq '44') 'bottom preview button matches scalable toolbar size'
Assert (-not $statusBar.OuterXml.Contains('StudioPreviewToggleButton')) 'no redundant preview toggle in footer'
foreach($extra in @('StudioFrameBody','StudioCelMatrix','StudioFrameNavigation','StudioMainMenu','StudioToolGroupButton','StudioPreviewToggleButton','StudioFloatPreviewButton','StudioTryOnPreviewGrid','OutfitDetails','StudioPublishFlyoutButton')) {
    $null = Element $extra
}
$floating = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioFloatingPreview.cs'))
Assert ($floating.Contains('dockHost.Children.Remove(preview)')) "floating preview reuses existing controls"
Assert ($floating.Contains('DockStudioPreviewCore')) "floating preview returns to dock"
$paletteXaml = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml'))
Assert ((Element 'StudioPalette').LocalName -eq 'WrapPanel' -and $workspaceCode.Contains('Math.Clamp(_studioUiState.PaletteSize, 24, 48)') -and $workspaceCode.Contains('Width = swatchSize') -and $workspaceCode.Contains('Height = swatchSize')) 'palette wraps responsive selectable 24–48px square colour cells'
Assert ($paletteXaml.Contains('ColumnDefinitions="128,8,*"')) 'left ColorBar default 128px, leaving maximal canvas width'
Assert ((Element 'StudioBackgroundHex').GetAttribute('Classes') -eq 'studio-color-hex') 'narrow color bar uses compact seven-character hex input'
$ergonomicsCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioErgonomics.cs'))
Assert (-not $ergonomicsCode.Contains('StudioQuickColorExpander.IsExpanded = false')) 'height resizing never auto-collapses LibreSprite lower color selector'
Assert ($ergonomicsCode.Contains('StudioQuickColorExpander.IsExpanded = true')) 'reset keeps lower color selector expanded'
$paletteDock = Element 'StudioPaletteDock'
$colorSelector = Element 'StudioQuickColorShell'
Assert ($colorSelector.GetAttribute('Grid.Row') -eq '2') 'color selector is anchored at the bottom of the palette bar'
Assert ($colorSelector.ParentNode.GetAttribute('RowDefinitions') -eq 'Auto,*,Auto') 'palette has independent scroll and fixed color selector rows'
$paletteScroll = $paletteDock.SelectSingleNode('./*[local-name()="Grid"]/*[local-name()="ScrollViewer"]')
Assert ($null -ne $paletteScroll) 'palette swatches have their own scroll viewport'
Assert ($null -ne $paletteScroll.SelectSingleNode('.//*[@x:Name="StudioPalette"]',$manager)) 'palette swatches stay in scroll region above selector'
$backgroundHex = Element 'StudioBackgroundHex'
Assert ($null -ne $backgroundHex) 'native background color can be edited without leaving color bar'
$nativeColorBar = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\ui\color_bar.cpp'))
Assert ($nativeColorBar.Contains('m_paletteView.setColumns(8)')) "Native LibreSprite palette has eight columns"
Assert ($paletteXaml.Contains('x:Name="StudioInkType"')) "Native Ink mode is exposed on YeGuo context bar"
Assert ($paletteXaml.Contains('x:Name="StudioSymmetryEnabled"')) "Native symmetry toggle is exposed on YeGuo context bar"
$code=[IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioLayout.cs'))
Assert ($code.Contains('StudioTimelineShell.IsVisible')) "timeline visibility remains independently managed"
Assert ($code.Contains('visible ? inspectorWidth : 0')) "floating preview releases hidden inspector width"
Assert ($code.Contains('double editorMinWidth = availableWidth > 1120 ? 480 : availableWidth > 880 ? 400 : 336')) "studio editor minimum width adapts to compact windows"
Assert ($code.Contains('availableWidth - editorMinWidth - 16')) "inspector width is constrained by remaining workspace width"
Assert ($code.Contains('RowDefinitions[4].ActualHeight')) "timeline height reserves dedicated status bar"
Assert ($code.Contains('AddLayoutReset(StudioPaletteSplitter')) "palette split can reset to original width"
Assert ($code.Contains('DefaultStudioTimelineHeight()')) "timeline default depends on available window height"
Assert ($code.Contains('ApplyResponsiveStudioTimeline()')) "responsive timeline layout wired"
Assert ($code.Contains('_studioUiState.TimelineUserSized = true')) "manual timeline splitter height is preserved"
Assert ($code.Contains('StudioTimelineSplitter.PointerReleased')) "native time-axis splitter drag is tracked"
Assert ($code.Contains('ApplyStudioToolbarSide(bool left)')) "native toolbar left-right alternating layout exists"
Assert ($code.Contains('Grid.SetColumn(StudioToolRail')) "toolbar moves between native side placeholders"
Assert ($code.Contains('AddLayoutReset(StudioToolSplitter, () => ApplyStudioToolbarSide')) "reset respects swapped toolbar"
$commands = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
Assert ($commands.Contains('case "AlternateToolbar": ApplyStudioToolbarSide')) "native toolbar alternate command wired"
foreach ($extension in @('newTemplate.Click += ExportLibreSpriteTemplate_Click','resourceCenter.Click += ResourceCenter_Click','open.Click += StudioImport_Click','_studioGenerateActionsMenuItem.Click += GenerateStudioActions_Click','_studioPublishMenuItem.Click += ExportAndTryOnLibreSprite_Click')) {
    Assert ($commands.Contains($extension)) "YeGuo extension remains available in its File, Material or Workspace menu"
}
Assert ($commands.Contains('StudioMainMenu.Items.Add(materialMenu)') -and $commands.Contains('materialMenu.Items.Add(_studioPublishMenuItem)')) 'material commands have a dedicated menu'
$binary = Join-Path $ManagedOutput 'YeGuo.P.exe'
Assert (Test-Path $binary) "compiled Release binary exists"
Write-Output 'PASS: LibreSprite top tabs/context, canvas palette/tool hierarchy, independent status bar, timeline and floating preview are wired in YeGuo XAML.'
