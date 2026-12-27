from pathlib import Path
import json,hashlib,os,subprocess,zipfile
r=Path.cwd();p=Path(r'F:\Rust\YeGuoRustBuild\parallel\resource_pack');rec=json.loads((p/'evidence/result.json').read_text())
assert rec['mismatch']==0 and all(hashlib.sha256((p/k).read_bytes()).hexdigest()==h for k,h in rec['source_sha256'].items())
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp')
cargo=str(Path(env['CARGO_HOME'])/'bin/cargo.exe');target=Path(env['CARGO_TARGET_DIR'])
e=Path(r'F:\Rust\YeGuoRustBuild\evidence\parallel-integrated-pack-retry1-'+__import__('uuid').uuid4().hex[:8]);e.mkdir(exist_ok=False)
def run(args):
 q=subprocess.run(args,cwd=r,env=env,capture_output=True)
 if q.returncode:print(q.stdout.decode(errors='replace'),q.stderr.decode(errors='replace'));raise RuntimeError(args)
 # The independent local desktop process may have CP936 rather than UTF-8
 # as its console output encoding. Decode actual bytes, not replacement chars.
 try:s=q.stdout.decode('utf-8')
 except UnicodeDecodeError:
  assert args[0]=='dotnet';s=q.stdout.decode('gb18030')
 return s.replace('\r\n','\n')
run([cargo,'build','--offline','-p','yeguo-resource-pack','--example','pack_contract'])
exe=str(target/'debug/examples/pack_contract.exe');dll=str(p/'oracle/bin/Release/net10.0/Oracle.dll')
exp=run(['dotnet',dll,str(e/'csharp')]);actual=run([exe,str(e/'rust')]);(e/'expected.txt').write_text(exp,encoding='utf-8');(e/'actual.txt').write_text(actual,encoding='utf-8')
assert exp.splitlines()==actual.splitlines()
assert hashlib.sha256((e/'expected.txt').read_bytes()).hexdigest()==rec['expected_sha256']
def packs(root):
 return {f.name:{k:hashlib.sha256(z.read(k)).hexdigest() for k in sorted(z.namelist())} for f in sorted((root/'root/CostumePacks').glob('*.ygc')) for z in [zipfile.ZipFile(f)]}
assert packs(e/'csharp')==packs(e/'rust')==rec['final_archive_payloads']
for producer in ['csharp','rust']:
 assert run(['dotnet',dll,str(e/producer),'inspect'])==run([exe,str(e/producer),'inspect'])
run([cargo,'test','--workspace','--offline']);run([cargo,'clippy','--workspace','--all-targets','--offline','--','-D','warnings'])
res={'rows':len(exp.splitlines()),'cross_reader_rows':20,'payload_count':sum(len(v) for v in packs(e/'rust').values()),'mismatch':0,'expected_sha256':rec['expected_sha256']}
(e/'result.json').write_text(json.dumps(res,indent=2));print(res)

