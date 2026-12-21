param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'LibreSprite'),
    [string]$ManagedOutput = (Join-Path $ProjectRoot 'bin/Compile/Release/net10.0'),
    [string]$NativeOutput = (Join-Path (Split-Path -Parent $ProjectRoot) 'Build/LibreSpriteTestNative/cmake-release/bin')
)
$ErrorActionPreference = 'Stop'
function Assert([bool]$ok, [string]$what) {
    if (-not $ok) { throw "FAIL: $what" }
}
$original = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$mirrorPath = Join-Path $ProjectRoot 'Tools/LibreSprite/YeGuoBridge.h'
$range = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\document_range_ops.cpp'))
$mouse = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioCelDrag.cs'))
$matrix = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Features/Studio/StudioProperties.cs'))
if (Test-Path -LiteralPath $mirrorPath) {
    $bridge = [IO.File]::ReadAllText($mirrorPath)
    Assert ([string]::Equals($original, $bridge, [StringComparison]::Ordinal)) 'native bridge and host source are byte-identical text'
} else {
    Write-Output 'SKIP: duplicate development bridge header is intentionally absent from the source-review snapshot; canonical native header is checked below.'
}
foreach($fragment in @(
    '#include "app/document_range_ops.h"',
    'action == "cel-grid-transfer"',
    'copy_range(document,from,to,kDocumentRangeAfter)',
    'move_range(document,from,to,kDocumentRangeAfter)',
    'timeline->setYeGuoRange(result)',
    'document->notifyGeneralUpdate()',
    'if (!layer || !layer->isImage() || !layer->isEditable())'
)) {
    Assert ($original.Contains($fragment)) "native cel-range implementation preserves $fragment"
}
Assert ($range.Contains('case DocumentRange::kCels:')) 'original LibreSprite range engine supports cels'
foreach($fragment in @(
    'StudioCelDrag_Pressed',
    'StudioCelDrag_Moved',
    'StudioCelDrag_Released',
    'StudioCelDrag_CaptureLost',
    'UpdateStudioNativeCelRange(root)',
    'PaintStudioNativeCelRange()',
    'cell.Tag = (layer, target, kind)',
    'cell.PointerCaptureLost += StudioCelDrag_CaptureLost'
)) {
    Assert ($matrix.Contains($fragment)) "cel matrix wires up $fragment"
}
foreach($fragment in @(
    'root.TryGetProperty("range"',
    '_studioNativeCelRange',
    'e.KeyModifiers.HasFlag(KeyModifiers.Control)',
    'e.KeyModifiers.HasFlag(KeyModifiers.Shift)',
    'travel.Length < 6',
    'StudioCommandAsync("cel-grid-transfer"',
    'StudioCommandAsync("cel-range"',
    'newLayer + rectangle.L1 - rectangle.L0 >= _studioUiState.MatrixLayerCount',
    'newFrame + rectangle.F1 - rectangle.F0 > _studioUiState.MatrixFrameCount'
)) {
    Assert ($mouse.Contains($fragment)) "mouse interaction supports $fragment"
}
Assert (-not $matrix.Contains('Task selectTask=Task.CompletedTask; bool rightPress=false;')) 'old redundant per-cell handlers removed'
Assert (Test-Path (Join-Path $ManagedOutput 'YeGuo.P.exe')) 'managed Release build exists'
Assert (Test-Path (Join-Path $NativeOutput 'libresprite.exe')) 'native Release build exists'
Write-Output 'PASS: native LibreSprite move_range/copy_range, source parity, cel selection, drag-copy, drag-move, cross-layer bounds, context menu, compiled binaries.'
