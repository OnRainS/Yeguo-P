param([string]$Vpk)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if(!$Vpk){$Vpk=[IO.Path]::GetFullPath((Join-Path $repo '../Build/Tools/Velopack/vpk.exe'))}
$root=Join-Path ([IO.Path]::GetFullPath((Join-Path $repo '../Build'))) ('VelopackSmoke-'+[Guid]::NewGuid().ToString('N'))
$feed=Join-Path $root 'feed'
$installed=Join-Path $root 'installed'
$proj=Join-Path $PSScriptRoot 'SoftwareUpdateSmoke.csproj'
New-Item -ItemType Directory -Path $feed,$installed -Force|Out-Null
function Run([scriptblock]$cmd) { & $cmd; if($LASTEXITCODE){throw "Command failed: $LASTEXITCODE"} }
function Pack([string]$version) {
    $stage=Join-Path $root "stage-$version"
    Run { dotnet publish $proj -c Release -r win-x64 --self-contained false "-p:Version=$version" "-p:SoftwareUpdateFeed=$feed" -o $stage -v:q }
    Run { & $Vpk pack -u YeGuoP -v $version -p $stage -e YeGuo.P.exe -r win-x64 -c win-x64 --packTitle "YeGuo P Smoke" -o $feed }
    Get-ChildItem $feed -File -Filter "*$version*.nupkg" | ForEach-Object { "PACKAGE $($_.Name) $($_.Length)" }
}
function Launch([string]$arg) {
    $exe=Join-Path $installed 'current/YeGuo.P.exe'
    $proc=Start-Process -FilePath $exe -ArgumentList $arg -WorkingDirectory $installed -PassThru
    if(!$proc.WaitForExit(30000)){throw 'Fixture did not exit'}
    if($proc.ExitCode -ne 0){throw "Fixture failed: $($proc.ExitCode)"}
}
function AwaitVersion([string]$version) {
    $dll=Join-Path $installed 'current/YeGuo.P.dll'
    $deadline=[DateTime]::UtcNow.AddSeconds(90)
    do {
        if(Test-Path $dll) {
            try {
                if((Get-Item $dll).VersionInfo.ProductVersion -like "$version*"){return}
            }catch{}
        }
        Start-Sleep -Milliseconds 500
    }while([DateTime]::UtcNow -lt $deadline)
    throw "Version did not become $version"
}
Run { dotnet run --project $proj -c Release -- --policy }
Pack '0.2.0'
$zip=Get-ChildItem $feed -Filter '*Portable.zip' -File|Select-Object -First 1
if(!$zip){throw 'Portable ZIP missing'}
Expand-Archive -LiteralPath $zip.FullName -DestinationPath $installed
if(!(Test-Path (Join-Path $installed 'Update.exe'))){
    $updater=Get-ChildItem $installed -Recurse -File -Filter Update.exe|Select-Object -First 1
    if(!$updater){throw 'Update.exe missing'}
    $installed=$updater.Directory.FullName
}
"INSTALL_ROOT=$installed"
AwaitVersion '0.2.0'
Launch '--probe'
$marker=Join-Path $installed 'UserData/keep.txt'
if((Get-Content $marker -Raw) -ne 'preserve-me'){throw 'UserData location incorrect'}
$hash=(Get-FileHash $marker).Hash
Pack '0.2.1'
Launch '--update'
AwaitVersion '0.2.1'
if((Get-FileHash $marker).Hash -ne $hash){throw 'UserData changed'}
Launch '--probe'
if((Get-Content (Join-Path $installed 'UserData/probe.txt') -Raw) -ne '0.2.1'){throw 'New binary did not launch'}
'PASS 0.2.0 -> 0.2.1 on exit, UserData preserved'
Pack '0.2.2'
Launch '--update-restart'
AwaitVersion '0.2.2'
$deadline=[DateTime]::UtcNow.AddSeconds(60)
do { Start-Sleep -Milliseconds 500; $probe=Get-Content (Join-Path $installed 'UserData/probe.txt') -Raw -ErrorAction SilentlyContinue }while($probe -ne '0.2.2' -and [DateTime]::UtcNow -lt $deadline)
if($probe -ne '0.2.2'){throw 'Updated app did not automatically restart'}
if((Get-FileHash $marker).Hash -ne $hash){throw 'UserData changed after second update'}
'PASS 0.2.1 -> 0.2.2 explicit restart, UserData preserved'
"SMOKE_ROOT=$root"
