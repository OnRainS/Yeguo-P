param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite'),
    [string]$ManagedOutput = (Join-Path $ProjectRoot 'bin/Compile/Release/net10.0'),
    [string]$NativeOutput = (Join-Path (Split-Path -Parent $ProjectRoot) 'Build/LibreSpriteTestNative/cmake-release/bin')
)
$ErrorActionPreference = 'Stop'
function Require([bool]$test, [string]$description) {
    if (-not $test) { throw "FAIL: $description" }
}
$xamlText = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml'))
$actorCode = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml.cs'))
Require ($xamlText.Contains('x:Name="MainActorPreviewButton"') -and $xamlText.Contains('Click="MainPreview_Click"')) 'explicit return to large actor'
Require ($actorCode.Contains('if (_showSmallDirection) return RenderActor();') -and -not $actorCode.Contains('_showSmallDirection || HasStudioActorPose')) 'pose frame never overrides selected actor size'
Require ($actorCode.Contains('SetActorPreviewMode(!(_showSmallDirection && _previewDirection == direction), direction)')) 'repeat direction click restores large actor'
$main = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioFloatingPreview.cs'))
$interaction = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioPreviewInteraction.cs'))
$mirrorPath = Join-Path $ProjectRoot 'Tools/LibreSprite/YeGuoBridge.h'
$bridgeNative = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$workspace = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioWorkspace.cs'))
$studio = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/DiyStudioInline.cs'))
[xml]$markup = $xamlText
Require ($null -ne $markup) 'MainWindow.axaml parses as XML'
foreach($id in @(
    'StudioNativePreviewView','StudioTryOnPreviewGrid',
    'StudioFloatPreviewButton','StudioPreviewToggleButton',
    'InspectorMainScroll','StudioNativePreviewImage',
    'StudioNativePreviewCanvas','Direction1','Direction3','Direction5','Direction7',
    'StudioPreviewPlayButton','StudioPublishFlyoutButton'
)){
    Require ($xamlText.Contains('x:Name="' + $id + '"')) "missing UI element $id"
}
Require ($main.Contains('new Control[] { StudioNativePreviewView, StudioTryOnPreviewGrid }') -and $main.Contains('dockHost.Children.Remove(preview)') -and $main.Contains('floatingHost.Children.Add(preview)')) 'move the existing native and try-on preview controls instead of creating duplicates'
Require ($main.Contains('_studioPreviewDockHost.Children.Add(preview)')) 'restore original preview host on dock'
Require ($main.Contains('floatingWindow.Closed +=')) 're-dock after floating preview close'
Require ($main.Contains('window.Close()')) 'floating window can close'
Require ($main.Contains('CanResize = true')) 'floating window resize'
Require ($main.Contains('WindowStartupLocation')) 'floating position preserved'
Require ($interaction.Contains('PointerWheelEventArgs')) 'native preview zoom'
Require ($interaction.Contains('PointerCaptureLostEventArgs')) 'native preview pan capture'
Require ($bridgeNative.Contains('void updatePreview(UIContext* ctx)')) 'native preview renderer'
Require ($bridgeNative.Contains('preview-play')) 'independent preview animation'
if (Test-Path -LiteralPath $mirrorPath) {
    $bridgeHost = [IO.File]::ReadAllText($mirrorPath)
    Require ([string]::Equals($bridgeHost, $bridgeNative, [StringComparison]::Ordinal)) 'host/native bridge headers in sync'
} else {
    Write-Output 'SKIP: duplicate development bridge header is intentionally absent from the source-review snapshot; canonical native header is checked below.'
}
Require ($workspace.Contains('if (text2 == "TogglePreview")')) 'original toggle-preview command preserved'
Require ($workspace.Contains('CloseStudioDocumentAsync(all: true)')) 'close-all has safe host path'
Require ($studio.Contains('if (IsStudioPreviewFloating) DockStudioPreview();')) 'enter drawing mode without auto-floating a preview over the canvas'
Require (-not $studio.Contains('if (!_studioPreviewAutoFloatPending) FloatStudioPreview();')) 'existing documents no longer force a floating preview'
Require ($studio.Contains('if (IsStudioPreviewFloating) DockStudioPreview();')) 'entry restores a clean canvas without losing preview controls'
Require ($main.Contains('toolRailReservation')) 'reserve tool rail so floating preview does not cover tools'
Require ($main.Contains('if (IsStudioPreviewFloating)')) 'manual preview toggle still docks and undocks preview'
Require ($xamlText.Contains('MaxWidth="360" HorizontalAlignment="Center" VerticalAlignment="Center"') -and $xamlText.Contains('Click="StudioNewDocument_Click"')) 'empty workbench has compact centered actions and blank canvas entry'
Require ($xamlText.Contains('x:Name="StudioFrameCommandRow" ColumnDefinitions="Auto,Auto,Auto,*,Auto,Auto"')) 'frame transport, duration, frame actions, collapse occupy one shared row'
Require ($studio.Contains('DockStudioPreview();')) 'dock before leaving studio'
$compiled = Join-Path $ManagedOutput 'YeGuo.P.exe'
Require (Test-Path $compiled) 'Release program exists'
Write-Output "PASS: Native/host preview protocol, LibreSprite preview controls, floating/docking lifecycle, source markup, release output."
