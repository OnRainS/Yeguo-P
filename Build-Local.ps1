param([ValidateSet('Debug','Release')][string]$Mode='Release', [string]$Candidate='0.3.0-rc.3')
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
Set-Location $root
$build=Join-Path $root 'Build'
$release=Join-Path $root 'Release'
$temp = Join-Path $build 'Temp'
New-Item -ItemType Directory -Force $temp | Out-Null
$stage = Join-Path $temp ('candidate-' + [guid]::NewGuid().ToString('N'))
if($Mode -eq 'Debug') {
  $debug = Join-Path $build 'Debug'
  if(Get-Process -Name YeGuo.P,YeGuo.Light -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($debug + '\',[StringComparison]::OrdinalIgnoreCase) }) {
    throw 'Close the local debug applications before rebuilding.'
  }
  $source=Join-Path $release 'Current/YeGuoP-win-x64-Direct'
  if(-not (Test-Path (Join-Path $source 'YeGuo.P.exe'))){throw 'Full release base is missing'}
  $lightProject='YeGuo-P/Components/YeGuoLight/YeGuo.Light.Desktop/YeGuo.Light.Desktop.csproj'
  dotnet build $lightProject -c Debug -p:Platform=x64 --no-restore
  if($LASTEXITCODE -ne 0){throw 'YeGuo Light debug compilation failed'}
  New-Item -ItemType Directory -Force $debug | Out-Null
  & robocopy $source $debug /E /NFL /NDL /NJH /NJS /NP /XD UserData Logs Caches /XF debug.log UserData.location.json | Out-Null
  if($LASTEXITCODE -ge 8){throw 'Failed to stage full debug application'}
  dotnet publish YeGuo-P/YeGuo.UI.Prototype.csproj -c Release -p:PublishLightComponent=false -o $debug
  if($LASTEXITCODE -ne 0){throw 'YeGuo P local compilation failed'}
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
# Keep only a single local installer. Stable packages and feeds are managed by build.py --velopack.
$final = Join-Path $build 'Velopack/YeGuoP-Setup.exe'
try {
  python build.py --internal-rc $Candidate --output $stage --cached-native-only
  if($LASTEXITCODE -ne 0){throw 'Candidate build failed; previous installer retained'}
  $setup = Join-Path $stage 'YeGuoP-win-x64-Setup.exe'
  New-Item -ItemType Directory -Force (Split-Path $final) | Out-Null
  [IO.File]::Move($setup, $final, $true)
  Write-Host "LOCAL_INSTALLER $Candidate $final"
} finally {
  if(Test-Path -LiteralPath $stage) {
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if($resolved -ne $stage -or (Split-Path $resolved) -ne $temp -or
       (Get-Item -LiteralPath $build).LinkType -or (Get-Item -LiteralPath $temp).LinkType -or
       (Get-Item -LiteralPath $stage).LinkType -or
       (Get-ChildItem -LiteralPath $stage -Force -Recurse -Attributes ReparsePoint)) {
      throw 'Refusing cleanup outside isolated build directory'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
  }
}
