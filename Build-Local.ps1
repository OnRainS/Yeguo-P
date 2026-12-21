param([ValidateSet('Debug','Release')][string]$Mode='Release')
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
Set-Location $root
$build=Join-Path $root 'Build'
$release=Join-Path $root 'Release'
$stage=Join-Path $build 'CurrentCandidate'
$final=Join-Path $release 'Current'
New-Item -ItemType Directory -Force $build,$release | Out-Null
# Stop only YeGuo processes whose executable is inside this repository.
Get-CimInstance Win32_Process | Where-Object { $_.Name -in @('YeGuo.P.exe','YeGuo.Light.exe','YeGuo.Light.Desktop.exe') -and $_.ExecutablePath -and $_.ExecutablePath.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
if($Mode -eq 'Debug') {
  $source=Join-Path $release 'Current/YeGuoP-win-x64-Direct'
  if(-not (Test-Path (Join-Path $source 'YeGuo.P.exe'))){throw 'Full release base is missing'}
  $lightProject='YeGuo-P/Components/YeGuoLight/YeGuo.Light.Desktop/YeGuo.Light.Desktop.csproj'
  dotnet build $lightProject -c Debug -p:Platform=x64 --no-restore
  if($LASTEXITCODE -ne 0){throw 'YeGuo Light debug compilation failed'}
  $debug=Join-Path $build 'Debug'
  New-Item -ItemType Directory -Force $debug | Out-Null
  & robocopy $source $debug /E /NFL /NDL /NJH /NJS /NP /XF debug.log | Out-Null
  if($LASTEXITCODE -ge 8){throw 'Failed to stage full debug application'}
  $component=Join-Path $root 'YeGuo-P/Components/YeGuoLight/YeGuo.Light.Desktop/bin/x64/Debug/net462'
  foreach($dll in @('YeGuo.Light.Core.dll','YeGuo.Light.Protocol.Abstractions.dll')) { Copy-Item (Join-Path $component $dll) (Join-Path (Join-Path $debug 'Components/YeGuoLight') $dll) -Force }
  Copy-Item (Join-Path $component 'YeGuo.Light.Desktop.exe') (Join-Path $debug 'YeGuo.Light.exe') -Force
  Copy-Item (Join-Path $component 'YeGuo.Light.Desktop.exe.config') (Join-Path $debug 'YeGuo.Light.exe.config') -Force
  Remove-Item (Join-Path $debug 'Components/YeGuoLight/YeGuo.Light.Desktop.exe') -Force -ErrorAction SilentlyContinue
  Remove-Item (Join-Path $debug 'Components/YeGuoLight/YeGuo.Light.exe') -Force -ErrorAction SilentlyContinue
  # Always refresh Light UI assets from the same build as the executable.
  foreach($asset in @('Channels','Lucide')) {
    $from=Join-Path (Join-Path $component 'Assets') $asset
    $to=Join-Path (Join-Path $debug 'Components/YeGuoLight/Assets') $asset
    if(Test-Path $from) { New-Item -ItemType Directory -Force $to | Out-Null; Copy-Item (Join-Path $from '*') $to -Recurse -Force }
  }
  Remove-Item (Join-Path $debug 'Components/YeGuoLight/YeGuo.Light.Desktop.exe.config') -Force -ErrorAction SilentlyContinue
  Copy-Item (Join-Path $component 'YeGuo.Light.Desktop.pdb') (Join-Path $debug 'Components/YeGuoLight/') -Force -ErrorAction SilentlyContinue
  python 'YeGuo-P/Tests/LightAssemblyStagingSmoke.py' --debug
  if($LASTEXITCODE -ne 0){throw 'YeGuo Light managed assembly staging mismatch'}
  Write-Host "DEBUG_BUILD_COMPLETE $(Join-Path $debug 'YeGuo.P.exe')"
  exit 0
}
$env:YEGUO_LIGHT_FLASH_RUNTIME = 'G:\Documents\GitHub\YeGuo Light\dist\YeGuo Light\Assets\Plugins\pepflashplayer.dll'
if(-not (Test-Path $env:YEGUO_LIGHT_FLASH_RUNTIME)){throw 'Required Flash runtime missing'}
if(Test-Path $stage){Remove-Item $stage -Recurse -Force}
python build.py --internal-rc 0.2.2-rc.4 --output $stage --cached-native-only
if($LASTEXITCODE -ne 0){throw 'Release candidate compilation failed; previous release retained'}
$expected=@('YeGuoP-win-x64-Setup.exe','YeGuoP-win-x64-Direct.zip')
foreach($file in $expected){if(-not (Test-Path (Join-Path $stage $file))){throw "Missing $file"}}
$backup=Join-Path $build 'PreviousRelease'
if(Test-Path $backup){Remove-Item $backup -Recurse -Force}
if(Test-Path $final){Move-Item $final $backup}
try { Move-Item $stage $final } catch { if(Test-Path $backup){Move-Item $backup $final};throw }
if(Test-Path $backup){Remove-Item $backup -Recurse -Force}
Write-Host "RELEASE_BUILD_COMPLETE $final"



