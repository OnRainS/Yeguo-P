param([string]$Vpk)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if(!$Vpk){$Vpk=[IO.Path]::GetFullPath((Join-Path $repo 'Build/Tools/Velopack/vpk.exe'))}
$root=Join-Path ([IO.Path]::GetFullPath((Join-Path $repo 'Build/Temp'))) ('VelopackSmoke-'+[Guid]::NewGuid().ToString('N'))
$feed=Join-Path $root 'feed'
$installHome=Join-Path $root 'installed'
$installed=Join-Path $installHome 'App'
$proj=Join-Path $PSScriptRoot 'SoftwareUpdateSmoke.csproj'
New-Item -ItemType Directory -Path $feed,$installed -Force|Out-Null
Set-Content (Join-Path $installHome '.yeguo-install') 'YeGuoP/1' -NoNewline
function Run([scriptblock]$cmd) { & $cmd; if($LASTEXITCODE){throw "Command failed: $LASTEXITCODE"} }
function Pack([string]$version) {
    $stage=Join-Path $root "stage-$version"
    Run { dotnet publish $proj -p:NuGetAudit=false -c Release -r win-x64 --self-contained false "-p:Version=$version" "-p:SoftwareUpdateFeed=$feed" -o $stage -v:q }
    Run { & $Vpk pack -u YeGuoPStorageSmoke --shortcuts None -v $version -p $stage -e YeGuo.P.exe -r win-x64 -c win-x64 --packTitle "YeGuo P Smoke" -o $feed }
    Get-ChildItem $feed -File -Filter "*$version*.nupkg" | ForEach-Object { "PACKAGE $($_.Name) $($_.Length)" }
}
function Launch([string]$arg) {
    $exe=Join-Path $installed 'current/YeGuo.P.exe'
    $proc=Start-Process -FilePath $exe -ArgumentList $arg -WorkingDirectory $installed -WindowStyle Hidden -PassThru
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
try {
Run { dotnet run --project $proj -c Release -p:NuGetAudit=false -- --policy }
Pack '0.3.0-rc.1'
$zip=Get-ChildItem $feed -Filter '*Portable.zip' -File|Select-Object -First 1
if(!$zip){throw 'Portable ZIP missing'}
Expand-Archive -LiteralPath $zip.FullName -DestinationPath $installed
if(!(Test-Path (Join-Path $installed 'Update.exe'))){
    $updater=Get-ChildItem $installed -Recurse -File -Filter Update.exe|Select-Object -First 1
    if(!$updater){throw 'Update.exe missing'}
    $installed=$updater.Directory.FullName
}
"INSTALL_ROOT=$installed"
AwaitVersion '0.3.0-rc.1'
Launch '--probe'
$marker=Join-Path $installHome 'UserData/keep.txt'
if((Get-Content $marker -Raw) -ne 'preserve-me'){throw 'UserData location incorrect'}
$hash=(Get-FileHash $marker).Hash
Pack '0.3.0-rc.2'
Launch '--update'
AwaitVersion '0.3.0-rc.2'
if((Get-FileHash $marker).Hash -ne $hash){throw 'UserData changed'}
Launch '--probe'
if((Get-Content (Join-Path $installHome 'UserData/probe.txt') -Raw) -ne '0.3.0-rc.2'){throw 'New binary did not launch'}
'PASS 0.3.0-rc.1 -> 0.3.0-rc.2 on exit, UserData preserved'
Pack '0.3.0'
Launch '--update-restart'
AwaitVersion '0.3.0'
$deadline=[DateTime]::UtcNow.AddSeconds(60)
do { Start-Sleep -Milliseconds 500; $probe=Get-Content (Join-Path $installHome 'UserData/probe.txt') -Raw -ErrorAction SilentlyContinue }while($probe -ne '0.3.0' -and [DateTime]::UtcNow -lt $deadline)
if($probe -ne '0.3.0'){throw 'Updated app did not automatically restart'}
if((Get-FileHash $marker).Hash -ne $hash){throw 'UserData changed after second update'}
'PASS 0.3.0-rc.2 -> 0.3.0 explicit restart, UserData preserved'
} finally {
    $base = Join-Path $repo 'Build/Temp'
    $full = (Resolve-Path -LiteralPath $root).Path
    if ((Split-Path $full) -ne $base -or (Split-Path $full -Leaf) -notmatch '^VelopackSmoke-[0-9a-f]{32}$' -or
        (Get-Item -LiteralPath (Split-Path $base)).LinkType -or (Get-Item -LiteralPath $base).LinkType -or
        (Get-Item -LiteralPath $full).LinkType -or (Get-ChildItem -LiteralPath $full -Force -Recurse -Attributes ReparsePoint)) {
        throw "Unexpected smoke directory"
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}
