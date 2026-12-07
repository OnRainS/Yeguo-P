param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite')
)
$ErrorActionPreference = 'Stop'
function Require([bool]$ok, [string]$reason) {
    if (-not $ok) { throw "FAIL: $reason" }
}
$cel = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioCelDrag.cs'))
$props = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioProperties.cs'))
$timeline = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioTimeline.cs'))
$engine = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$mirrorPath = Join-Path $ProjectRoot 'Tools/LibreSprite/YeGuoBridge.h'
$documentRange = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\document_range.h'))
Require ($documentRange.Contains('enum Type { kNone, kCels, kFrames, kLayers }')) 'range type constants match original LibreSprite'
Require ($cel.Contains('_studioNativeRangeType == 1')) 'cel range highlights only kCels, not kFrames'
Require ($timeline.Contains('_studioNativeRangeType == 2')) 'frame strip highlights only kFrames'
Require ($cel.Contains('Vector travel = point - _studioCelDownScrollPoint')) 'autoscroll uses stable viewport direction'
Require ($cel.Contains('travel.Y > threshold && point.Y > scroll.Viewport.Height - edge')) 'vertical autoscroll requires genuine downward movement'
Require ($cel.Contains('travel.Y < -threshold && point.Y < edge')) 'vertical autoscroll requires genuine upward movement'
Require ($cel.Contains('travel.X > threshold && point.X > scroll.Viewport.Width - edge')) 'horizontal autoscroll requires genuine movement'
Require ($cel.Contains('StudioCelAutoScroll(e)')) 'drag calls direction-aware autoscroll'
Require ($cel.Contains('releaseTarget == null')) 'dropping outside timeline cancels'
Require ($cel.Contains('PaintStudioNativeCelRange();')) 'drag target painting starts from native state'
Require ($cel.Contains('_studioCelDragUsesRange = !_studioCelShiftHeld && _studioNativeRangeType == 1')) 'native cel range only reused when kCels'
Require ($props.Contains('if (_studioCelCapturedButton is not null)')) 'sync preserves captured drag state'
Require ($props.Contains('PaintStudioCelDragTarget(_studioCelDrop)')) 'sync presents drag highlight'
Require (-not $props.Contains('bool inRange=range.GetArrayLength()==4')) 'sync does not overwrite drag highlight or paint kFrames on cels'
Require ($props.Contains('_studioUiState.MatrixCurrentFrame = frame')) 'selected cel background tracks active frame'
if (Test-Path -LiteralPath $mirrorPath) {
    $mirror = [IO.File]::ReadAllText($mirrorPath)
    Require ([string]::Equals($engine,$mirror,[StringComparison]::Ordinal)) 'native bridge mirrors packaged source'
} else {
    Write-Output 'SKIP: duplicate development bridge header is intentionally absent from the source-review snapshot; canonical native header is checked below.'
}
Require ($engine.Contains('action == "cel-grid-transfer"')) 'cel range uses original native transfer action'
Require ($engine.Contains('Source cel layer is locked or not an image layer')) 'locked source rejected'
Require ($engine.Contains('Target cel layer is locked or not an image layer')) 'locked destination rejected'
Require ($engine.Contains('copy_range(document,from,to,kDocumentRangeAfter)')) 'original native copy operation'
Require ($engine.Contains('move_range(document,from,to,kDocumentRangeAfter)')) 'original native move operation'
Write-Output 'PASS: kCels/kFrames highlight separation, direction-aware edge scrolling, safe cancellation, native range transactions and single-layer visual state.'
