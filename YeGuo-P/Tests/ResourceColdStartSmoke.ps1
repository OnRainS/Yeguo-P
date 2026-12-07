param([Parameter(Mandatory=$true)][string]$ReleaseDirectory)
$ErrorActionPreference='Stop'
$stage=(Resolve-Path -LiteralPath $ReleaseDirectory).Path
$ud=Join-Path $stage 'UserData'
$old=Join-Path $stage 'resources'
if((Test-Path $ud) -or (Test-Path $old) -or (Test-Path (Join-Path $stage 'UserData.location.json'))){throw 'Use a pristine candidate, not an installed application'}
$fixture=Join-Path (Split-Path (Split-Path $stage)) ('cold-start-test-'+[Guid]::NewGuid().ToString('N'))
$legacy=Join-Path $fixture 'YeGuo Dress Simulator'
$p=$null
$envNames=@('LOCALAPPDATA','APPDATA','YEGUO_ASSET_ROOT','YEGUO_LEGACY_ASSET_ROOT','DOTNET_BUNDLE_EXTRACT_BASE_DIR','HTTP_PROXY','HTTPS_PROXY','ALL_PROXY','NO_PROXY')
$prior=@{}
foreach($n in $envNames){$prior[$n]=[Environment]::GetEnvironmentVariable($n,'Process')}
try{
  $null=New-Item -ItemType Directory -Path $old,(Join-Path $legacy 'resources'),(Join-Path $legacy 'LibreSprite Templates') -Force
  foreach($d in @($old,(Join-Path $legacy 'resources'),(Join-Path $legacy 'LibreSprite Templates'))){[IO.File]::WriteAllText((Join-Path $d 'legacy-sentinel.txt'),'synthetic old data')}
  $env:LOCALAPPDATA=$fixture
  $env:APPDATA=$fixture
  $env:YEGUO_ASSET_ROOT=''
  $env:YEGUO_LEGACY_ASSET_ROOT=$legacy
  $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $fixture 'bundle'
  $env:HTTP_PROXY='http://127.0.0.1:1'
  $env:HTTPS_PROXY=$env:HTTP_PROXY
  $env:ALL_PROXY=$env:HTTP_PROXY
  $env:NO_PROXY=''
  $p=Start-Process -FilePath (Join-Path $stage 'YeGuo.P.exe') -WorkingDirectory $stage -PassThru
  $watch=[Diagnostics.Stopwatch]::StartNew()
  $log=Join-Path $ud 'Logs/startup-timing.log'
  do{
    Start-Sleep -Milliseconds 300
    $p.Refresh()
    if($p.HasExited){throw "Startup failed: $($p.ExitCode)"}
    $logText=if(Test-Path $log){[IO.File]::ReadAllText($log)}else{''}
    if($logText.Contains('main catalog ready') -and $logText.Contains('automatic resource check started')){break}
  }while($watch.Elapsed.TotalSeconds -lt 45)
  if(!$logText.Contains('main catalog ready')){throw 'Catalog did not become ready'}
  if(!$logText.Contains('automatic resource check started')){throw 'Automatic resource check did not start'}
  if(!(Test-Path (Join-Path $ud 'Settings/portable-v1.ok'))){throw 'Fresh installation marker absent'}
  if(!(Test-Path (Join-Path $old 'legacy-sentinel.txt'))){throw 'Old installation was modified'}
  if(Get-ChildItem $ud -Recurse -Filter 'legacy-sentinel.txt' -ErrorAction Stop){throw 'Legacy data copied into fresh installation'}
  if(!(Test-Path (Join-Path $ud 'Resources/h5_costumes'))){throw 'Fresh resource cache missing'}
  "PASS: fresh catalog ready; automatic background check started; no old-directory copy"
  $p.Refresh()
  if(!$p.CloseMainWindow()){throw 'Could not close smoke-test application'}
  if(!$p.WaitForExit(15000) -or $p.ExitCode -ne 0){throw 'Graceful close failed'}
  "PASS: graceful shutdown"
}finally{
  if($p -and !$p.HasExited){Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue;$p.WaitForExit()}
  foreach($d in @($ud,$old,$fixture)){if(Test-Path -LiteralPath $d){Remove-Item -LiteralPath $d -Recurse -Force}}
  foreach($n in $envNames){[Environment]::SetEnvironmentVariable($n,$prior[$n],'Process')}
}
