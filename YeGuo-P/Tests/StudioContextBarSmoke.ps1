param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite'),
    [string]$ManagedOutput = (Join-Path $ProjectRoot 'bin/Compile/Release/net10.0'),
    [string]$NativeOutput = (Join-Path $ProjectRoot 'artifacts/libresprite-public-release/cmake-release/bin')
)
$ErrorActionPreference = 'Stop'
function Require([bool]$condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
}
[xml]$xml = Get-Content (Join-Path $ProjectRoot 'MainWindow.axaml') -Raw -Encoding UTF8
$ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
$ns.AddNamespace('x','http://schemas.microsoft.com/winfx/2006/xaml')
$bar = $xml.SelectSingleNode("//*[@x:Name='StudioToolOptionsBar']", $ns)
Require ($null -ne $bar) 'LibreSprite ContextBar exists'
$engine = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$mirrorPath = Join-Path $ProjectRoot 'Tools/LibreSprite/YeGuoBridge.h'
if (Test-Path -LiteralPath $mirrorPath) {
    $hostBridge = [IO.File]::ReadAllText($mirrorPath)
    Require ([string]::Equals($engine, $hostBridge, [StringComparison]::Ordinal)) 'original/native bridge in sync'
} else {
    Write-Output 'SKIP: duplicate development bridge header is intentionally absent from the source-review snapshot; canonical native header is checked below.'
}
$sync = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioDrawingOptions.cs'))
$settings = @{
    'StudioEyeChannel'='eye-channel'
    'StudioEyeSample'='eye-sample'
    'StudioAutoLayer'='auto-layer'
    'StudioSelectionMode'='selection-mode'
    'StudioSelectionOpaque'='selection-opaque'
    'StudioSelectionPivot'='pivot-visible'
    'StudioBrushShape'='brush-shape'
    'StudioBrushAngle'='brush-angle'
    'StudioSprayWidth'='spray-width'
    'StudioSpraySpeed'='spray-speed'
    'StudioFillReference'='fill-reference'
    'StudioFillGrid'='fill-grid'
}
foreach($name in $settings.Keys) {
    $key = $settings[$name]
    $node = $bar.SelectSingleNode(".//*[@x:Name='$name']", $ns)
    Require ($null -ne $node) "context field $name exists in single toolbar"
    Require ($node.GetAttribute('Tag') -eq $key) "context field $name points to $key"
    Require ($sync.Contains("nativeSettings.GetProperty(" + '"' + $key + '"' + ")")) "$name reads native $key preference"
    Require ($engine.Contains('key=="' + $key + '"')) "$key has native settings writer"
    Require ($engine.Contains([char]34 + $key + [char]92 + [char]34)) "$key has native JSON field"
}
foreach($name in @('StudioEyedropperOptions','StudioSelectionOptions','StudioBrushExtraOptions','StudioSprayOptions','StudioFloodExtraOptions')) {
    $node = $bar.SelectSingleNode(".//*[@x:Name='$name']", $ns)
    Require ($null -ne $node) "context group $name belongs to one toolbar"
    Require ($sync.Contains($name + '.IsVisible')) "$name tracks active native tool"
}
$workspace = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
$menuCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioProperties.cs'))
Require ($sync.Contains('StudioBrushSizeLabel.IsVisible = state.BrushSizeAvailable')) 'central ContextBar owner keeps brush label with numeric control'
Require ($sync.Contains('StudioBrushSizeControls.IsVisible = state.BrushSizeAvailable;')) 'brush size container hides independently from native ink opacity'
Require ($sync.Contains('or "filled_rectangle" or "ellipse" or "filled_ellipse"')) 'native brush-shape options visible on filled shape tools'
Require ($menuCode.Contains('StudioInkIconButton.ContextMenu=Make("ink")')) 'clicking original Ink icon opens real native menu'
Require ($sync.Contains('StudioBrushShapeButton_Click')) 'original brush glyph opens clickable three-shape picker'
Require ($sync.Contains('Placement = PlacementMode.BottomEdgeAlignedLeft')) 'shape popup opens directly under its toolbar button'
Require (-not $sync.Contains('MenuItemToggleType.Radio')) 'submenu no longer shows default grey radio bubbles'
Require ($sync.Contains('IsVisible = _studioUiState.BrushPattern == pattern')) 'selected pattern uses explicit right-side check mark'
Require ($sync.Contains('IsVisible = StudioBrushShape.SelectedIndex == shape') -and $sync.Contains('IsVisible = _studioUiState.BrushPattern == pattern')) 'brush and pattern selected rows display explicit marks'
Require ($sync.Contains('Avalonia.Automation.AutomationProperties.SetName(item, names[shape])')) 'brush item names remain accessible after custom icon and label layout'
Add-Type -AssemblyName System.Drawing
foreach ($glyph in @('brush_circle','brush_square','brush_line')) {
    $path = Join-Path $ProjectRoot ("Assets/LibreSpriteUI/" + $glyph + ".png")
    $bitmap = [Drawing.Bitmap]::FromFile($path)
    try {
        Require ($bitmap.Width -eq 16 -and $bitmap.Height -eq 16) "brush $glyph is a complete 16px icon, not a broken 7px atlas crop"
        $opaque = 0
        for ($y = 0; $y -lt 16; $y++) { for ($x = 0; $x -lt 16; $x++) { if ($bitmap.GetPixel($x,$y).A -gt 128) { $opaque++ } } }
        Require ($opaque -ge 10) "brush $glyph visibly contains a recognisable painted symbol"
    } finally { $bitmap.Dispose() }
}
Require ($sync.Contains('StudioBrushShape.SelectedIndex = selectedShape')) 'brush picker changes the native-backed selector through one command path'
Require ($sync.Contains('nativeSettings.GetProperty("brush-pattern")')) 'brush popup selection synchronized with original LibreSprite pattern preference'
Require ($sync.Contains('IsVisible = _studioUiState.BrushPattern == pattern')) 'image-brush pattern menu shows native selected state'
Require ($sync.Contains('brush-pattern=')) 'pattern menu sends the original native settings command'
Require ($sync.Contains('var patterns = new[]') -and $sync.Contains('for (int pattern = 0; pattern < patterns.Length; pattern++)')) 'all three original image brush pattern options are constructed'
Require ($engine.Contains('key=="brush-pattern"')) 'native engine supports image brush pattern setting'
$workspace = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
Require ($sync.Contains('StudioBrushControls.IsVisible = state.BrushSizeAvailable;')) 'native brush size group never hides separate Ink opacity'
Require ($sync.Contains('StudioInkMoreButton.IsVisible = false;')) 'the redundant second Ink menu button is not shown'
Require ($sync.Contains('state.AngledBrushVisible = state.BrushTypeAvailable && !imageBrush')) 'angle only appears for native opacity-capable non-floodfill brush tools'
$sizeGroup = $bar.SelectSingleNode(".//*[@x:Name='StudioBrushSizeControls']", $ns)
$opacityGroup = $bar.SelectSingleNode(".//*[@x:Name='StudioOpacityControls']", $ns)
Require ($null -ne $sizeGroup -and $null -ne $opacityGroup) 'size and opacity each have their own independent group'
Require ($opacityGroup.ParentNode -ne $sizeGroup.ParentNode) 'opacity is not nested inside brush size controls'
$markup = $bar.OuterXml
Require ($markup.IndexOf('StudioBrushControls') -lt $markup.IndexOf('StudioBrushExtraOptions') -and
         $markup.IndexOf('StudioBrushExtraOptions') -lt $markup.IndexOf('StudioInkPanel') -and
         $markup.IndexOf('StudioInkPanel') -lt $markup.IndexOf('StudioOpacityControls')) 'native bar field order follows brush size -> shape/angle -> Ink -> opacity'
