from pathlib import Path
import os,random,json,subprocess,hashlib
r=Path(__file__).resolve().parents[1];e=r/'evidence-r001'
e.mkdir(exist_ok=False);fixture=e/'fixture';fixture.mkdir()
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=str(r/'target'),DOTNET_CLI_HOME=str(r/'dotnet'),TEMP=str(r/'tmp'),TMP=str(r/'tmp'),DOTNET_NOLOGO='1',PYTHONIOENCODING='utf-8')
(r/'tmp').mkdir(exist_ok=True)
cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,data=None):
 p=subprocess.run(args,cwd=r,env=env,input=data,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr,flush=True);raise RuntimeError(args)
 return p.stdout
def image(name,w,h,pixels):
 (fixture/name).write_text(json.dumps(dict(w=w,h=h,pixels=pixels)),encoding='utf-8')
 return name
cells=[('preview-head',600,0,100,150),('preview-back',600,150,100,150),('preview-body',600,300,100,150),('preview-wing',600,450,100,150),('dir-head-front',0,0,40,60),('dir-head-back',0,420,40,60),('dir-body-front',0,60,40,60),('dir-body-back',0,480,40,60),('dir-arm-front',0,120,40,60),('dir-arm-back',0,540,40,60),('dir-leg-front',0,300,40,60),('dir-leg-back',0,720,40,60)]
parts=['cset','hair','clot','pant','coat','hats','bear','glas','mask','wing','unknown']
cases=[{'op':'cell','id':c[0]}for c in cells]+[{'op':'cell','id':'missing'}]+[{'op':'required','part':p}for p in parts]
rng=random.Random(900)
for i in range(240):
 w,h=rng.choice([(700,780),(700,840),(700,1024),(160,60),(700,779),(701,840),(30,30),(0,10),(9000,30),(8000,8000)])
 pixels=[]
 if w==700 and 780<=h<=1024:
  for _,x,y,cw,ch in cells:
   for j in range(rng.randrange(0,7)):pixels.append([x+j,y+rng.randrange(2),0,0,0,rng.choice([0,1,12,13,255])])
 elif w==160 and h==60:
  for c in range(4):
   for j in range(rng.randrange(0,8)):pixels.append([c*40+j,0,0,0,0,rng.choice([0,1,12,13,255])])
 elif w>0 and h>0:pixels=[[0,0,10,10,10,255]]
 if w>0 and h>0 and rng.randrange(4)==0:pixels.append([w-1,h-1,0,0,0,1])
 name=image(f'inspect-{i}.json',w,h,pixels)
 cases.append({'op':'inspect','image':name,'part':rng.choice(parts)})
# Explicit all required cells filled or threshold exactly 12 / 13, all valid formats and parts.
for alpha in [0,1,12,13,255]:
 pix=[[x+j,y,0,0,0,alpha]for _,x,y,_,_ in cells for j in range(4)]
 name=image(f'complete-{alpha}.json',700,840,pix)
 for p in parts:cases.append({'op':'inspect','image':name,'part':p})
image('draft-good.json',700,840,[]);image('draft-bad.json',700,780,[])
with (fixture/'oversize.json').open('wb') as f:f.truncate(16*1024*1024+1)
cases += [{'op':'inspect','image':p,'part':'hair'} for p in ['missing.json','oversize.json']]
for i in range(400):
 w,h=rng.randrange(1,350),rng.randrange(1,350)
 px=[[rng.randrange(w),rng.randrange(h),rng.choice([0,247,248,255]),rng.choice([0,247,248,255]),rng.choice([0,247,248,255]),rng.choice([0,1,255])]for _ in range(30)]
 name=image(f'place-{i}.json',w,h,px)
 cases.append({'op':'place','image':name,'draft':rng.choice([None,'draft-good.json','draft-bad.json','missing.json']),'id':rng.choice([c[0] for c in cells]+['missing']),'clear':bool(i%2)})
data=''.join(json.dumps(c,ensure_ascii=False)+'\n'for c in cases);(e/'input.jsonl').write_text(data,encoding='utf-8')
run(['dotnet','build',str(r/'oracle'/'Oracle.csproj'),'-c','Release','--nologo','-v','q'])
expected=run(['dotnet',str(r/'oracle'/'bin'/'Release'/'net10.0'/'Oracle.dll'),str(fixture)],data);(e/'csharp.jsonl').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','--examples'])
actual=run([str(r/'target'/'release'/'examples'/'oracle_runner.exe'),str(fixture)],data);(e/'rust.jsonl').write_text(actual,encoding='utf-8')
a=[json.loads(s)for s in expected.splitlines()];b=[json.loads(s)for s in actual.splitlines()]
assert len(a)==len(b)==len(cases)
diff=[i for i,(x,y) in enumerate(zip(a,b)) if x!=y];print('diff',[(i,cases[i],a[i],b[i])for i in diff[:4]],flush=True)
assert not diff
run([cargo,'test','--offline']);run([cargo,'clippy','--offline','--all-targets','--','-D','warnings'])
result={'cases':len(cases),'by_op':{op:sum(c['op']==op for c in cases)for op in sorted({c['op']for c in cases})},'mismatch':0,'placement_float32_bit_compare':True,'synthetic_alpha_canvas_ports':True,'cargo_test':'pass','clippy':'pass','oracle_sha256':hashlib.sha256((e/'csharp.jsonl').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');print(result,flush=True)
