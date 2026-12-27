from pathlib import Path
import json,os,random,subprocess,hashlib
r=Path.cwd();source=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Features\Resources\SoftwareUpdateService.cs')
e=Path(r'F:\Rust\YeGuoRustBuild\evidence\update-r009');e.mkdir(parents=True,exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',DOTNET_CLI_HOME=r'F:\Rust\YeGuoRustBuild\dotnet',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp',DOTNET_NOLOGO='1')
cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,stdin=None):
 p=subprocess.run(args,cwd=r,env=env,input=stdin,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(args)
 return p.stdout
d=json.loads(Path(r'G:\Documents\GitHub\Yeguo P\YeGuo-P\Tests\SoftwareUpdateSmoke\obj\project.assets.json').read_text(encoding='utf-8-sig'));dll=Path(next(iter(d['packageFolders'])))/'velopack/1.2.161/lib/net10.0/Velopack.dll'
proj=e/'Oracle.csproj';proj.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Reference Include="Velopack"><HintPath>{dll}</HintPath></Reference><Compile Include="{source}" Link="SoftwareUpdateService.cs"/></ItemGroup></Project>',encoding='utf-8')
(e/'Program.cs').write_text(r'''
using Velopack;
using YeGuo.UI.Prototype;
Console.OutputEncoding=new System.Text.UTF8Encoding(false);
string? line;
while((line=Console.ReadLine())!=null){
 var a=line.Split('|');try{
 switch(a[0]){
 case "V":Console.WriteLine(SemanticVersion.TryParse(a[1],out var v)?v.ToString():"ERR");break;
 case "N":Console.WriteLine(SoftwareUpdateService.IsNewer(a[1],a[2]).ToString().ToLowerInvariant());break;
 case "U":if(!SemanticVersion.TryParse(a[3],out var v2)){Console.WriteLine("ERR");break;}Console.WriteLine(SoftwareUpdateService.DirectReleaseSource.AssetUrl(a[1],new VelopackAsset{PackageId=a[2],Version=v2,FileName=a[4]}));break;
 }}catch{Console.WriteLine("ERR");}
}
namespace YeGuo.UI.Prototype {
 internal static class PortableData{ internal static string Settings=>throw new InvalidOperationException("No real storage in oracle");}
 internal static class CrashLog{internal static void Write(string name,object? e)=>throw new InvalidOperationException("No real updater in oracle");}
}
''',encoding='utf-8')
rng=random.Random(909)
versions=['1','1.2','1.2.3','1.2.3.4','01.2.3','1.02.3','1.2.03','1.2.3-rc.01','1.2.3-RC.2','v1.2.3',' 1.2.3 ','1.2.3+foo','1.2.3+foo.bar','1.2.3-','1.2.3+','1.2.3-rc.0','1.2.3-rc..x','1.2.3-rc_2','2147483648.0.0','1.2.3-2147483648','1.2.3-999999999999999999999','1.2.3-rc-2','1.2.3-rc.2+meta','1.2.3.0','1.2.3.04','1.2.3-a.b','+1.2.3','1.2.3-foo bar','1.2 .3','1.2.3 -rc','1.2.3-+a','1.2.3+!','1.2.3--','1.2.3.','1.2.3-rc.']
for i in range(700):
 base='.'.join(str(rng.randrange(8)) for _ in range(rng.randrange(2,5)))
 pre=rng.choice(['','-rc.'+str(rng.randrange(40)),'-beta','-RC.'+str(rng.randrange(40)),'-01','-','-ab.cd','-9999999999999999999'])
 versions.append(base+pre+rng.choice(['','+dev','+','+foo.bar']))
rows=['V|'+v for v in versions]
rows+=['N|'+rng.choice(versions)+'|'+rng.choice(versions) for _ in range(3000)]
rows+=['U|'+rng.choice(['OnRainS/Yeguo-P','bad','x/x','x/a b','x/a/b','../repo'])+'|'+rng.choice(['YeGuoP','Wrong'])+'|'+rng.choice(versions)+'|'+rng.choice(['YeGuoP.0.3.0-full.nupkg','x..nupkg','../a.nupkg','a.zip','a b.nupkg']) for _ in range(300)]
# Explicit root path guard regression: legacy should return URL, candidate rejects.
rows+=['U|../repo|YeGuoP|0.3.0|x.nupkg']
data='\n'.join(rows)+'\n';(e/'input.txt').write_text(data,encoding='utf-8')
run(['dotnet','build',str(proj),'-c','Release','--nologo','-v','q']);expected=run(['dotnet',str(e/'bin/Release/net10.0/Oracle.dll')],data);(e/'expected.txt').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','-p','yeguo-update-core','--example','update_contract'])
actual=run([str(Path(env['CARGO_TARGET_DIR'])/'release/examples/update_contract.exe')],data);(e/'actual.txt').write_text(actual,encoding='utf-8')
a=expected.splitlines();b=actual.splitlines();diff=[i for i,(x,y) in enumerate(zip(a,b)) if x!=y]
unexplained=[i for i in diff if not(rows[i].startswith('U|../repo|') and a[i].startswith('https://github.com/../repo/') and b[i]=='ERR')]
print('unexplained',[(i,rows[i],a[i],b[i]) for i in unexplained[:20]],'intentional',len(diff)-len(unexplained))
assert len(a)==len(b)==len(rows) and not unexplained and diff
run([cargo,'test','--workspace','--offline']);run([cargo,'clippy','--workspace','--all-targets','--offline','--','-D','warnings'])
result={'versions':len(versions),'comparison':3000,'url':301,'intentional_traversal_rejection':len(diff),'unexplained_mismatch':0,'clippy':'pass','expected_sha256':hashlib.sha256((e/'expected.txt').read_bytes()).hexdigest()};(e/'result.json').write_text(json.dumps(result,indent=2),encoding='utf-8');print(result)

