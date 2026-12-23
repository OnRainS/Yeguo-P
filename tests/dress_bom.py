from pathlib import Path
import json,subprocess,os,uuid,hashlib
r=Path.cwd();e=Path(r'F:\Rust\YeGuoRustBuild\evidence')/('dress-bom-'+uuid.uuid4().hex[:8]);e.mkdir()
base=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224\original\YeGuo-P\Components\YeGuoLight\YeGuo.Light.Core')
proj=e/'Oracle.csproj';proj.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join(f'<Compile Include="{base/n}.cs" Link="{n}.cs"/>' for n in ['BlueprintCodec','OutfitState','GameStateStore','ScopedStateStorage','DressBlueprint'])+'</ItemGroup></Project>',encoding='utf-8')
(e/'Program.cs').write_text('''using YeGuo.Light.Core; Console.OutputEncoding=new System.Text.UTF8Encoding(false);
foreach(var n in DressBlueprint.List(args[0],1)){
 string s;string sh;try{s=string.Join(",",DressBlueprint.Load(args[0],1,n));}catch{s="ERR";}
 try{sh=DressBlueprint.LoadShare(args[0],1,n);}catch{sh="ERR";}
 Console.WriteLine($"{n}|{s}|{sh}");
}''',encoding='utf-8')
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',DOTNET_CLI_HOME=r'F:\Rust\YeGuoRustBuild\dotnet',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp',DOTNET_NOLOGO='1')
cargo=str(Path(env['CARGO_HOME'])/'bin/cargo.exe')
def run(a):
 p=subprocess.run(a,cwd=r,env=env,capture_output=True,encoding='utf-8',errors='strict')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(a)
 return p.stdout
folder=e/'fixture/characters/1/dress';folder.mkdir(parents=True)
plain='1,2,3,4,5,6,7,8,9,10'
for enc,bom in [('utf8',b''),('utf8sig',b'\xef\xbb\xbf'),('le16',b'\xff\xfe'),('be16',b'\xfe\xff'),('le32',b'\xff\xfe\0\0'),('be32',b'\0\0\xfe\xff')]:
 codec={'utf8':'utf-8','utf8sig':'utf-8','le16':'utf-16-le','be16':'utf-16-be','le32':'utf-32-le','be32':'utf-32-be'}[enc]
 for i,value in enumerate([plain,' '+plain+'\n','bad']):
  (folder/(enc+str(i)+'.txt')).write_bytes(bom+value.encode(codec))
(folder/'broken16.txt').write_bytes(b'\xff\xfe'+plain.encode('utf-16-le')+b'\x01')
(folder/'broken32.txt').write_bytes(b'\xff\xfe\0\0'+plain.encode('utf-32-le')+b'\x01')
(folder/'invalid_utf8.txt').write_bytes(plain.encode()+b'\xff')
run(['dotnet','build',str(proj),'-c','Release','-v','q','--nologo'])
expected=run(['dotnet',str(e/'bin/Release/net10.0/Oracle.dll'),str(e/'fixture')]);(e/'expected.txt').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--offline','-p','yeguo-light-files','--example','bom_contract'])
a=run([str(Path(env['CARGO_TARGET_DIR'])/'debug/examples/bom_contract.exe'),str(e/'fixture')]);(e/'actual.txt').write_text(a,encoding='utf-8')
assert a.splitlines()==expected.splitlines(),[(x,y)for x,y in zip(expected.splitlines(),a.splitlines())if x!=y]
run([cargo,'test','--offline','-p','yeguo-text','-p','yeguo-light-files'])
result={'files':len(a.splitlines()),'mismatch':0};(e/'result.json').write_text(json.dumps(result,indent=2));print(result)

