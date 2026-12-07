$ErrorActionPreference='Stop'
$source = [Security.SecurityElement]::Escape((Resolve-Path (Join-Path $PSScriptRoot '../Features/Resources/AtomicTextFile.cs')).Path)
$temp = Join-Path ([IO.Path]::GetTempPath()) ('YeGuoAtomicSmoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><Compile Include="$source" Link="AtomicTextFile.cs"/></ItemGroup>
</Project>
"@ | Set-Content -Encoding UTF8 (Join-Path $temp 'Smoke.csproj')
@'
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YeGuo.UI.Prototype;

void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var path=Path.Combine(root,"settings.json");
    Check(AtomicTextFile.LoadConfig(path,()=>new Config(0)).Number==0,"missing config");
    AtomicTextFile.SaveConfig(path,new Config(1));
    AtomicTextFile.SaveConfig(path,new Config(2));
    Check(AtomicTextFile.LoadConfig(path,()=>new Config(0)).Number==2,"latest config");
    Check(File.Exists(path+".bak"),"backup exists");
    File.WriteAllText(path,"{broken");
    Check(AtomicTextFile.LoadConfig(path,()=>new Config(0)).Number==1,"recover previous config");
    Check(Directory.GetFiles(root,"*.corrupt-*").Length==1,"preserve damaged config");
    string unavailable=Path.Combine(root,"invalid.json");
    File.WriteAllText(unavailable,"broken");
    try { AtomicTextFile.LoadConfig(unavailable,()=>new Config(0)); throw new Exception("silently reset"); }
    catch(InvalidDataException) { Check(File.ReadAllText(unavailable)=="broken","critical config not silently reset"); }
    var bridge=Path.Combine(root,"reply.txt");
    AtomicTextFile.Write(bridge,"original");
    using(var locked=new FileStream(bridge,FileMode.Open,FileAccess.Read,FileShare.Read))
    {
        try { await AtomicTextFile.WriteProtocolAsync(bridge,"replacement"); throw new Exception("locked target replaced"); }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException) { Check(File.ReadAllText(bridge)=="original","locked file never truncated"); }
    }
    await AtomicTextFile.WriteProtocolAsync(bridge,"replacement");
    Check(File.ReadAllText(bridge)=="replacement","retry after unlock");
    Check(!Directory.EnumerateFiles(root,"*.tmp").Any(),"temporary files cleaned");
}
finally { Directory.Delete(root,true); }
record Config(int Number);
'@ | Set-Content -Encoding UTF8 (Join-Path $temp 'Program.cs')
& dotnet run --project (Join-Path $temp 'Smoke.csproj') -c Release
if($LASTEXITCODE -ne 0){throw 'Atomic file smoke failed'}
} finally { Remove-Item -LiteralPath $temp -Recurse -Force }
