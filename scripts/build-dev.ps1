<#
.SYNOPSIS
    YeGuo P (Rust / Tauri 2) one-click local build & deploy script.
    Closes locking processes (YeGuo.P / YeGuo.Cef84), builds via fixed F:\Rust\YeGuoRustBuild\target-ui,
    verifies architecture gate, and deploys to F:\Rust\YeGuoRustBuild\dev-sandbox\App.
#>
param(
    [switch]$Quick,
    [switch]$SkipDeploy,
    [switch]$Launch
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$appDir = Join-Path $repoRoot 'apps\yeguo-p'
$tauriDir = Join-Path $appDir 'src-tauri'
$targetDir = 'F:\Rust\YeGuoRustBuild\target-ui'
$sandboxApp = 'F:\Rust\YeGuoRustBuild\dev-sandbox\App'

$env:RUSTUP_HOME = 'F:\Rust\rustup'
$env:CARGO_HOME = 'F:\Rust\cargo'
$env:CARGO_TARGET_DIR = $targetDir
$env:CARGO_NET_OFFLINE = 'true'
$env:Path = "F:\Rust\cargo\bin;$env:Path"

function Stop-LockingProcesses {
    $names = @('YeGuo.P', 'YeGuo.Cef84', 'yeguo-p-tauri', 'yeguo-cef84')
    $found = Get-Process -Name $names -ErrorAction SilentlyContinue
    if ($found) {
        Write-Host "[1/5] Stopping locking processes: $(($found | Select-Object -ExpandProperty Name -Unique) -join ', ')"
        $found | Stop-Process -Force -ErrorAction SilentlyContinue
        for ($i = 0; $i -lt 20; $i++) {
            Start-Sleep -Milliseconds 150
            if (-not (Get-Process -Name $names -ErrorAction SilentlyContinue)) {
                break
            }
        }
    } else {
        Write-Host '[1/5] No locking YeGuo processes running.'
    }
}

Stop-LockingProcesses

if (-not (Test-Path (Join-Path $appDir 'node_modules'))) {
    Write-Host '[2/5] Installing frontend dependencies...'
    Push-Location $appDir
    try {
        pnpm install --prefer-offline
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally { Pop-Location }
}

if (-not $Quick) {
    Write-Host '[2/5] Running cargo clippy (-D warnings)...'
    Push-Location $tauriDir
    try {
        cargo clippy --all-targets -- -D warnings
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally { Pop-Location }
}

Write-Host '[3/5] Building YeGuo.Cef84 (release)...'
Push-Location $tauriDir
try {
    cargo build --release --bin yeguo-cef84
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} finally { Pop-Location }

Write-Host '[4/5] Building YeGuo.P via pnpm tauri build --no-bundle...'
Push-Location $appDir
try {
    pnpm tauri build --no-bundle
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} finally { Pop-Location }

if (-not $Quick) {
    Push-Location $repoRoot
    try {
        python tests/architecture_gate.py
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally { Pop-Location }
}

if (-not $SkipDeploy) {
    Stop-LockingProcesses
    Write-Host "[5/5] Deploying to $sandboxApp ..."
    $pSrc = Join-Path $targetDir 'release\yeguo-p-tauri.exe'
    $cSrc = Join-Path $targetDir 'release\yeguo-cef84.exe'
    $pDst = Join-Path $sandboxApp 'YeGuo.P.exe'
    $cDst = Join-Path $sandboxApp 'YeGuo.Cef84.exe'

    Copy-Item -Force $pSrc $pDst
    Copy-Item -Force $cSrc $cDst

    Get-Item $pDst, $cDst | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
    Write-Host "YeGuo.P.exe SHA256:     $((Get-FileHash $pDst -Algorithm SHA256).Hash)"
    Write-Host "YeGuo.Cef84.exe SHA256: $((Get-FileHash $cDst -Algorithm SHA256).Hash)"

    if ($Launch) {
        Start-Process -FilePath $pDst -WorkingDirectory $sandboxApp
    }
}
