<#
.SYNOPSIS
    Pack a clean public Velopack release (Setup.exe, Full .nupkg, Direct.zip, releases.win-x64.json)
    for YeGuo P (Rust / Tauri 2). Excludes private bridge DLLs and UserData.
#>
param(
    [string]$Version = '0.3.0',
    [string]$RuntimeAssetsRoot = 'F:\Rust\YeGuoRustBuild\dev-sandbox\App',
    [switch]$IncludeBridge
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetRelease = 'F:\Rust\YeGuoRustBuild\target-ui\release'
$vpk = Join-Path $repoRoot 'Build\Tools\Velopack\vpk.exe'
$vpkNotice = Join-Path $repoRoot 'Build\Tools\Velopack\.store\vpk\1.2.161\vpk\1.2.161\vendor\THIRD_PARTY_NOTICES.md'
$icon = Join-Path $repoRoot 'apps\yeguo-p\src-tauri\icons\icon.ico'
$tempRoot = Join-Path $repoRoot "Build\Temp\pack-$Version"
$stage = Join-Path $tempRoot 'stage'
$out = Join-Path $tempRoot 'out'
$finalOut = Join-Path $repoRoot 'Build\Velopack\Releases'

if (-not (Test-Path $vpk)) { throw "Missing vpk.exe at $vpk" }
$pExe = Join-Path $targetRelease 'yeguo-p-tauri.exe'
$cExe = Join-Path $targetRelease 'yeguo-cef84.exe'
if (-not (Test-Path $pExe)) { throw "Missing $pExe; run .\scripts\build-dev.ps1 first" }
if (-not (Test-Path $cExe)) { throw "Missing $cExe; run .\scripts\build-dev.ps1 first" }

if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot }
New-Item -ItemType Directory -Force -Path $stage, $out | Out-Null

Write-Host "[1/4] Staging clean public Rust release v$Version..."
Copy-Item -Force $pExe (Join-Path $stage 'YeGuo.P.exe')
Copy-Item -Force $cExe (Join-Path $stage 'YeGuo.Cef84.exe')

if ($IncludeBridge) {
    $bridgeSrc = Join-Path $RuntimeAssetsRoot 'yeguo_light_bridge.dll'
    if (-not (Test-Path $bridgeSrc)) { throw "Missing bridge DLL at $bridgeSrc" }
    Copy-Item -Force $bridgeSrc (Join-Path $stage 'yeguo_light_bridge.dll')
    Write-Host '       Included compiled local bridge DLL (source remains private).'
}

foreach ($dir in @('Assets', 'Components', 'data', 'PicaTemplate')) {
    $src = Join-Path $RuntimeAssetsRoot $dir
    if (Test-Path $src) {
        Copy-Item -Recurse -Force $src (Join-Path $stage $dir)
    }
}

if (Test-Path $vpkNotice) {
    $noticeDir = Join-Path $stage 'ThirdParty\Notices\Velopack'
    New-Item -ItemType Directory -Force -Path $noticeDir | Out-Null
    Copy-Item -Force $vpkNotice (Join-Path $noticeDir 'THIRD_PARTY_NOTICES.md')
}

$setupCs = Join-Path $PSScriptRoot 'WindowsSetup.cs'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if ((Test-Path $setupCs) -and (Test-Path $csc)) {
    Write-Host '[1.5/4] Building lightweight YeGuo.Uninstall.exe...'
    $uninstaller = Join-Path $stage 'YeGuo.Uninstall.exe'
    & $csc /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /define:UNINSTALLER_ONLY `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        "/win32icon:$icon" "/out:$uninstaller" $setupCs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# Safety guard: ensure no logs, user data, or unintended bridge binaries ever leak
Get-ChildItem $stage -Recurse -File | Where-Object {
    $_.Name -match 'debug\.log$' -or $_.FullName -match '\\UserData\\' -or ((-not $IncludeBridge) -and $_.Name -match 'bridge')
} | ForEach-Object {
    throw "Refusing to pack forbidden private/runtime file: $($_.FullName)"
}

Write-Host "[2/4] Running vpk pack (v$Version)..."
& $vpk pack `
    -u YeGuoP `
    -v $Version `
    -p $stage `
    -e YeGuo.P.exe `
    -r win-x64 `
    -c win-x64 `
    --packTitle 'YeGuo P' `
    --icon $icon `
    --shortcuts Desktop,StartMenuRoot `
    -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$portableRedundant = Join-Path $out 'YeGuoP-win-x64-Portable.zip'
if (Test-Path $portableRedundant) { Remove-Item -Force $portableRedundant }

# Wrap Velopack's Setup.exe with the directory-picker bootstrapper (App/ + UserData/)
$setupExe = Join-Path $out 'YeGuoP-win-x64-Setup.exe'
$setupCs = Join-Path $PSScriptRoot 'WindowsSetup.cs'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if ((Test-Path $setupExe) -and (Test-Path $setupCs) -and (Test-Path $csc)) {
    Write-Host '[2.5/4] Wrapping Setup.exe with install directory picker...'
    $wrapped = Join-Path $tempRoot 'YeGuoSetupWrapped.exe'
    & $csc /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        "/win32icon:$icon" "/out:$wrapped" "/resource:$setupExe,payload" $setupCs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Move-Item -Force $wrapped $setupExe
}

Write-Host "[3/4] Creating flat portable archive YeGuoP-win-x64-Direct.zip..."
$directZip = Join-Path $out 'YeGuoP-win-x64-Direct.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $directZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "[4/4] Promoting release artifacts to $finalOut..."
New-Item -ItemType Directory -Force -Path $finalOut | Out-Null
foreach ($file in Get-ChildItem $out -File) {
    Copy-Item -Force $file.FullName (Join-Path $finalOut $file.Name)
}

Write-Host '--- PACKED ARTIFACTS ---'
Get-ChildItem $out -File | Select-Object Name, Length | Format-Table -AutoSize
Write-Host '--- releases.win-x64.json ---'
Get-Content (Join-Path $out 'releases.win-x64.json')

# Clean up temporary staging folder
Remove-Item -Recurse -Force $tempRoot
