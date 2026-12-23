from pathlib import Path
import os,json,subprocess,struct,zlib,hashlib,shutil
r=Path.cwd();st=Path(r'F:\Rust\YeGuoRustBuild\parallel');e=Path(r'F:\Rust\YeGuoRustBuild\evidence\parallel-integrated-a-'+__import__('uuid').uuid4().hex[:8]);e.mkdir(exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp')
cargo=str(Path(env['CARGO_HOME'])/'bin/cargo.exe');target=Path(env['CARGO_TARGET_DIR'])
def run(args,inp=None):
 p=subprocess.run(args,cwd=r,env=env,input=inp,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr);raise RuntimeError(args)
 return p.stdout
for crate,old,new in [('light-viewport','contract','viewport_contract'),('studio-files','oracle','studio_format_oracle')]:
 a=r/'crates'/crate/'examples'
 if (a/(old+'.rs')).exists():(a/(old+'.rs')).rename(a/(new+'.rs'))
 run([cargo,'build','--release','--offline','-p','yeguo-'+crate,'--example',new])
l=st/'light_platform'/'evidence'
inp=(l/'input.txt').read_text(encoding='utf-8');exp=(l/'expected.txt').read_text(encoding='utf-8')
actual=run([str(target/'release/examples/viewport_contract.exe')],inp)
assert actual.splitlines()==exp.splitlines()
(e/'viewport-actual.txt').write_text(actual,encoding='utf-8')
a=st/'ase_studio'/'evidence-002'
inp=(a/'input.jsonl').read_text(encoding='utf-8');exp=(a/'expected.jsonl').read_text(encoding='utf-8')
side=e/'rust';side.mkdir();(side/'sub').mkdir()
for name in ['one.ase','two.aseprite','other.png','\u4e2d\u6587.ase']:(side/name).write_text('synthetic',encoding='utf-8')
actual=run([str(target/'release/examples/studio_format_oracle.exe'),str(side)],inp)
(e/'studio-actual.jsonl').write_text(actual,encoding='utf-8')
rows=[json.loads(x) for x in inp.splitlines()];x=[json.loads(x) for x in exp.splitlines()];y=[json.loads(x) for x in actual.splitlines()];assert x==y
def normalized(path):
 b=path.read_bytes()
 assert len(b)>=144 and struct.unpack_from('<I',b)[0]==len(b)
 assert struct.unpack_from('<HH',b,4)==(0xA5E0,1)
 assert struct.unpack_from('<I',b,128)[0]==len(b)-128
 assert struct.unpack_from('<H',b,132)[0]==0xF1FA
 count=struct.unpack_from('<H',b,134)[0];assert struct.unpack_from('<I',b,140)[0]==count
 p=144;parts=[]
 for _ in range(count):
  size,kind=struct.unpack_from('<IH',b,p);assert size>=6 and p+size<=len(b)
  body=b[p+6:p+size]
  if kind==0x2005:
   dec=zlib.decompressobj();pixels=dec.decompress(body[20:])+dec.flush();assert dec.eof and not dec.unused_data and not dec.unconsumed_tail
   w,h=struct.unpack_from('<HH',body,16);depth=struct.unpack_from('<H',b,12)[0];assert len(pixels)==w*h*depth//8
   body=body[:20]+struct.pack('<Q',len(pixels))+hashlib.sha256(pixels).digest()
  parts.append((kind,body.hex()));p+=size
 assert p==len(b)
 return (b[4:128].hex(),b[132:144].hex(),parts)
n=0
for row,expected in zip(rows,x):
 if row['kind']=='blank' and expected['output']==True:
  assert normalized(a/'csharp'/(row['id']+'.ase'))==normalized(side/(row['id']+'.ase'))
  n+=1
d={'viewport_rows':len((l/'expected.txt').read_text(encoding='utf-8').splitlines()),'studio_rows':len(rows),'aes_structure_pixels':n,'mismatch':0}
(e/'result.json').write_text(json.dumps(d,indent=2),encoding='utf-8');print(d)

