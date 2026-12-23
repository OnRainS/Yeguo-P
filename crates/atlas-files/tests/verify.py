from pathlib import Path
from PIL import Image,ImageDraw
import os,random,json,subprocess,hashlib
r=Path(__file__).resolve().parents[1];e=r/'evidence-r001';e.mkdir(exist_ok=False);fixture=e/'fixture';fixture.mkdir()
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=str(r/'target'),DOTNET_CLI_HOME=str(r/'dotnet'),TEMP=str(r/'tmp'),TMP=str(r/'tmp'),DOTNET_NOLOGO='1',PYTHONIOENCODING='utf-8')
(r/'tmp').mkdir(exist_ok=True);cargo=r'F:\Rust\cargo\bin\cargo.exe'
def run(args,data=None):
 p=subprocess.run(args,cwd=r,env=env,input=data,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr,flush=True);raise RuntimeError(args)
 return p.stdout
cells=[('preview-head',600,0,100,150),('preview-back',600,150,100,150),('preview-body',600,300,100,150),('preview-wing',600,450,100,150),('dir-head-front',0,0,40,60),('dir-head-back',0,420,40,60),('dir-body-front',0,60,40,60),('dir-body-back',0,480,40,60),('dir-arm-front',0,120,40,60),('dir-arm-back',0,540,40,60),('dir-leg-front',0,300,40,60),('dir-leg-back',0,720,40,60)]
parts=['cset','hair','clot','pant','coat','hats','bear','glas','mask','wing','xyz']
rng=random.Random(321)
def input_image(name,w,h,seed=0):
 img=Image.new('RGBA',(w,h));colors=[(0,0,0,0),(255,255,255,255),(248,248,248,128),(247,255,255,255),(10,20,30,255),(50,240,80,127)]
 img.putdata([colors[(x//2+y//3+seed)%6] if (x+y)%3 else ((x*17+y*7)%256,(x*11+y*13)%256,(x*7+y*3)%256,[1,12,13,63,68,127,128,254,255][(x+y+seed)%9])for y in range(h)for x in range(w)])
 img.save(fixture/name,format='PNG');return name
base=Image.new('RGBA',(700,840));draw=ImageDraw.Draw(base)
for i,(_,x,y,w,h)in enumerate(cells):
 draw.rectangle((x,y,x+w//2,y+h//2),fill=(20+i*11,255-i*9,60,127))
 draw.rectangle((x+w-5,y+h-5,x+w-1,y+h-1),fill=(255,255,255,255))
draw.rectangle((250,250,280,280),fill=(0,255,0,170));base.save(fixture/'draft.png')
Image.new('RGBA',(700,780)).save(fixture/'bad-draft.png')
Image.new('RGB',(37,29),(12,34,56)).save(fixture/'jpeg.jpg',quality=95)
Image.new('RGBA',(17,23),(255,0,0,128)).save(fixture/'webp.webp',lossless=True)
Image.new('RGBA',(8193,1)).save(fixture/'too-wide.png')
(fixture/'broken.png').write_bytes(b'not a png')
with (fixture/'oversize.png').open('wb')as f:f.truncate(16*1024*1024+1)
cases=[{'op':'empty'}]
dims=[(30,10),(10,30),(40,60),(68,68),(100,150),(13,17),(17,13),(1,1),(100,1),(1,100),(27,37),(37,27)]
for i in range(60):
 id=cells[i%12][0];w,h=dims[(i*7+i//12)%12];p=input_image(f'in{i}.png',w,h,i)
 cases.append({'op':'place' if i%5 else 'replace','image':p,'draft':'draft.png' if i%3 or not i%5 else None,'id':id,'clear':bool(i%2)})
for i,p in enumerate(['jpeg.jpg','webp.webp']):
 cases.append({'op':'place','image':p,'draft':'draft.png','id':cells[i][0],'clear':False})
for p in ['missing.png','too-wide.png','broken.png','oversize.png']:
 cases.append({'op':'place','image':p,'draft':None,'id':'preview-head','clear':False})
cases.extend([{'op':'place','image':'in1.png','draft':'bad-draft.png','id':'preview-head','clear':False},{'op':'place','image':'in2.png','draft':None,'id':'missing','clear':False},{'op':'place','image':'in2.png','draft':'missing-draft.png','id':'preview-head','clear':True}])
for alpha in [0,1,12,13,255]:
 im=Image.new('RGBA',(700,840));forpix=im.load()
 for _,x,y,w,h in cells:
  for j in range(4):forpix[x+j,y]=(255,0,0,alpha)
 p=f'complete{alpha}.png';im.save(fixture/p)
 for part in parts:cases.append({'op':'inspect','image':p,'part':part})
for p in ['draft.png','bad-draft.png','in1.png','jpeg.jpg','webp.webp','missing.png','too-wide.png','broken.png','oversize.png']:
 cases.append({'op':'inspect','image':p,'part':'hair'})
# 160x60 compact direction validation
im=Image.new('RGBA',(160,60));px=im.load()
for c in range(4):
 for j in range(c+1):px[c*40+j,0]=(255,0,0,255)
im.save(fixture/'compact.png')
for p in ['hair','cloth','cset','hats']:cases.append({'op':'inspect','image':'compact.png','part':p})
data=''.join(json.dumps(c,ensure_ascii=False)+'\n'for c in cases);(e/'input.jsonl').write_text(data,encoding='utf-8')
run(['dotnet','build',str(r/'oracle/Oracle.csproj'),'-c','Release','--nologo','-v','q'])
expected=run(['dotnet',str(r/'oracle/bin/Release/net10.0/Oracle.dll'),str(fixture),str(e/'cs')],data);(e/'csharp.jsonl').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','--examples'])
actual=run([str(r/'target/release/examples/oracle_runner.exe'),str(fixture),str(e/'rust')],data);(e/'rust.jsonl').write_text(actual,encoding='utf-8')
a=[json.loads(s)for s in expected.splitlines()];b=[json.loads(s)for s in actual.splitlines()];assert len(a)==len(b)==len(cases)
diff=[i for i,(x,y)in enumerate(zip(a,b))if x!=y];print('result diff',[(i,cases[i],a[i],b[i])for i in diff[:8]],flush=True)
pixdiff=[];total=0;pixels=0;matched=0;bad_count=0
for i in range(len(cases)):
 ap=e/'cs'/str(i)/'image.png';bp=e/'rust'/str(i)/'image.png'
 if ap.exists()!=bp.exists():pixdiff.append((i,'files',ap.exists(),bp.exists()));continue
 if not ap.exists():continue
 x=Image.open(ap).convert('RGBA');y=Image.open(bp).convert('RGBA');total+=1;pixels+=x.width*x.height
 if x.size==y.size and x.tobytes()==y.tobytes():matched+=1;continue
 if x.size!=y.size:pixdiff.append((i,'size',x.size,y.size));continue
 bad=[(j//x.width,j%x.width,p,q)for j,(p,q)in enumerate(zip(x.getdata(),y.getdata()))if p!=q];pixdiff.append((i,len(bad),bad[:5]));bad_count+=len(bad)
(e/'pixel-diff.json').write_text(json.dumps(pixdiff,ensure_ascii=False,indent=2),encoding='utf-8')
print('pixel files',total,'exact',matched,'pixels',pixels,'bad_count',bad_count,'diff first',pixdiff[:10],flush=True)
assert not diff and not pixdiff
run([cargo,'test','--offline']);run([cargo,'clippy','--offline','--all-targets','--','-D','warnings'])
result={'cases':len(cases),'by_op':{op:sum(c['op']==op for c in cases)for op in sorted({c['op']for c in cases})},'mismatch':0,'pixel_files':total,'exact_pixel_files':matched,'pixels_compared':pixels,'actual_skia':'3.119.4','cargo_test':'pass','clippy':'pass','oracle_sha256':hashlib.sha256((e/'csharp.jsonl').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');print(result,flush=True)
