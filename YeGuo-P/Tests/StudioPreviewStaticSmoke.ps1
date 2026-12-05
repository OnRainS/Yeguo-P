param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'YeGuo-LibreSprite')
)
$ErrorActionPreference = 'Stop'
function Require([bool]$test, [string]$description) {
    if (-not $test) { throw "FAIL: $description" }
}
$xamlText = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml'))
$main = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'StudioFloatingPreview.cs'))
$interaction = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'StudioPreviewInteraction.cs'))
$bridgeHost = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Tools\LibreSprite\YeGuoBridge.h'))
$bridgeNative = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$workspace = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'StudioWorkspace.cs'))
$studio = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'DiyStudioInline.cs'))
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
Require ($main.Contains('dockHost.Children.Remove(InspectorMainScroll)')) 'reuse actual preview, not duplicate'
Require ($main.Contains('_studioPreviewDockHost.Children.Add(InspectorMainScroll)')) 'restore original preview host on dock'
Require ($main.Contains('floatingWindow.Closed +=')) 're-dock after floating preview close'
Require ($main.Contains('window.Close()')) 'floating window can close'
Require ($main.Contains('CanResize = true')) 'floating window resize'
Require ($main.Contains('WindowStartupLocation')) 'floating position preserved'
Require ($interaction.Contains('PointerWheelEventArgs')) 'native preview zoom'
Require ($interaction.Contains('PointerCaptureLostEventArgs')) 'native preview pan capture'
Require ($bridgeNative.Contains('void updatePreview(UIContext* ctx)')) 'native preview renderer'
Require ($bridgeNative.Contains('preview-play')) 'independent preview animation'
Require ([string]::Equals($bridgeHost, $bridgeNative, [StringComparison]::Ordinal)) 'host/native bridge headers in sync'
Require ($workspace.Contains('if (text2 == "TogglePreview")')) 'original toggle-preview command preserved'
Require ($workspace.Contains('CloseStudioDocumentAsync(all: true)')) 'close-all has safe host path'
Require ($studio.Contains('if (IsStudioPreviewFloating) DockStudioPreview();')) 'enter drawing mode without auto-floating a preview over the canvas'
Require (-not $studio.Contains('if (!_studioPreviewAutoFloatPending) FloatStudioPreview();')) 'existing documents no longer force a floating preview'
Require ($studio.Contains('if (IsStudioPreviewFloating) DockStudioPreview();')) 'entry restores a clean canvas without losing preview controls'Require ($main.Contains('toolRailReservation')) 'reserve tool rail so floating preview does not cover tools'
Require ($main.Contains('if (IsStudioPreviewFloating)')) 'manual preview toggle still docks and undocks preview'
Require ($xamlText.Contains('MaxWidth="1320" HorizontalAlignment="Stretch" ColumnDefinitions="*,320" ColumnSpacing="24"')) 'welcome screen uses a balanced lesson/actions two-column layout'
Require ($xamlText.Contains('x:Name="StudioFrameCommandRow" ColumnDefinitions="Auto,Auto,*,Auto,Auto,Auto"')) 'frame transport, duration, frame actions, collapse occupy one shared row'
Require ($studio.Contains('DockStudioPreview();')) 'dock before leaving studio'
$compiled = Join-Path $ProjectRoot 'bin\Release\net10.0\YeGuo.UI.Prototype.exe'
Require (Test-Path $compiled) 'Release program exists'
Write-Output "PASS: Native/host preview protocol, LibreSprite preview controls, floating/docking lifecycle, source markup, release output."
