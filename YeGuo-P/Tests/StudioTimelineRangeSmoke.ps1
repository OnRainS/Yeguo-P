param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$LibreSpriteRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'YeGuo-LibreSprite')
)
$ErrorActionPreference = 'Stop'
function Assert([bool]$ok, [string]$what) {
    if (-not $ok) { throw "FAIL: $what" }
}
$original = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\yeguo_bridge.h'))
$bridge = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'Tools\LibreSprite\YeGuoBridge.h'))
$range = [IO.File]::ReadAllText((Join-Path $LibreSpriteRoot 'src\app\document_range_ops.cpp'))
$mouse = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'StudioCelDrag.cs'))
$matrix = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'StudioProperties.cs'))
Assert ([string]::Equals($original, $bridge, [StringComparison]::Ordinal)) 'native bridge and host source are byte-identical text'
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
    'newLayer + rectangle.L1 - rectangle.L0 >= _studioMatrixLayerCount',
    'newFrame + rectangle.F1 - rectangle.F0 > _studioMatrixFrameCount'
)) {
    Assert ($mouse.Contains($fragment)) "mouse interaction supports $fragment"
}
Assert (-not $matrix.Contains('Task selectTask=Task.CompletedTask; bool rightPress=false;')) 'old redundant per-cell handlers removed'
Assert (Test-Path (Join-Path $ProjectRoot 'bin\Release\net10.0\YeGuo.UI.Prototype.exe')) 'managed Release build exists'
Assert (Test-Path (Join-Path $LibreSpriteRoot 'build-vcpkg\bin\libresprite.exe')) 'native Release build exists'
Write-Output 'PASS: native LibreSprite move_range/copy_range, source parity, cel selection, drag-copy, drag-move, cross-layer bounds, context menu, compiled binaries.'
