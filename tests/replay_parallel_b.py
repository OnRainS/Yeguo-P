from pathlib import Path
import os,json,subprocess,hashlib,shutil
r=Path.cwd();st=Path(r'F:\Rust\YeGuoRustBuild\parallel');e=Path(r'F:\Rust\YeGuoRustBuild\evidence\parallel-integrated-b-'+__import__('uuid').uuid4().hex[:8]);e.mkdir(exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp')
cargo=str(Path(env['CARGO_HOME'])/'bin/cargo.exe');target=Path(env['CARGO_TARGET_DIR'])
def run(args,inp=None):
 p=subprocess.run(args,cwd=r,env=env,input=inp,capture_output=True,encoding='utf-8',errors='strict')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(args)
 return p.stdout
for crate,example in [('yeguo-resource-manifest-json','manifest_json_contract'),('yeguo-storage-fs','storage_contract'),('yeguo-light-paths','light_paths_contract')]:
 run([cargo,'build','--release','--offline','-p',crate,'--example',example])
# Replay frozen manifest inputs and expected original output; only predeclared 3 hardening differences.
m=st/'resource_manifest'/'evidence'
inp=(m/'input.jsonl').read_text(encoding='utf-8');expected=[json.loads(x) for x in (m/'expected.jsonl').read_text(encoding='utf-8').splitlines()]
actual=run([str(target/'release/examples/manifest_json_contract.exe'),str(e/'manifest-rs')],inp)
(e/'manifest-actual.jsonl').write_text(actual,encoding='utf-8')
new=[json.loads(x) for x in actual.splitlines()];cases=[json.loads(x) for x in inp.splitlines()];assert len(new)==len(expected)==len(cases)
diff=[i for i,(a,b) in enumerate(zip(expected,new)) if a!=b]
assert len(diff)==3 and all(cases[i].get('intentional')=='noncanonical-url' and new[i] is None and expected[i] is not None for i in diff)
# Storage actual oracle uses fixture folders and explicit synthetic roots. Re-run with fresh folders.
s=st/'storage_config'
cfg={'absent':(None,None),'valid':('{"ResourceRoot":"C:/Data","RuntimeRoot":"relative","AutoClean":false}',None),'case':('{"rEsOuRcErOoT":"other","aUtOcLeAn":false}',None)}
valid=cfg['valid'][0];bak='{"ResourceRoot":"backup","ClearOfficialArchives":true}'
cfg.update({'malformed_backup':('{',bak),'missing_backup':(None,bak),'malformed':('{',None),'malformed_allow':('{',None),'both':('{','['),'both_allow':('{','['),'backup_only_corrupt':(None,'['),'backup_only_corrupt_allow':(None,'['),'null_primary':('null',bak),'wrong_flag':('{"AutoClean":"false"}',bak),'wrong_string':('{"ResourceRoot":9}',bak),'unicode':('{"ResourceRoot":"\u7d20\u6750/\u76ee\u5f55"}',None),'bom':('\ufeff'+valid,None),'locked':(valid,bak),'dup_case':('{"ResourceRoot":"first","resourceRoot":"last"}',None),'unknown':('{"Unknown":true}',None),'nonobject':('[]',bak)})
for side in (e/'storage-cs',e/'storage-rs'):
 side.mkdir()
 for name,(main,backup) in cfg.items():
  d=side/'configs'/name;d.mkdir(parents=True)
  for fname,data in [('config.json',main),('config.json.bak',backup)]:
   if data is not None:(d/fname).write_text(data,encoding='utf-8')
 (side/'link-target').mkdir();(side/'link-target'/'sentinel').write_text('safe');(side/'link-tree').mkdir()
 p=subprocess.run(['cmd.exe','/c','mklink','/J',str(side/'link-tree'/'junction'),str(side/'link-target')],capture_output=True);assert p.returncode==0
expected_storage=run(['dotnet',str(s/'oracle/bin/Release/net10.0/Oracle.dll'),str(e/'storage-cs')])
defer=any(json.loads(x.split('|',1)[1])['pending'] for x in expected_storage.splitlines() if x.startswith('move_success|'))
actual_storage=run([str(target/'release/examples/storage_contract.exe'),str(e/'storage-rs')]+(['defer'] if defer else []))
def parse_storage(text):
 data={}
 for line in text.splitlines():
  if '|' not in line:continue
  k,v=line.split('|',1);v=json.loads(v)
  if k in cfg:
   for n in ('main','bak'):
    if v[n] is not None:
     try:v[n]=json.loads(v[n])
     except json.JSONDecodeError:pass
  data[k]=v
 return data
a,b=parse_storage(expected_storage),parse_storage(actual_storage)
(e/'storage-expected.txt').write_text(expected_storage,encoding='utf-8');(e/'storage-actual.txt').write_text(actual_storage,encoding='utf-8')
assert a==b, {k:(a.get(k),b.get(k)) for k in set(a)|set(b) if a.get(k)!=b.get(k)}
# Light paths: fresh copy of frozen synthetic layout, rewrite path pointers to this fixture.
l=st/'light_platform/paths'
f=e/'paths';f.mkdir()
def hx(p):return str(p).encode().hex()
def mk(p):p.mkdir(parents=True,exist_ok=True);return p
def put(p,value=b'1'):mk(p.parent);p.write_bytes(value)
paths=[]
for i in range(6):
 root=mk(f/f'layout{i}')
 if i==0:paths.append(root)
 if i==1:paths.append(mk(root/'Components'/'YeGuoLight'))
 if i==2:
  q=mk(root/'current');put(root/'Update.exe');put(q/'sq.version');paths.append(q)
 if i==3:
  app=mk(root/'App');q=mk(app/'current'/'Components'/'YeGuoLight');put(root/'.yeguo-install');put(app/'Update.exe');put(app/'current'/'sq.version');paths.append(q)
 if i==4:paths.append(mk(root/'current'))
 if i==5:
  app=mk(root/'App');q=mk(app/'current');put(app/'Update.exe');put(q/'sq.version');paths.append(q)
active=mk(f/'active_\u4e2d')
for i,value in enumerate([{},{"ActiveRoot":None},{"ActiveRoot":""},{"ActiveRoot":" "},{"ActiveRoot":str(active)},{"ActiveRoot":"relative"},{"ActiveRoot":str(f/'missing')},{"ActiveRoot":1},{"ActiveRoot":[]},[]]):
 root=mk(f/f'pointer{i}');put(root/'UserData.location.json',json.dumps(value,ensure_ascii=False).encode());paths.append(root)
for codec in ['utf-8-sig','utf-16','utf-16-be','utf-32','utf-32-be']:
 root=mk(f/codec);payload=json.dumps({"ActiveRoot":str(active)},ensure_ascii=False).encode(codec)
 if codec=='utf-16-be':payload=b'\xfe\xff'+payload
 if codec=='utf-32-be':payload=b'\x00\x00\xfe\xff'+payload
 put(root/'UserData.location.json',payload);paths.append(root)
root=mk(f/'bad');put(root/'UserData.location.json',b'{');paths.append(root)
src=mk(f/'import-source');put(src/'a.txt',b'A');put(src/'B.TXT',b'B');put(src/'same.txt',b'NEW');put(src/'bad.txtx',b'BAD');put(src/'secret.dat',b'private');put(src/'room.ygr',b'ROOM');mk(src/'folder.txt');put(src/'nested'/'child.txt',b'NOT_TOP_LEVEL')
csout=mk(f/'csout');rsout=mk(f/'rsout');put(csout/'same.txt',b'OLD');put(rsout/'same.txt',b'OLD')
def inv(p):return {x.relative_to(p).as_posix():x.read_bytes().hex() for x in p.rglob('*') if x.is_file()}
rows=['R|'+hx(x) for x in paths]
def lines(out):return '\n'.join(rows+['I|'+hx(src)+'|'+hx(out)+'|txt','I|'+hx(src)+'|'+hx(out)+'|txt','I|'+hx(src)+'|'+hx(out)+'|ygr','I|'+hx(f/'no-source')+'|'+hx(out)+'|txt'])+'\n'
cs=run(['dotnet',str(l/'oracle/bin/Release/net10.0/Oracle.dll')],lines(csout)).splitlines()
rs=run([str(target/'release/examples/light_paths_contract.exe')],lines(rsout)).splitlines()
assert cs==rs and inv(csout)==inv(rsout)
result={'manifest_cases':len(cases),'intentional_manifest':len(diff),'storage_cases':len(a),'light_path_cases':len(cs),'light_copy_files':len(inv(rsout)),'unexplained_mismatch':0}
(e/'result.json').write_text(json.dumps(result,indent=2));print(result)

