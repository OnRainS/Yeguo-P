from pathlib import Path
import json, os, subprocess, random, hashlib
r=Path.cwd()
base=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Components\YeGuoLight\YeGuo.Light.Core')
e=Path(r'F:\Rust\YeGuoRustBuild\evidence\dress-r005-fixed')
e.mkdir(parents=True,exist_ok=False)
env=os.environ.copy()
env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',DOTNET_CLI_HOME=r'F:\Rust\YeGuoRustBuild\dotnet',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp',DOTNET_NOLOGO='1')
cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,stdin=None):
 p=subprocess.run(args,cwd=r,env=env,input=stdin,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:
  print(p.stdout,p.stderr); raise RuntimeError(args)
 return p.stdout
proj=e/'Oracle.csproj'
names=['BlueprintCodec','OutfitState','GameStateStore','ScopedStateStorage','DressBlueprint']
proj.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join(f'<Compile Include="{base/n}.cs" Link="{n}.cs"/>' for n in names)+'</ItemGroup></Project>',encoding='utf-8')
(e/'Program.cs').write_text(r'''
using YeGuo.Light.Core;
using System.Text;
Console.OutputEncoding=new UTF8Encoding(false);
string? line;
while((line=Console.ReadLine()) != null) {
 var t=Encoding.UTF8.GetString(Convert.FromHexString(line));
 Console.WriteLine(DressBlueprint.TryParse(t,out var s)?string.Join(",",s):"ERR");
}
var root=args[0]; var slots=Enumerable.Range(1,10).ToArray();
var share=BlueprintCodec.FormatShare(new OutfitState{Slots=slots,CostumeSexes=Enumerable.Repeat(1,10).ToArray()},true);
DressBlueprint.Save(root,1," Plain ",slots); DressBlueprint.SaveShare(root,1,"Variant",share); DressBlueprint.Save(root,2,"Plain",new int[10]);
Console.WriteLine(string.Join(",",DressBlueprint.Load(root,1,"Plain")));
Console.WriteLine((DressBlueprint.LoadShare(root,1,"Variant")==share).ToString().ToLowerInvariant());
Console.WriteLine((DressBlueprint.LoadShare(root,1,"Plain")==BlueprintCodec.FormatShare(new OutfitState{Slots=slots},false)).ToString().ToLowerInvariant());
Console.WriteLine(string.Join(",",DressBlueprint.Load(root,2,"Plain")));
Console.WriteLine(string.Join(",",DressBlueprint.List(root,1)));
DressBlueprint.Save(root,1,"Plain",Enumerable.Repeat(7,10).ToArray());Console.WriteLine(string.Join(",",DressBlueprint.Load(root,1,"Plain")));
void Error(Action action) { try { action(); Console.WriteLine("false"); } catch { Console.WriteLine("true"); } }
Error(()=>DressBlueprint.Save(root,1,"../x",slots));Error(()=>DressBlueprint.Save(root,0,"x",slots));Error(()=>DressBlueprint.Save(root,1,"x",Enumerable.Repeat(-1,10).ToArray()));
DressBlueprint.SaveShare(root,1,"Ascii",share.Replace('\uFF1A',':'));Error(()=>DressBlueprint.LoadShare(root,1,"Ascii"));
''',encoding='utf-8')
rng=random.Random(505)
rows=['', ' ', 'abc','\ufeff','0,1,2,3,4,5,6,7,8,9','+1,2,3,4,5,6,7,8,9,10','-0,1,2,3,4,5,6,7,8,9']
for i in range(2200):
 vals=[str(rng.choice([0,1,2,2147483647,2147483648,-1,rng.randrange(100000)])) for _ in range(10)]
 if i%3==0: vals[rng.randrange(10)]=rng.choice(['+1','1\0','1\0\0','\v1','1\f','\u00a01','１','01',''])
 sep=rng.choice([',',' ','\t','\n','\\b','\b',', ,'])
 rows.append(rng.choice(['','\ufeff',' \ufeff',' ','\ufeff '])+sep.join(vals)+rng.choice(['',' ','\ufeff',' \ufeff']))
data=''.join(x.encode().hex()+'\n' for x in rows)
(e/'input.hex').write_text(data,encoding='ascii')
run(['dotnet','build',str(proj),'-c','Release','--nologo','-v','q'])
expected=run(['dotnet',str(e/'bin/Release/net10.0/Oracle.dll'),str(e/'csharp')],data)
(e/'expected.txt').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all'])
run([cargo,'build','--release','--offline','-p','yeguo-light-files','--example','dress_contract'])
actual=run([str(Path(env['CARGO_TARGET_DIR'])/'release/examples/dress_contract.exe'),str(e/'rust')],data)
(e/'actual.txt').write_text(actual,encoding='utf-8')
a=expected.splitlines();b=actual.splitlines()
diff=[i for i,(x,y) in enumerate(zip(a,b)) if x!=y]
print('diff',[(i,repr(rows[i]) if i<len(rows) else 'file',a[i],b[i]) for i in diff[:10]])
assert len(a)==len(b)==len(rows)+10 and diff==[len(rows)+9] and a[-1]=="true" and b[-1]=="false"
cf={str(x.relative_to(e/'csharp')):x.read_bytes() for x in (e/'csharp').rglob('*.txt')}
rf={str(x.relative_to(e/'rust')):x.read_bytes() for x in (e/'rust').rglob('*.txt')}
assert cf==rf
run([cargo,'test','--workspace','--offline'])
run([cargo,'clippy','--workspace','--all-targets','--offline','--','-D','warnings'])
result={'parse_cases':len(rows),'file_scenarios':10,'exact_files':len(cf),'unexplained_mismatch':0,'intentional_fix':'ASCII share saved successfully and now loads, original threw InvalidDataException','clippy':'pass','expected_sha256':hashlib.sha256((e/'expected.txt').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
print(result)

