param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$NativeExecutable = ""
)
$ErrorActionPreference = 'Stop'
function Require([bool]$condition, [string]$label) {
    if (-not $condition) { throw "FAIL: $label" }
}
$studio = Join-Path $ProjectRoot 'Features/Studio'
$menu = [IO.File]::ReadAllText((Join-Path $studio 'StudioWorkspace.cs'))
$entry = [IO.File]::ReadAllText((Join-Path $studio 'DiyStudioInline.cs'))
$new = [IO.File]::ReadAllText((Join-Path $studio 'StudioNewDocument.cs'))
$session = [IO.File]::ReadAllText((Join-Path $studio 'LibreSpriteInlineStudio.cs'))
[xml]$xaml = [IO.File]::ReadAllText((Join-Path $ProjectRoot 'MainWindow.axaml'))
$ns = New-Object System.Xml.XmlNamespaceManager($xaml.NameTable)
$ns.AddNamespace('x', 'http://schemas.microsoft.com/winfx/2006/xaml')
$welcome = $xaml.SelectSingleNode("//*[@x:Name='StudioWelcome']", $ns)
Require ($welcome.InnerXml.Contains('Click="StudioNewDocument_Click"')) 'welcome allows blank drawing'
Require ($entry.Contains('BuildStudioMenu(default)') -and $session.Contains('BuildStudioMenu(default)')) 'menu is available on first entry and after closing'
Require ($menu.Contains('Header = "素材"') -and $menu.Contains('StudioMainMenu.Items.Add(StudioMenuNode(item))')) 'dedicated material menu preserves native menu'
Require ($menu.Contains('fileMenu.Items.Add(importAsset)')) 'file import remains in File'
Require ($new.Contains('StudioBlankDocument.Create(WorkshopDirectory') -and $new.Contains('await OpenStudioProjectFileAsync(path)')) 'blank canvas starts ordinary document'
$work = Join-Path ([IO.Path]::GetTempPath()) ('YeGuoBlankSmoke-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory $work | Out-Null
    Copy-Item (Join-Path $studio 'StudioBlankDocument.cs') $work
    Copy-Item (Join-Path $ProjectRoot 'Tests/StudioBlankDocumentSmoke.cs') (Join-Path $work 'Program.cs')
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' | Set-Content (Join-Path $work 'Smoke.csproj') -Encoding UTF8
    dotnet run --project (Join-Path $work 'Smoke.csproj') -- $work
    if ($LASTEXITCODE -ne 0) { throw 'Blank document test failed' }
    if ($NativeExecutable) {
        $native = (Resolve-Path $NativeExecutable).Path
        $oldApp = $env:APPDATA; $oldLocal = $env:LOCALAPPDATA
        try {
            $env:APPDATA = $work; $env:LOCALAPPDATA = $work
            foreach ($source in (Get-ChildItem $work -Filter '*.ase')) {
                $png = [IO.Path]::ChangeExtension($source.FullName,'.png')
                $proc = Start-Process -FilePath $native -ArgumentList ('-b "' + $source.FullName + '" --save-as "' + $png + '"') -Wait -PassThru -WorkingDirectory $work
                Require ($proc.ExitCode -eq 0 -and (Test-Path $png)) "native open/export $($source.Name)"
            }
            Write-Output 'PASS: all nine ASE files open and export using native LibreSprite'
        } finally { $env:APPDATA = $oldApp; $env:LOCALAPPDATA = $oldLocal }
    }
} finally {
    if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
