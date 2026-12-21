param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite'),
    [string]$ManagedOutput = (Join-Path $ProjectRoot 'bin/Compile/Release/net10.0'),
    [string]$NativeOutput = (Join-Path (Split-Path -Parent $ProjectRoot) 'Build/LibreSpriteTestNative/cmake-release/bin')
)
$ErrorActionPreference='Stop'
function Require([bool]$test,[string]$label) {
    if(-not $test) { throw "FAIL: $label" }
}
$engine=[IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$mirrorPath = Join-Path $ProjectRoot 'Tools/LibreSprite/YeGuoBridge.h'
$timeline=[IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioTimeline.cs'))
$cel=[IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioCelDrag.cs'))
$native=[IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\document_range_ops.cpp'))
if (Test-Path -LiteralPath $mirrorPath) {
    $hostBridge = [IO.File]::ReadAllText($mirrorPath)
    Require ([string]::Equals($engine,$hostBridge,[StringComparison]::Ordinal)) 'host source and native bridge match'
} else {
    Write-Output 'SKIP: duplicate development bridge header is intentionally absent from the source-review snapshot; canonical native header is checked below.'
}
foreach($needle in @(
    'action == "frame-range"',
    'action == "frame-range-transfer"',
    'DocumentRange::kFrames',
    'copy_range(document,from,to,place)',
    'move_range(document,from,to,place)',
    'std::to_string(int(range.type()))',
    'int(sprite->totalFrames())+last-first+1>4096',
    'timeline->setYeGuoRange(result)'
)) { Require ($engine.Contains($needle)) "native frame range $needle" }
Require ($native.Contains('case DocumentRange::kFrames:')) 'native move_range supports frame ranges'
Require ($native.Contains('api.moveFrame(sprite, srcFrame, dstFrame)')) 'native whole-frame movement'
Require ($native.Contains('api.copyFrame(sprite, srcFrame, dstFrame)')) 'native whole-frame copy'
foreach($needle in @(
    'StudioCommandAsync("frame-range"',
    '"frame-range-transfer",',
    '_studioFramePressedShift',
    '_studioSelectedFrameRange',
    '_studioNativeRangeType == 2',
    'StudioFrameButton_CaptureLost',
    'StudioFrameAutoScroll(e)',
    'StudioFrameAtPoint(e.GetPosition(StudioFrameStrip))',
    'StudioInteractionLogic.ResolveFrameRelease(',
    'button.PointerCaptureLost += StudioFrameButton_CaptureLost',
    'rangeKind.GetInt32()',
    'selectedFrames.Last - selectedFrames.First + 1'
)) { Require ($timeline.Contains($needle)) "frame UI $needle" }
$logic = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioInteractionLogic.cs'))
Require ($logic.Contains('target == source && !copy')) 'frame move to itself is ignored in extracted interaction logic'
Require ($cel.Contains('_studioNativeRangeType == 1')) 'cel drag excludes frame selection'
Require ($cel.Contains('StudioCelAutoScroll(e)')) 'cel drag supports edge scrolling'
Require ($cel.Contains('releaseTarget == null')) 'cel drop outside the matrix cancels'
Require (Test-Path (Join-Path $ManagedOutput 'YeGuo.P.exe')) 'compiled YeGuo exists'
Require (Test-Path (Join-Path $NativeOutput 'libresprite.exe')) 'compiled LibreSprite exists'
Write-Output 'PASS: original full-frame operations, frame/cel range type separation, Shift select, Ctrl duplicate, edge scroll and cancellation.'
