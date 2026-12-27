from pathlib import Path
import json,os,random,subprocess,hashlib
r=Path.cwd();source=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Components\YeGuoLight\YeGuo.Light.Core\ModuleHost.cs')
e=Path(r'F:\Rust\YeGuoRustBuild\evidence\light-r007');e.mkdir(parents=True,exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',DOTNET_CLI_HOME=r'F:\Rust\YeGuoRustBuild\dotnet',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp',DOTNET_NOLOGO='1')
cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,stdin=None):
 p=subprocess.run(args,cwd=r,env=env,input=stdin,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(args)
 return p.stdout
proj=e/'Oracle.csproj';proj.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="{source}" Link="ModuleHost.cs"/></ItemGroup></Project>',encoding='utf-8')
(e/'Program.cs').write_text(r'''
using YeGuo.Light.Core;
string[] List(string s)=>s=="-"?Array.Empty<string>():s.Split(',');
string line;
while((line=Console.ReadLine())!=null){
 var log=new List<string>();var result=new List<string>();var host=new ModuleHost(new ModuleContext(new Dictionary<string,string>{{"x","1"}},log.Add),new[]{"read"});
 foreach(var cmd in line.Split(';')){
  var a=cmd.Split('|');
  try {
   switch(a[0]){
    case "R":ILightModule m=a[3]=="-"?new M(a[1],List(a[2]),a[6]=="1",a[7]=="1",log):new MM(a[1],List(a[2]),a[6]=="1",a[7]=="1",log,a[3],a[4],List(a[5]));host.Register(m);break;
    case "S":host.Start();break;case "T":host.Stop();break;case "D":host.Dispose();break;case "I":result.Add(string.Join(",",host.RegisteredIds));continue;
   }
   result.Add("OK");
  }catch{result.Add("ERR");}
 }
 host.Dispose();Console.WriteLine(string.Join(",",result)+"|"+string.Join(",",log));
}
class M:ILightModule,IModuleDependencies {
 public string Id{get;} public IEnumerable<string> Dependencies{get;} bool fail,stopFail;List<string> log;
 public M(string id,string[] deps,bool f,bool sf,List<string> l){Id=id;Dependencies=deps;fail=f;stopFail=sf;log=l;}
 public void Start(IModuleContext c){log.Add("start:"+Id+":"+c.Settings["x"]);if(fail)throw new Exception("boom");}
 public void Stop(){log.Add("stop:"+Id);if(stopFail)throw new Exception("boom");}
}
class MM:M,IModuleMetadata {
 public string Version{get;} public string MinimumHostVersion{get;} public IEnumerable<string> RequestedCapabilities{get;}
 public MM(string id,string[] d,bool f,bool sf,List<string> l,string v,string min,string[] caps):base(id,d,f,sf,l){Version=v;MinimumHostVersion=min;RequestedCapabilities=caps;}
}
''',encoding='utf-8')
rng=random.Random(707);rows=['R|a|b|1.0.0|1.0.0|read|0|0;R|b|-|-|-|-|0|0;I;S;S;T;S;D;S','R|a|b|-|-|-|0|0;R|b|a|-|-|-|0|0;S','R|a|-|-|-|-|1|1;S;I;S;D','R|a|-|1.0.0|1.0.0.0|-|0|0;S']
for i in range(1200):
 cmds=[]
 for j in range(rng.randrange(1,8)):
  if rng.random()<.72:
   a=rng.choice(['a','b','c','d','e',' ']); deps=rng.choice(['-','a','b','c','a,b','a,a',' ']);version=rng.choice(['-','1.0.0','0.1.0','1.0','1.0.0.1','bad']); minv=rng.choice(['0.0.0','1.0.0','1.0.0.0','2.0.0','bad']);cap=rng.choice(['-','read','deny','read,read',' '])
   cmds.append('|'.join(['R',a,deps,version,minv,cap,str(rng.randrange(4)==0 and 1 or 0),str(rng.randrange(4)==0 and 1 or 0)]))
  else:cmds.append(rng.choice(['S','T','D','I']))
 cmds+=['I','S','T','S','D'];rows.append(';'.join(cmds))
data='\n'.join(rows)+'\n';(e/'input.txt').write_text(data,encoding='utf-8')
run(['dotnet','build',str(proj),'-c','Release','--nologo','-v','q'])
expected=run(['dotnet',str(e/'bin/Release/net10.0/Oracle.dll')],data);(e/'expected.txt').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','-p','yeguo-light-core','--example','module_contract'])
actual=run([str(Path(env['CARGO_TARGET_DIR'])/'release/examples/module_contract.exe')],data);(e/'actual.txt').write_text(actual,encoding='utf-8')
a=expected.splitlines();b=actual.splitlines();diff=[i for i,(x,y) in enumerate(zip(a,b)) if x!=y];print('diff',[(i,rows[i],a[i],b[i]) for i in diff[:10]])
assert len(a)==len(b)==len(rows) and not diff
run([cargo,'test','--workspace','--offline']);run([cargo,'clippy','--workspace','--all-targets','--offline','--','-D','warnings'])
result={'scenarios':len(rows),'mismatch':0,'clippy':'pass','expected_sha256':hashlib.sha256((e/'expected.txt').read_bytes()).hexdigest()};(e/'result.json').write_text(json.dumps(result,indent=2),encoding='utf-8');print(result)