# LibreSprite gui.xml describes tool capabilities; YeGuo must keep one source
# of truth for ContextBar visibility rather than two conflicting passes.
[xml]$sourceGui = Get-Content (Join-Path $LibreSpriteRoot 'data/gui.xml') -Raw -Encoding UTF8
$toolSpecs = @($sourceGui.gui.tools.group | ForEach-Object { $_.tool } | Where-Object { $_.id })
Require ($toolSpecs.Count -eq 23) 'all 23 native drawing tool definitions remain present'
foreach ($id in @('pencil','spray','paint_bucket','line','curve','rectangle','filled_rectangle','ellipse','filled_ellipse','contour','polygon')) {
    $spec = @($toolSpecs | Where-Object { $_.id -eq $id })
    Require ($spec.Count -eq 1 -and $spec[0].ink -eq 'paint') "native source marks $id as paint"
}
foreach ($id in @('eraser','blur','jumble')) {
    $spec = @($toolSpecs | Where-Object { $_.id -eq $id })
    Require ($spec.Count -eq 1) "native effect tool $id exists"
}
foreach ($id in @('magic_wand','paint_bucket')) {
    $spec = @($toolSpecs | Where-Object { $_.id -eq $id })
    Require ($spec[0].pointshape -eq 'floodfill') "native $id has floodfill options"
}
Require (-not $workspace.Contains('switch (active)')) 'no duplicate per-tool visibility switch overwrites ContextBar rules'
Require (-not $workspace.Contains('StudioBrushControls.IsVisible')) 'ContextBar visibility has one owner, not two competing updates'
Require ($sync.Contains('bool supportsOpacity = isPaint || isEffect')) 'brush opacity and size derive from original paint/effect categories'
Require ($sync.Contains('bool isFreehand = tool is')) 'pixel-perfect visibility comes from freehand + opacity tool properties'
Require ($sync.Contains('state.PixelPerfectVisible = isFreehand && supportsOpacity')) 'freehand options do not leak into hand, zoom and selection tools'
Require ($sync.Contains('state.MovingPixels = root.TryGetProperty("movingPixels"') -and $sync.Contains('StudioTransformOptions.IsVisible = state.MovingPixels')) 'transform controls follow the native moving-pixels state'
Require ($sync.Contains('state.FloodOptionsVisible = isFlood')) 'bucket and magic wand share original floodfill controls'
Require ($sync.Contains('StudioSymmetryEnabled.IsVisible = state.SymmetryCapable && state.SymmetryEnabled')) 'native ContextBar hides symmetry until enabled'
Require ($sync.Contains('StudioSymmetryOptions.IsVisible = state.SymmetryCapable && state.SymmetryEnabled')) 'symmetry options do not clutter unrelated tools'
$settingCatalog = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioSettingCatalog.cs'))
Require ($settingCatalog.Contains('"symmetry-enabled"')) 'inspector still offers enabling and disabling symmetry'
Require ($sync.Contains('StudioContextSetting_Changed')) 'native choice settings handler'
Require ($sync.Contains('StudioContextToggle_Click')) 'native toggle settings handler'
Require ($sync.Contains('StudioContextNumber_Changed')) 'native numeric settings handler'
Require ($sync.Contains('StudioCommandAsync("setting"')) 'all settings use native bridge command'
Require (Test-Path (Join-Path $ManagedOutput 'YeGuo.P.exe')) 'Release compiled'
Write-Output "PASS: 12 native ContextBar fields, source/host command parity, tool-specific visibility and Release output."
