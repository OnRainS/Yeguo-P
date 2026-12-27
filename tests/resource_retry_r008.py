from pathlib import Path
import json,os,random,subprocess,hashlib
r=Path.cwd();source=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Features\Resources\ResourceRetryPolicy.cs')
e=Path(r'F:\Rust\YeGuoRustBuild\evidence\resource-r008');e.mkdir(parents=True,exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',DOTNET_CLI_HOME=r'F:\Rust\YeGuoRustBuild\dotnet',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp',DOTNET_NOLOGO='1')
cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,stdin=None):
 p=subprocess.run(args,cwd=r,env=env,input=stdin,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(args)
 return p.stdout
proj=e/'Oracle.csproj';proj.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="{source}" Link="ResourceRetryPolicy.cs"/></ItemGroup></Project>',encoding='utf-8')
(e/'Program.cs').write_text(r'''
using YeGuo.UI.Prototype;
using System.Net;
using System.Reflection;
Exception E(string[] a,int i)=>a[i] switch {
 "t"=>new TimeoutException(),"i"=>new ResourceIntegrityException("x"),"d"=>new InvalidDataException(),"l"=>new IOException(),"o"=>new ArgumentException(),
 "h"=>new HttpRequestException(a[i+2] switch{"s"=>HttpRequestError.SecureConnectionError,"a"=>HttpRequestError.UserAuthenticationError,"c"=>HttpRequestError.ConfigurationLimitExceeded,_=>HttpRequestError.Unknown},"x",null,a[i+1]=="-"?null:(HttpStatusCode?)int.Parse(a[i+1])),
 _=>throw new Exception()
};
string line;
while((line=Console.ReadLine())!=null){
 var a=line.Split('|');
 switch(a[0]){
 case "C":var f=ResourceRetryPolicy.Classify(E(a,1));Console.WriteLine($"{f.Kind}|{f.HttpStatus?.ToString()??"-"}|{f.Retryable.ToString().ToLowerInvariant()}");break;
 case "P":Console.WriteLine(AdaptiveDownloadLimiter.PacingIntervalMs(int.Parse(a[1])));break;
 case "D":int round=int.Parse(a[1]);int lo=round<=1?10000:round==2?20000:40000;int hi=round<=1?20000:round==2?40000:60000;
  for(int i=0;i<100;i++){var ms=ResourceRetryPolicy.DelayForRound(round).TotalMilliseconds;if(ms<lo||ms>hi)throw new Exception("delay out of range");}
  Console.WriteLine($"{lo}|{hi}");break;
 case "L":var l=new AdaptiveDownloadLimiter(int.Parse(a[1]),int.Parse(a[2]));var values=new List<int>{l.CurrentTarget};
  foreach(var cmd in a[3].Split(';')){
   var c=cmd.Split(',');switch(c[0]){
    case "S":l.ReportSuccess();break;case "F":l.ReportFailure(E(c,1));break;case "T":l.ReportThrottle(TimeSpan.FromSeconds(30));if(l.State.CooldownSeconds<30)throw new Exception("cooldown");break;
    case "X":typeof(AdaptiveDownloadLimiter).GetField("blockedUntilUtc",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(l,DateTime.MinValue);break;
   }values.Add(l.CurrentTarget);
  }Console.WriteLine(string.Join(",",values));break;
 }
}
''',encoding='utf-8')
rng=random.Random(808)
errors=['t','i','d','l','o']+['h,'+str(i)+',g' for i in range(100,600)]+['h,-,'+c for c in 'gsac']
rows=['C|'+v.replace(',','|') for v in errors]+['P|'+str(i) for i in range(1,257)]+['D|'+str(i) for i in range(-1,6)]
for i in range(240):
 ops=['S']*165 if i==0 else [rng.choice(['S']*12+['F,'+x for x in ['t','i','l','h,500,g','h,503,g','h,429,g','h,-,s']]+['T','X']) for _ in range(180)]
 rows.append(f'L|{rng.randrange(-2,33)}|{rng.randrange(-2,33)}|'+';'.join(ops))
data='\n'.join(rows)+'\n';(e/'input.txt').write_text(data,encoding='utf-8')
run(['dotnet','build',str(proj),'-c','Release','--nologo','-v','q']);expected=run(['dotnet',str(e/'bin/Release/net10.0/Oracle.dll')],data);(e/'expected.txt').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','-p','yeguo-resource-core','--example','retry_contract'])
actual=run([str(Path(env['CARGO_TARGET_DIR'])/'release/examples/retry_contract.exe')],data);(e/'actual.txt').write_text(actual,encoding='utf-8')
a=expected.splitlines();b=actual.splitlines();diff=[i for i,(x,y) in enumerate(zip(a,b)) if x!=y];print('diff',[(i,rows[i][:100],a[i][:100],b[i][:100]) for i in diff[:10]])
assert len(a)==len(b)==len(rows) and not diff
run([cargo,'test','--workspace','--offline']);run([cargo,'clippy','--workspace','--all-targets','--offline','--','-D','warnings'])
result={'classifier':len(errors),'pace':256,'retry_delay_ranges':7,'limiter_sequences':240,'limiter_operations':165+239*180,'mismatch':0,'clippy':'pass','expected_sha256':hashlib.sha256((e/'expected.txt').read_bytes()).hexdigest()};(e/'result.json').write_text(json.dumps(result,indent=2),encoding='utf-8');print(result)

