from pathlib import Path
import json,os,random,subprocess,hashlib
r=Path.cwd();base=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Components\YeGuoLight\YeGuo.Light.Core')
e=Path(r'F:\Rust\YeGuoRustBuild\evidence\light-r006');e.mkdir(parents=True,exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',DOTNET_CLI_HOME=r'F:\Rust\YeGuoRustBuild\dotnet',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp',DOTNET_NOLOGO='1')
cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,stdin=None):
 p=subprocess.run(args,cwd=r,env=env,input=stdin,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(args)
 return p.stdout
proj=e/'Oracle.csproj'; names=['GameStateStore','ScopedStateStorage','VirtualAppearance','VirtualWorldState']
proj.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join(f'<Compile Include="{base/n}.cs" Link="{n}.cs"/>' for n in names)+'</ItemGroup></Project>',encoding='utf-8')
(e/'Program.cs').write_text(r'''
using YeGuo.Light.Core;
var s=new ScopedGameStateSession();var w=new VirtualWorldState();
GameStateChange ev=null; s.State.Changed+=c=>ev=c;
string Obs(GameStateObservation o)=>o==null?"-":$"{o.Domain}:{o.Key}:{o.Value}:{o.Source}:{o.Revision}";
string Event(GameStateChange c)=>c==null?"-":$"{c.Kind}:{c.Domain??"-"}:{c.Revision}:{Obs(c.Observation)}";
string line;
while((line=Console.ReadLine())!=null) {
 var a=line.Split('|');ev=null;string o="OK";
 try {
 switch(a[0]) {
 case "O":o=Obs(s.State.Observe(a[2],a[3],a[4],(GameStateSource)int.Parse(a[1])));break;
 case "G":s.State.TryGet(a[2],a[3],(GameStateSource)int.Parse(a[1]),out var v);o=Obs(v);break;
 case "S":o=string.Join(",",s.State.Snapshot((GameStateSource)int.Parse(a[1])).Select(Obs).OrderBy(x=>x,StringComparer.Ordinal));break;
 case "R":s.State.Remove(a[2],a[3],(GameStateSource)int.Parse(a[1]));break;
 case "D":s.State.ClearDomain(a[1]);break;
 case "L":s.State.ClearLocal();break;
 case "B":s.BeginNewConnection();break;
 case "A":s.BindActorId(long.Parse(a[1]));break;
 case "Q":o=s.ActorId?.ToString()??"ERR";break;
 case "V":w.SetAppearance(new VirtualAppearance(a[1],new Dictionary<string,string>{{a[2],a[3]}}));break;
 case "W":o=w.TryGetAppearance(a[1],out var va)?string.Join(",",va.Slots.Select(p=>p.Key+":"+p.Value).OrderBy(x=>x,StringComparer.Ordinal)):"-";break;
 case "C":w.Clear();break;
 }}catch {o="ERR";}
 Console.WriteLine($"{o}|{s.State.Revision}|{Event(ev)}");
}
''',encoding='utf-8')
rng=random.Random(606);rows=['Q','A|0','A|1','A|1','A|2','Q','B','Q','O|0|d|k|v','O|0|d|k|v','O|2|d|k|p','G|0|d|k','G|2|d|k']
for i in range(4000):
 op=rng.choice(['O','O','O','G','R','S','D','L','B','A','Q','V','W','C'])
 l=str(rng.randrange(3));d=rng.choice(['d0','d1','d2',' ']);k=rng.choice(['k0','k1','k2',' ']);v=str(rng.randrange(4))
 if op=='O':a=[op,l,d,k,v]
 elif op in ['G','R']:a=[op,l,d,k]
 elif op=='S':a=[op,l]
 elif op=='D':a=[op,d]
 elif op=='A':a=[op,str(rng.randrange(-1,5))]
 elif op=='V':a=[op,d,k,rng.choice([v,' '])]
 elif op=='W':a=[op,d]
 else:a=[op]
 rows.append('|'.join(a))
data='\n'.join(rows)+'\n';(e/'input.txt').write_text(data,encoding='utf-8')
run(['dotnet','build',str(proj),'-c','Release','--nologo','-v','q'])
expected=run(['dotnet',str(e/'bin/Release/net10.0/Oracle.dll')],data)
(e/'expected.txt').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','-p','yeguo-light-core','--example','ledger_contract'])
actual=run([str(Path(env['CARGO_TARGET_DIR'])/'release/examples/ledger_contract.exe')],data)
(e/'actual.txt').write_text(actual,encoding='utf-8')
a=expected.splitlines();b=actual.splitlines();diff=[i for i,(x,y) in enumerate(zip(a,b)) if x!=y]
print('diff',[(i,rows[i],a[i],b[i]) for i in diff[:10]])
assert len(a)==len(b)==len(rows) and not diff
run([cargo,'test','--workspace','--offline']);run([cargo,'clippy','--workspace','--all-targets','--offline','--','-D','warnings'])
result={'operations':len(rows),'mismatch':0,'tuple_collision_negative':'pass','clippy':'pass','expected_sha256':hashlib.sha256((e/'expected.txt').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,indent=2),encoding='utf-8');print(result)

