param()
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\Tools\UpdateInstaller.ps1'
$script = [IO.Path]::GetFullPath($script)
$root = Join-Path $env:TEMP ('YeGuoP-Updater-Smoke-' + [guid]::NewGuid().ToString('N'))
$launcher = Join-Path $root 'launcher'
$package = Join-Path $root 'package'
$install = Join-Path $root 'installed'
$archive = Join-Path $root 'update.zip'
New-Item -ItemType Directory -Force -Path $launcher,$package,$install,(Join-Path $install 'UserData') | Out-Null
Set-Content -LiteralPath (Join-Path $install 'YeGuo.P.exe') -Value 'old-app'
Set-Content -LiteralPath (Join-Path $install 'UserData\keep.txt') -Value 'user-data-must-survive'
Set-Content -LiteralPath (Join-Path $install 'UserData.location.json') -Value '{"ActiveRoot":"D:\\UserData"}'
$payload = Join-Path $package 'YeGuo-P-win-x64'
$notice = Join-Path $payload 'ThirdParty\Notices\YeGuo-P'
New-Item -ItemType Directory -Force -Path $notice,(Join-Path $payload 'Assets') | Out-Null
Set-Content -LiteralPath (Join-Path $payload 'YeGuo.P.exe') -Value 'new-app'
Set-Content -LiteralPath (Join-Path $payload 'Assets\sample.txt') -Value 'release-asset'
$files = @(Get-ChildItem -LiteralPath $payload -File -Recurse)
$lines = foreach($file in $files) {
    $rel = [IO.Path]::GetRelativePath($payload,$file.FullName).Replace('\','/')
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $rel"
}
Set-Content -LiteralPath (Join-Path $notice 'SHA256SUMS.txt') -Value $lines -Encoding utf8
Compress-Archive -Path $payload -DestinationPath $archive -CompressionLevel Optimal
$archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
& powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $script -InstallRoot $install -ArchivePath $archive -ExpectedSha256 $archiveHash -RestartExecutable (Join-Path $install 'YeGuo.P.exe') -LauncherRoot $launcher -NoRestart -KeepWorkDirectory -Quiet
if($LASTEXITCODE -ne 0){ throw "Updater smoke install failed: $LASTEXITCODE" }
if((Get-Content (Join-Path $install 'YeGuo.P.exe') -Raw).Trim() -ne 'new-app'){throw 'New application was not installed.'}
if((Get-Content (Join-Path $install 'UserData\keep.txt') -Raw).Trim() -ne 'user-data-must-survive'){throw 'UserData was not preserved.'}
if((Get-Content (Join-Path $install 'UserData.location.json') -Raw).Trim() -ne '{"ActiveRoot":"D:\\UserData"}'){throw 'UserData.location.json was not preserved.'}
Write-Output 'PASS: package hash, per-file manifest, replacement, and user-data preservation.'

$badInstall = Join-Path $root 'bad-installed'
New-Item -ItemType Directory -Force -Path $badInstall | Out-Null
Set-Content -LiteralPath (Join-Path $badInstall 'YeGuo.P.exe') -Value 'old-app'
$failed = $false
try {
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $script -InstallRoot $badInstall -ArchivePath $archive -ExpectedSha256 ('0' * 64) -RestartExecutable (Join-Path $badInstall 'YeGuo.P.exe') -LauncherRoot $launcher -NoRestart -KeepWorkDirectory -Quiet 2>$null
    if($LASTEXITCODE -ne 0){$failed = $true}
} catch { $failed = $true }
if(!$failed){throw 'Updater accepted an invalid archive digest.'}
if((Get-Content (Join-Path $badInstall 'YeGuo.P.exe') -Raw).Trim() -ne 'old-app'){throw 'Bad archive changed the existing installation.'}
Write-Output 'PASS: invalid package hash rejected without touching the existing installation.'
Remove-Item -LiteralPath $root -Recurse -Force
