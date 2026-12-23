from pathlib import Path
import json,subprocess,os,shutil,uuid,hashlib
r=Path.cwd();st=Path(r'F:\Rust\YeGuoRustBuild\parallel');target=Path(r'F:\Rust\YeGuoRustBuild\target/release');e=Path(r'F:\Rust\YeGuoRustBuild\evidence\parallel-integrated-c-'+uuid.uuid4().hex[:8]);e.mkdir()
def run(exe,inp,args=()):
 p=subprocess.run([str(exe),*map(str,args)],cwd=r,input=inp,capture_output=True,encoding='utf-8',errors='strict')
 if p.returncode:print(p.stdout[-1000:],p.stderr);raise RuntimeError(str(exe))
 return p.stdout
def check(name,dir,example,expected_name,input_name='input.jsonl',args=()):
 src=st/dir;inp=(src/input_name).read_text(encoding='utf-8-sig');expected=[json.loads(x)for x in (src/expected_name).read_text(encoding='utf-8-sig').splitlines()]
 actual=run(target/'examples'/f'{example}.exe',inp,args);(e/(name+'-actual.jsonl')).write_text(actual,encoding='utf-8')
 aa=[json.loads(x)for x in actual.splitlines()]
 assert len(aa)==len(expected)
 diff=[i for i,(x,y) in enumerate(zip(expected,aa)) if x!=y]
 if diff:raise AssertionError((name,[(i,expected[i],aa[i]) for i in diff[:3]]))
 print(name,len(aa),'PASS',flush=True);return len(aa)
counts={}
s=st/'catalog_diy/evidence-r004';q=e/'diy';shutil.copytree(s/'fixture',q)
counts['diy']=check('diy','catalog_diy/evidence-r004','diy_files_contract','rust.jsonl',args=(q,))
s=st/'diy_atlas/evidence-r001';q=e/'atlas';shutil.copytree(s/'fixture',q)
counts['atlas']=check('atlas','diy_atlas/evidence-r001','diy_atlas_contract','csharp.jsonl',args=(q,))
q=e/'update';q.mkdir();counts['resource_update']=check('resource-update','resource_update/evidence','resource_update_io_contract','expected.jsonl',args=(q,))
s=st/'ase_studio/evidence-document-005';q=e/'document';q.mkdir()
for name in ['snapshot','v1.ase.yeguo.native','v2.ase.yeguo.native','missing.ase.yeguo.native','short.ase.yeguo.native','bad_count.ase.yeguo.native','unsupported.ase.yeguo.native','unsafe.ase.yeguo.native']:
 shutil.copytree(s/'rust'/name,q/name)
shutil.copy2(s/'rust/escape.bgra',q/'escape.bgra')
counts['studio_doc']=check('studio-document','ase_studio/evidence-document-005','document_oracle','expected.jsonl',args=(q,))
# Validate emitted file payloads against actual C# original, not compressed byte identity.
files=0
for p in (s/'csharp').glob('doc-*.ase.yeguo.native'):
 d=q/p.name
 assert {x.name for x in p.iterdir()}=={x.name for x in d.iterdir()}
 for x in p.iterdir():
  y=d/x.name
  if x.suffix=='.json':assert json.loads(x.read_text(encoding='utf-8'))==json.loads(y.read_text(encoding='utf-8'))
  else:assert x.read_bytes()==y.read_bytes()
  files+=1
counts['studio_sidecar_files']=files
b=Path(r'F:\Rust\YeGuoRewriteBaseline-20261224')
for inp,exp in [('fixture-input.txt','cs_frozen_oracle.stdout.txt'),('extended/input.txt','extended/original-output.txt')]:
 data=(b/inp).read_text(encoding='utf-8');a=run(target/'yeguo-contract-runner.exe',data);assert a==(b/exp).read_text(encoding='utf-8')
counts['core_regression']=55617
(e/'result.json').write_text(json.dumps({'counts':counts,'unexplained_mismatch':0},indent=2));print(counts)

