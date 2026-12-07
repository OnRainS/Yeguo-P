param(
    [Parameter(Mandatory=$true)][string]$InstallRoot,
    [Parameter(Mandatory=$true)][string]$ArchivePath,
    [Parameter(Mandatory=$true)][string]$ExpectedSha256,
    [Parameter(Mandatory=$true)][string]$RestartExecutable,
    [Parameter(Mandatory=$true)][string]$LauncherRoot,
    [switch]$NoRestart,
    [switch]$KeepWorkDirectory,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$install = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
$restart = [IO.Path]::GetFullPath($RestartExecutable)
$archive = [IO.Path]::GetFullPath($ArchivePath)
$parent = Split-Path -Parent $install
$token = [Guid]::NewGuid().ToString('N')
$work = Join-Path $parent ('.yeguop-update-stage-' + $token)
$extract = Join-Path $work 'extract'
$backup = Join-Path $parent ('.yeguop-update-backup-' + $token)
$failed = Join-Path $parent ('.yeguop-update-failed-' + $token)
$carried = [Collections.Generic.List[string]]::new()
$swapped = $false
$newProcess = $null
$logRoot = Join-Path $env:LOCALAPPDATA 'YeGuoP\Updates'
$logPath = Join-Path $logRoot 'update.log'
function Write-UpdateLog([string]$Message) {
    try {
        New-Item -ItemType Directory -Force -Path $logRoot | Out-Null
        Add-Content -LiteralPath $logPath -Value ("[{0:O}] {1}" -f [DateTime]::Now, $Message) -Encoding UTF8
    } catch {}
}
function Get-InstallProcesses {
    $expectedExe = [IO.Path]::GetFullPath($restart)
    $expectedRoot = [IO.Path]::GetFullPath($install).TrimEnd('\') + '\'
    @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue |
        Where-Object {
            $_.Name -in @('YeGuo.P.exe','libresprite.exe') -and $_.ExecutablePath -and
            (
                [IO.Path]::GetFullPath($_.ExecutablePath).Equals($expectedExe, [StringComparison]::OrdinalIgnoreCase) -or
                [IO.Path]::GetFullPath($_.ExecutablePath).StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)
            )
        })
}
$shaProvider = [Security.Cryptography.SHA256]::Create()
try { $mutexKey = [BitConverter]::ToString($shaProvider.ComputeHash([Text.Encoding]::UTF8.GetBytes($install))).Replace('-','').Substring(0,16) }
finally { $shaProvider.Dispose() }
$updateMutex = [Threading.Mutex]::new($false, "Local\YeGuoP-Update-$mutexKey")
$mutexAcquired = $false
try { $mutexAcquired = $updateMutex.WaitOne(0) }
catch [Threading.AbandonedMutexException] { $mutexAcquired = $true }
if (!$mutexAcquired) {
    Write-UpdateLog 'Another updater is already waiting or running for this installation.'
    $updateMutex.Dispose()
    exit 0
}
try {
    if (!(Test-Path -LiteralPath $install -PathType Container)) { throw "安装目录不存在：$install" }
    if (!(Test-Path -LiteralPath $archive -PathType Leaf)) { throw "更新包不存在：$archive" }
    $expectedHash = $ExpectedSha256.Trim().ToLowerInvariant()
    if ($expectedHash -notmatch '^[0-9a-f]{64}$') { throw 'Release 未提供有效 SHA-256，拒绝安装未校验的更新包。' }
    Write-UpdateLog "Verifying update archive: $archive"
    $actualHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne $expectedHash) { throw '更新包 SHA-256 校验失败，原版本未修改。' }

    New-Item -ItemType Directory -Force -Path $extract | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName.Replace('\','/')
            if ($name.StartsWith('/') -or $name -match '(^|/)\.\.(/|$)' -or $name -match '^[A-Za-z]:') {
                throw "更新包包含不安全路径：$name"
            }
            if (!$name.StartsWith('YeGuo-P-win-x64/', [StringComparison]::Ordinal)) {
                throw "更新包目录结构不正确：$name"
            }
        }
    } finally { $zip.Dispose() }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $extract)
    $payload = Join-Path $extract 'YeGuo-P-win-x64'
    if (!(Test-Path -LiteralPath (Join-Path $payload 'YeGuo.P.exe') -PathType Leaf)) { throw '更新包缺少主程序。' }
    $manifest = Join-Path $payload 'ThirdParty\Notices\YeGuo-P\SHA256SUMS.txt'
    if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { throw '更新包缺少 SHA256SUMS 清单。' }

    $expected = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($line in [IO.File]::ReadAllLines($manifest, [Text.Encoding]::UTF8)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        if ($line -notmatch '^([0-9a-fA-F]{64})  (.+)$') { throw '更新包校验清单格式错误。' }
        $rel = $Matches[2].Replace('/','\')
        if ([IO.Path]::IsPathRooted($rel) -or $rel -match '(^|\\)\.\.(\\|$)') { throw "校验清单包含不安全路径：$rel" }
        if ($expected.ContainsKey($rel)) { throw "校验清单存在重复文件：$rel" }
        $expected.Add($rel, $Matches[1].ToLowerInvariant())
    }
    $actualFiles = @(Get-ChildItem -LiteralPath $payload -File -Recurse -Force |
        Where-Object { $_.FullName -ne $manifest })
    if ($actualFiles.Count -ne $expected.Count) { throw '更新包文件数量与校验清单不一致。' }
    $payloadPrefix = $payload.TrimEnd('\') + '\'
    foreach ($file in $actualFiles) {
        $rel = $file.FullName.Substring($payloadPrefix.Length)
        if (!$expected.ContainsKey($rel)) { throw "更新包存在未列入清单的文件：$rel" }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($hash -ne $expected[$rel]) { throw "更新包文件校验失败：$rel" }
    }

    Write-UpdateLog 'Package verified. Waiting for all YeGuo P instances in this install directory to exit.'
    $deadline = [DateTime]::UtcNow.AddHours(24)
    while (@(Get-InstallProcesses).Count -gt 0) {
        if ([DateTime]::UtcNow -gt $deadline) { throw '等待 YeGuo P 退出超时；原版本未修改。' }
        Start-Sleep -Seconds 1
    }

    Write-UpdateLog 'Replacing application directory.'
    Move-Item -LiteralPath $install -Destination $backup
    try {
        Move-Item -LiteralPath $payload -Destination $install
        $swapped = $true
        foreach ($leaf in @('UserData','UserData.location.json')) {
            $oldPath = Join-Path $backup $leaf
            $newPath = Join-Path $install $leaf
            if (Test-Path -LiteralPath $oldPath) {
                if (Test-Path -LiteralPath $newPath) { throw "新版本意外包含用户数据路径：$leaf" }
                Move-Item -LiteralPath $oldPath -Destination $newPath
                $carried.Add($leaf)
            }
        }
    } catch {
        foreach ($leaf in @($carried)) {
            $newPath = Join-Path $install $leaf
            if (Test-Path -LiteralPath $newPath) { Move-Item -LiteralPath $newPath -Destination $backup }
        }
        if (Test-Path -LiteralPath $install) { Move-Item -LiteralPath $install -Destination $failed }
        if (Test-Path -LiteralPath $backup) { Move-Item -LiteralPath $backup -Destination $install }
        throw
    }

    if (!$NoRestart) {
        Write-UpdateLog 'Starting updated application.'
        $newProcess = Start-Process -FilePath $restart -WorkingDirectory $install -PassThru
        $deadline = [DateTime]::UtcNow.AddSeconds(45)
        do {
            Start-Sleep -Seconds 1
            $newProcess.Refresh()
            if ($newProcess.HasExited) { throw "新版本启动失败（退出代码 $($newProcess.ExitCode)），将恢复旧版本。" }
        } while ([DateTime]::UtcNow -lt $deadline)
    }

    if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }
    if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force }
    Write-UpdateLog 'Update completed successfully.'
    Write-Output 'UPDATE_COMPLETE'
} catch {
    $message = $_.Exception.Message
    Write-UpdateLog "UPDATE_FAILED: $message"
    if ($swapped -and (Test-Path -LiteralPath $backup)) {
        try {
            if ($newProcess -and !$newProcess.HasExited) { Stop-Process -Id $newProcess.Id -Force -ErrorAction SilentlyContinue }
            foreach ($leaf in @($carried)) {
                $newPath = Join-Path $install $leaf
                if (Test-Path -LiteralPath $newPath) { Move-Item -LiteralPath $newPath -Destination $backup -Force }
            }
            if (Test-Path -LiteralPath $install) { Move-Item -LiteralPath $install -Destination $failed -Force }
            Move-Item -LiteralPath $backup -Destination $install
            Write-UpdateLog 'Rollback completed.'
            if (!$NoRestart -and (Test-Path -LiteralPath $restart)) {
                Start-Process -FilePath $restart -WorkingDirectory $install | Out-Null
            }
        } catch { Write-UpdateLog "ROLLBACK_FAILED: $($_.Exception.Message)" }
    }
    if (!$Quiet) {
        try {
            Add-Type -AssemblyName PresentationFramework
            $nl = [Environment]::NewLine
            [Windows.MessageBox]::Show(("YeGuo P 自动更新失败，原版本已保留或已尝试恢复。" + $nl + $nl + $message + $nl + $nl + "日志：" + $logPath), 'YeGuo P 更新', 'OK', 'Warning') | Out-Null
        } catch {}
    }
    throw
} finally {
    if (Test-Path -LiteralPath $failed) { try { Remove-Item -LiteralPath $failed -Recurse -Force } catch {} }
    if (Test-Path -LiteralPath $work) { try { Remove-Item -LiteralPath $work -Recurse -Force } catch {} }
    if (!$KeepWorkDirectory -and (Test-Path -LiteralPath $LauncherRoot)) {
        try { Remove-Item -LiteralPath $LauncherRoot -Recurse -Force } catch {}
    }
    if ($mutexAcquired) { try { $updateMutex.ReleaseMutex() } catch {} }
    if ($updateMutex) { try { $updateMutex.Dispose() } catch {} }
}
