from pathlib import Path
from PIL import Image
import os,json,subprocess,hashlib,sys
r=Path(__file__).resolve().parents[1];frozen=r/'evidence-r002';e=r/sys.argv[1];e.mkdir(exist_ok=False);fixture=frozen/'fixture'
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=str(r/'target'),DOTNET_CLI_HOME=str(r/'dotnet'),TEMP=str(r/'tmp'),TMP=str(r/'tmp'),DOTNET_NOLOGO='1',PYTHONIOENCODING='utf-8');cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,data=None):
 p=subprocess.run(args,cwd=r,env=env,input=data,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr,flush=True);raise RuntimeError(args)
 return p.stdout
data=(frozen/'input.jsonl').read_text(encoding='utf-8');cases=[json.loads(c)for c in data.splitlines()];expected=(frozen/'csharp.jsonl').read_text(encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','--examples'])
actual=run([str(r/'target/release/examples/oracle_runner.exe'),str(fixture),str(e/'rust')],data);(e/'rust.jsonl').write_text(actual,encoding='utf-8')
a=[json.loads(s)for s in expected.splitlines()];b=[json.loads(s)for s in actual.splitlines()];assert len(a)==len(b)==len(cases)
diff=[i for i,(x,y)in enumerate(zip(a,b))if x!=y];print('result diff',[(i,cases[i],a[i],b[i])for i in diff[:8]],flush=True)
pixdiff=[];total=0;pixels=0;matched=0;bad_count=0
for i in range(len(cases)):
 ap=frozen/'cs'/str(i);bp=e/'rust'/str(i);aa={x.name:x for x in ap.glob('*.png')};bb={x.name:x for x in bp.glob('*.png')}
 if aa.keys()!=bb.keys():pixdiff.append((i,'files',sorted(aa),sorted(bb)));continue
 for name in aa:
  x=Image.open(aa[name]).convert('RGBA');y=Image.open(bb[name]).convert('RGBA');total+=1
  if x.size!=y.size:pixdiff.append((i,name,'size',x.size,y.size));continue
  pixels+=x.width*x.height
  bad=[(j//x.width,j%x.width,p,q)for j,(p,q)in enumerate(zip(x.getdata(),y.getdata()))if p!=q]
  if bad:pixdiff.append((i,name,len(bad),bad[:4]));bad_count+=len(bad)
  else:matched+=1
(e/'pixel-diff.json').write_text(json.dumps(pixdiff,ensure_ascii=False,indent=2),encoding='utf-8')
print('pixel files',total,'exact',matched,'pixels',pixels,'bad_count',bad_count,'diff first',pixdiff[:10],flush=True)
assert not diff and not pixdiff
run([cargo,'test','--offline']);run([cargo,'clippy','--offline','--all-targets','--','-D','warnings'])
result={'cases':len(cases),'by_op':{op:sum(c['op']==op for c in cases)for op in sorted({c['op']for c in cases})},'mismatch':0,'pixel_files':total,'exact_pixel_files':matched,'pixels_compared':pixels,'actual_skia':'3.119.4','cargo_test':'pass','clippy':'pass','frozen_oracle':'evidence-r002','oracle_sha256':hashlib.sha256((frozen/'csharp.jsonl').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');print(result,flush=True)
