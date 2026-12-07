$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$studio=Join-Path $root 'Features/Studio'
function Require([bool]$ok,[string]$label){if(!$ok){throw "FAIL: $label"}}
$exitCode=[IO.File]::ReadAllText((Join-Path $studio 'LibreSpriteInlineStudio.cs'))
$session=[IO.File]::ReadAllText((Join-Path $studio 'StudioSessionRestore.cs'))
$close=[IO.File]::ReadAllText((Join-Path $studio 'StudioDocumentClose.cs'))
Require ($exitCode.IndexOf('await SaveStudioWorkspaceForExitAsync(bridge);') -lt $exitCode.IndexOf('SendAsync("exit-close-saved", savedDocuments)') -and $exitCode.Contains('await SaveStudioWorkspaceForExitAsync(bridge);')) 'save all precedes native batch close'
Require ($exitCode.Contains('SendAsync("exit-cancel")') -and $session.Contains('ReadStudioExitState') -and $session.Contains('generations.TryGetValue')) 'fast exit checks saved generations and recovers normal refresh on failure'
Require ($close.Contains('if (automatic && dirty)') -and $close.Contains('ConfirmStudioDocumentCloseAsync(name)')) 'automatic exit never asks to discard dirty tabs; manual tab close remains unchanged'
Require ($session.Contains('Untitled_') -and $session.Contains('save-document-as') -and $session.Contains('AtomicTextFile.Write(StudioSessionPath')) 'unnamed projects are saved as real ASE and session written atomically'
Require ($session.Contains('await OpenStudioProjectFileAsync(path)') -and $session.Contains('opened.TryGetValue(session.ActiveProject')) 'restore all saved documents and the active tab'
$hostCode=[IO.File]::ReadAllText((Join-Path $studio 'LibreSpriteNativeHost.cs'))
Require ($close.Contains('if (!automatic) SyncStudioInterface(bridge);') -and $close.Contains('_studioBridge = null; // The application is exiting')) 'skip workbench UI rebuild on app exit'
Require ($hostCode.Contains('completed bridge cleanup deferred to next startup') -and $close.Contains('deferSessionCleanup: _studioExitCleanupRunning')) 'defer completed-session cleanup only on app exit'
$work=Join-Path ([IO.Path]::GetTempPath()) ('YeGuoSessionSmoke-'+[Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory $work | Out-Null
    Copy-Item (Join-Path $studio 'StudioSessionState.cs') $work
    Copy-Item (Join-Path $root 'Tests/StudioSessionStateSmoke.cs') (Join-Path $work 'Program.cs')
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>' | Set-Content (Join-Path $work 'Smoke.csproj') -Encoding UTF8
    dotnet run --project (Join-Path $work 'Smoke.csproj') -- $work
    if($LASTEXITCODE -ne 0){throw 'Session tests failed'}
}finally{if(Test-Path $work){Remove-Item -LiteralPath $work -Recurse -Force}}
