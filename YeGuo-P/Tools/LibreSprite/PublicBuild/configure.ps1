param(
 [Parameter(Mandatory=$true)][string]$NativeSource,
 [Parameter(Mandatory=$true)][string]$VcpkgRoot,
 [Parameter(Mandatory=$true)][string]$RegistryPorts,
 [Parameter(Mandatory=$true)][string]$BuildDirectory,
 [switch]$PlanOnly
)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath $NativeSource).Path
$ports=(Resolve-Path -LiteralPath $RegistryPorts).Path
$vcpkg=(Resolve-Path -LiteralPath $VcpkgRoot).Path
$build=[IO.Path]::GetFullPath($BuildDirectory)
if((Test-Path -LiteralPath $build) -and !(Test-Path (Join-Path $build 'manifest/vcpkg.json'))){throw 'Existing directory is not a recognized candidate build.'}
if(!(Test-Path (Join-Path $source 'src/main/yeguo_inprocess.cpp'))){throw 'Missing native source.'}
if(!(Test-Path (Join-Path $PSScriptRoot 'triplets/x64-windows-release.cmake'))){throw 'Release triplet missing.'}
$m=Get-Content (Join-Path $PSScriptRoot 'vcpkg.json') -Raw -Encoding UTF8|ConvertFrom-Json
foreach($d in $m.dependencies){
 $name=if($d -is [string]){$d}else{$d.name}
 if(!(Test-Path (Join-Path $ports "$name/vcpkg.json"))){throw "Missing registry port: $name"}
}
$a=Get-Content (Join-Path $ports 'libarchive/vcpkg.json') -Raw -Encoding UTF8|ConvertFrom-Json
$c=Get-Content (Join-Path $ports 'curl/vcpkg.json') -Raw -Encoding UTF8|ConvertFrom-Json
if(!$a.features.crypto -or !$c.features.ssl -or !$c.features.sspi){throw 'Unexpected registry feature layout.'}
if($PlanOnly){Write-Output 'Direct port availability and feature layout verified. No installation or compilation performed.';return}
$toolchain=Join-Path $vcpkg 'scripts/buildsystems/vcpkg.cmake'
if(!(Test-Path $toolchain)){throw 'vcpkg toolchain missing.'}
$pwsh=Join-Path $build 'tools/powershell'
if(Test-Path (Join-Path $pwsh 'pwsh.exe')){$env:PATH="$pwsh;$env:PATH"}
foreach($x in @('cmake','ninja','cl','pwsh')){if(!(Get-Command $x -ErrorAction SilentlyContinue)){throw 'Run in x64 VS Developer PowerShell with PowerShell Core 7.6.3 on PATH.'}}
New-Item -ItemType Directory -Path $build -Force|Out-Null
# Keep tool caches, user-profile caches and temporary files inside this candidate build.
$env:TEMP=Join-Path $build 'tmp'
$env:TMP=$env:TEMP
$env:VCPKG_DOWNLOADS=Join-Path $build 'downloads'
$env:VCPKG_DEFAULT_BINARY_CACHE=Join-Path $build 'binary-cache'
$env:LOCALAPPDATA=Join-Path $build 'localappdata'
$env:APPDATA=Join-Path $build 'appdata'
$env:HOME=Join-Path $build 'home'
$env:USERPROFILE=$env:HOME
$env:GIT_CONFIG_GLOBAL=Join-Path $env:HOME '.gitconfig'
$env:VCPKG_DISABLE_METRICS='1'
New-Item -ItemType Directory -Path $env:TEMP,$env:VCPKG_DOWNLOADS,$env:VCPKG_DEFAULT_BINARY_CACHE,$env:LOCALAPPDATA,$env:APPDATA,$env:HOME -Force|Out-Null
if(!(Test-Path $env:GIT_CONFIG_GLOBAL)){[IO.File]::WriteAllText($env:GIT_CONFIG_GLOBAL,'',[Text.UTF8Encoding]::new($false))}
$md=Join-Path $build 'manifest'
New-Item -ItemType Directory -Path $md -Force|Out-Null
Copy-Item (Join-Path $PSScriptRoot 'vcpkg.json') (Join-Path $md 'vcpkg.json')
# Generated manifest registry configuration is local to this candidate build.
$json=@{'default-registry'=$null;'overlay-ports'=@($ports)}|ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $md 'vcpkg-configuration.json'),$json,[Text.UTF8Encoding]::new($false))
$argsList=@('-S',$source,'-B',(Join-Path $build 'cmake-release'),'-G','Ninja','-DCMAKE_BUILD_TYPE=Release',
 "-DCMAKE_TOOLCHAIN_FILE=$toolchain","-DVCPKG_MANIFEST_DIR=$md","-DVCPKG_INSTALLED_DIR=$(Join-Path $build 'installed-release')",
 '-DVCPKG_TARGET_TRIPLET=x64-windows-release',"-DVCPKG_OVERLAY_TRIPLETS=$(Join-Path $PSScriptRoot 'triplets')",'-DUSE_SDL2_BACKEND=ON','-DBUILD_YEGUO_INPROCESS_HOST=ON',
 '-DENABLE_TESTS=OFF','-DWITH_DESKTOP_INTEGRATION=OFF','-DWITH_WEBP_SUPPORT=OFF',
 '-DCMAKE_DISABLE_FIND_PACKAGE_WEBP=TRUE','-DCMAKE_DISABLE_FIND_PACKAGE_PkgConfig=TRUE')
& cmake @argsList
if($LASTEXITCODE -ne 0){throw 'Native configure failed.'}
& cmake --build (Join-Path $build 'cmake-release') --target yeguo-editor-host libresprite
if($LASTEXITCODE -ne 0){throw 'Native build failed.'}
Write-Output 'Candidate built. Do not replace the installed runtime before import and license review.'
