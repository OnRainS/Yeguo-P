# One-time transition from the v0.1.x flat portable layout. Never deletes the old copy.
param([Parameter(Mandatory=$true)][string]$OldRoot,
      [Parameter(Mandatory=$true)][string]$NewRoot)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$old=[IO.Path]::GetFullPath($OldRoot).TrimEnd('\')
$new=[IO.Path]::GetFullPath($NewRoot).TrimEnd('\')
function IsInside($path,$root) {
    return $path.Equals($root,[StringComparison]::OrdinalIgnoreCase) -or $path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)
}
if((IsInside $old $new) -or (IsInside $new $old)){throw 'Old and new installation folders must not overlap.'}
if(!(Test-Path -LiteralPath (Join-Path $old 'YeGuo.P.exe') -PathType Leaf)){throw 'Old installation not found.'}
if(!(Test-Path -LiteralPath (Join-Path $new 'Update.exe') -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path $new 'current\sq.version') -PathType Leaf)){throw 'New Velopack portable installation not found.'}
foreach($leaf in @('UserData','UserData.location.json')){
    if(Test-Path -LiteralPath (Join-Path $new $leaf)){throw "New installation already contains $leaf. Refusing to merge or overwrite."}
}
foreach($p in @(Get-CimInstance Win32_Process -Filter "Name='YeGuo.P.exe' OR Name='libresprite.exe'" -ErrorAction Stop)){
    if(!$p.ExecutablePath -or (IsInside $p.ExecutablePath $old) -or (IsInside $p.ExecutablePath $new)){throw 'Close both YeGuo P installations first.'}
}
function AssertPlain([string]$path){
    $item=Get-Item -LiteralPath $path -Force
    if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Unsupported linked path: $path"}
}
function Inventory([string]$dir) {
    $result=@{}
    $stack=New-Object 'System.Collections.Generic.Stack[string]'
    $stack.Push($dir)
    while($stack.Count){
        $base=$stack.Pop()
        AssertPlain $base
        foreach($item in Get-ChildItem -LiteralPath $base -Force){
            if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Unsupported linked path: $($item.FullName)"}
            $relative=$item.FullName.Substring($dir.Length+1)
            if($item.PSIsContainer){$result[$relative]='dir';$stack.Push($item.FullName)}
            else{$result[$relative]=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash}
        }
    }
    return $result
}
$stage=Join-Path $new ('.migration-'+[Guid]::NewGuid().ToString('N'))
$committed=@()
try{
    AssertPlain $old; AssertPlain $new
    New-Item -ItemType Directory -Path $stage | Out-Null
    $source=Join-Path $old 'UserData'
    if(Test-Path -LiteralPath $source -PathType Container){
        $before=Inventory $source
        Copy-Item -LiteralPath $source -Destination $stage -Recurse -Force
        $target=Join-Path $stage 'UserData'
        $after=Inventory $target
        $again=Inventory $source
        if($before.Count -ne $after.Count -or $before.Count -ne $again.Count){throw 'Data changed during migration.'}
        foreach($key in $before.Keys){if($before[$key] -ne $after[$key] -or $before[$key] -ne $again[$key]){throw "Data verification failed: $key"}}
    }
    $pointer=Join-Path $old 'UserData.location.json'
    if(Test-Path -LiteralPath $pointer -PathType Leaf){
        AssertPlain $pointer
        $location=Get-Content -LiteralPath $pointer -Raw | ConvertFrom-Json
        if($location.PendingRoot){throw 'Finish or cancel the old pending data migration first.'}
        if($location.ActiveRoot){
            if(![IO.Path]::IsPathRooted($location.ActiveRoot) -or (IsInside $location.ActiveRoot $old) -or (IsInside $location.ActiveRoot $new) -or !(Test-Path -LiteralPath $location.ActiveRoot -PathType Container)){throw 'External UserData path is unavailable or overlaps an installation.'}
            Write-Output 'External UserData location retained. Do not run both installations against it.'
        }
        Copy-Item -LiteralPath $pointer -Destination $stage
        if((Get-FileHash -LiteralPath $pointer).Hash -ne (Get-FileHash -LiteralPath (Join-Path $stage 'UserData.location.json')).Hash){throw 'Location pointer changed.'}
    }
    foreach($leaf in @('UserData','UserData.location.json')){
        $sourcePath=Join-Path $stage $leaf; $targetPath=Join-Path $new $leaf
        if(Test-Path -LiteralPath $sourcePath){
            if(Test-Path -LiteralPath $targetPath){throw "Destination changed: $leaf"}
            Move-Item -LiteralPath $sourcePath -Destination $targetPath
            $committed+= $leaf
        }
    }
    Write-Output 'MIGRATION_COMPLETE: verified copy; original remains unchanged.'
}catch{
    foreach($leaf in $committed){
        $path=Join-Path $new $leaf
        if(Test-Path -LiteralPath $path){Move-Item -LiteralPath $path -Destination (Join-Path $stage $leaf) -ErrorAction SilentlyContinue}
    }
    throw
}finally{
    if(Test-Path -LiteralPath $stage){Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue}
}
