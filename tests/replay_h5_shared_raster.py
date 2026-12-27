from pathlib import Path
import os,subprocess,json,hashlib,shutil,uuid,zipfile,io
from PIL import Image
r=Path.cwd();base=Path(r'F:\Rust\YeGuoRustBuild\parallel\h5_package\evidence\run-8cae0ca7');e=Path(r'F:\Rust\YeGuoRustBuild\evidence\root-h5-raster-'+uuid.uuid4().hex[:8]);e.mkdir()
fixture=e/'fixtures';shutil.copytree(base/'fixtures',fixture)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp')
cargo=str(Path(env['CARGO_HOME'])/'bin/cargo.exe');target=Path(env['CARGO_TARGET_DIR'])
subprocess.run([cargo,'build','--offline','-p','yeguo-h5-package','--example','h5_contract'],cwd=r,env=env,check=True)
q=subprocess.run([str(target/'debug/examples/h5_contract.exe'),str(fixture),str(e/'rust')],cwd=r,env=env,capture_output=True,encoding='utf-8',errors='strict',check=True)
expected=(base/'expected.txt').read_text(encoding='utf-8');(e/'actual.txt').write_text(q.stdout,encoding='utf-8');assert expected.splitlines()==q.stdout.splitlines()
def content(p):return json.loads(p.read_text(encoding='utf-8-sig')) if p.suffix=='.json' else p.read_bytes()
def pack(b):
 with zipfile.ZipFile(io.BytesIO(b)) as z:
  out={}
  for n in sorted(z.namelist()):
   data=z.read(n)
   if n.endswith('/asset.zip'):out[n]=pack(data)
   elif n.endswith('.json'):
    v=json.loads(data)
    if n=='data.json':v['uuid']='UUID'
    if n=='library.json':v['libraryArgs'][1]='UUID'
    out[n]=v
   else:out[n]=hashlib.sha256(data).hexdigest()
  return out
expected_root=base/'rust';actual_root=e/'rust'
counts={'png':0,'pixels':0,'files':0,'packages':0}
for p in expected_root.iterdir():
 q=actual_root/p.name
 if p.is_dir():
  assert {x.name for x in p.iterdir()}=={x.name for x in q.iterdir()}
  for x in p.iterdir():
   y=q/x.name
   if x.suffix=='.png':
    a=Image.open(x).convert('RGBA');b=Image.open(y).convert('RGBA')
    assert a.size==b.size and a.tobytes()==b.tobytes(),str(x)
    counts['png']+=1;counts['pixels']+=a.width*a.height
   else:assert content(x)==content(y),(x,y);counts['files']+=1
 elif p.suffix=='.zip':
  assert pack(p.read_bytes())==pack(q.read_bytes()),p.name;counts['packages']+=1
res={'metadata_rows':len(expected.splitlines()),'counts':counts,'mismatch':0,'compared_to_verified_original_corrected_candidate':True}
(e/'result.json').write_text(json.dumps(res,indent=2));print(res)

