from pathlib import Path
from PIL import Image,ImageChops
import os,random,json,subprocess,hashlib
r=Path(__file__).resolve().parents[1];e=r/'evidence-r002';e.mkdir(exist_ok=False);fixture=e/'fixture';fixture.mkdir()
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=str(r/'target'),DOTNET_CLI_HOME=str(r/'dotnet'),TEMP=str(r/'tmp'),TMP=str(r/'tmp'),DOTNET_NOLOGO='1',PYTHONIOENCODING='utf-8')
(r/'tmp').mkdir(exist_ok=True);cargo=r'F:\Rust\cargo\bin\cargo.exe'
# Reuse already verified actual .NET Skia DLLs read-only; no package restore into another worker.
skbase=Path(r'F:\Rust\YeGuoRustBuild\parallel\h5_package\oracle\bin\Release\net10.0')
proj=r/'oracle/Oracle.csproj';xml=proj.read_text(encoding='utf-8')
pkg='<PackageReference Include="SkiaSharp" Version="3.119.4"/><PackageReference Include="SkiaSharp.NativeAssets.Win32" Version="3.119.4"/>'
if pkg in xml:
 ref=f'<Reference Include="SkiaSharp"><HintPath>{skbase/"SkiaSharp.dll"}</HintPath></Reference><None Include="{skbase/"runtimes"/"win-x64"/"native"/"libSkiaSharp.dll"}" Link="libSkiaSharp.dll" CopyToOutputDirectory="PreserveNewest"/>'
 proj.write_text(xml.replace(pkg,ref),encoding='utf-8')
def run(args,data=None):
 p=subprocess.run(args,cwd=r,env=env,input=data,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr,flush=True);raise RuntimeError(args)
 return p.stdout
rng=random.Random(1011)
def png(name,w,h,kind='opaque',margin=0,seed=0):
 p=fixture/name;p.parent.mkdir(parents=True,exist_ok=True)
 im=Image.new('RGBA',(w,h))
 colors=[(255,0,0,255),(0,255,0,255),(0,0,255,255),(255,255,255,255),(0,0,0,0),(250,255,255,255)]
 def pixel(x,y):
  if x<margin or y<margin or x>=w-margin or y>=h-margin:return (0,0,0,0)
  k=(x//3+y//5+seed)%6
  if kind=='empty':return (0,0,0,0)
  if kind=='white':return (255,255,255,255)
  if kind=='opaque':return colors[k]
  if kind=='solid':return ((x*13+y*17+seed)%256,(x*5+y*3)%256,(x*7+y*11)%256,255)
  if kind=='alpha':return ((x*13+y*17+seed)%256,(x*5+y*3)%256,(x*7+y*11)%256,[0,1,7,13,63,127,128,191,254,255][(x+y+seed)%10])
  if kind=='low':return (200,100,50,[0,8,9][k%3])
 im.putdata([pixel(x,y)for y in range(h)for x in range(w)])
 im.save(p,format="PNG")
 return name
cases=[]
# White-mask actual source-over and DstOut with opaque and varied partial alpha.
for i in range(45):
 src=png(f'white/{i}s.png',rng.randrange(2,18),rng.randrange(2,18),'alpha' if i%3 else 'opaque',seed=i)
 dst=png(f'white/{i}d.png',22,27,'alpha' if i%3==1 else 'opaque',seed=i+2)
 x=rng.choice([-2,0,1,4,1.25,2.5]);y=rng.choice([-1,0,2,3.5]);w=rng.choice([8,10,17,13.75,14.25]);h=rng.choice([8,12,15.5,19])
 cases.append(dict(op='white',source=src,target=dst,rect=[x,y,x+w,y+h],mask=bool(i%2)))
actors='Assets/ActorBase'
for sex in ['m','f']:
 png(f'{actors}/model_{sex}head.png',100,150,'opaque',margin=4,seed=1)
 png(f'{actors}/face_default_{sex}.png',40,60,'alpha',margin=3,seed=2)
# Non-head thumbnails trim visible bounds, margin, fractional fit max3; exact white marker.
for i in range(40):
 w,h=rng.randrange(9,160),rng.randrange(9,160)
 kind=rng.choice(['opaque','alpha','empty','white','low'])
 p=png(f'body/{i}/catalog.png',w,h,kind,margin=min(w//3,h//3,7),seed=i)
 cases.append(dict(op='thumbnail',catalog=p,actor=actors,part=rng.choice(['clot','coat','cset','wing','pant','Clot']),sex=i%3,w=rng.randrange(19,91),h=rng.randrange(19,91),mask=bool(i%2)))
# Head source priority, layer dimensions and fallback. Includes packed-URI-shaped routing fixture.
for i in range(35):
 part=rng.choice(['hair','hats','glas','mask','bear','HAIR'])
 base=f'heads/{i}' if i<30 else f'uri/f_hair{i:03}'
 w,h=rng.choice([(100,150),(40,60),(68,68),(80,90)])
 p=png(base+'/catalog.png',w,h,'opaque',margin=3,seed=i)
 for file in ['head_back.png','body.png','head_front.png','dir7_head.png','dir3_head.png','00.png']:
  if rng.randrange(3)==0:
   dw,dh=rng.choice([(100,150),(40,60),(68,68)])
   png(base+'/'+file,dw,dh,'alpha' if i%2 else 'opaque',margin=2,seed=i)
 if i>=30:png(f'Assets/Dynamic/f_hair{i:03}/00.png',100,150,'opaque',seed=i+9)
 cases.append(dict(op='thumbnail',catalog=p,actor=actors if i%5 else 'missing-actor',part=part,sex=i%3,w=80,h=80,mask=True,uri=f'ygcostume://f_hair{i:03}/catalog.png' if i>=30 else None))
# Atlas export exact dimensions and optional rear portrait, all ten parts, failure variants.
parts=['cset','hair','clot','pant','coat','hats','bear','glas','mask','wing']
required={
 'cset':['body.png','dir3_body.png','dir7_body.png','dir3_arm.png','dir7_arm.png','dir3_leg.png','dir7_leg.png'],
 'clot':['body.png','dir3_body.png','dir7_body.png','dir3_arm.png','dir7_arm.png'],
 'coat':['body.png','dir3_body.png','dir7_body.png','dir3_arm.png','dir7_arm.png'],
 'pant':['body.png','dir3_leg.png','dir7_leg.png'],
 'wing':['wing_mask.png','dir3_wing.png','dir7_wing.png']}
for part in ['hair','hats','bear','glas','mask']:required[part]=['head_front.png','dir3_head.png','dir7_head.png']
for i,part in enumerate(parts*2):
 base=f'export/{i}'
 for file in required[part]:
  w,h=(40,60) if file.startswith('dir') else (100,150)
  if i>=10 and i%2==0 and file==required[part][-1]:continue
  kind='white' if i>=10 and i%2 and file==required[part][-1] else 'alpha'
  png(base+'/'+file,w,h,kind,seed=i)
 if part=='hair':png(base+'/head_back.png',100,150,'alpha',seed=55)
 cases.append(dict(op='export',part=part,layers=base,mask=True))
# Actual transparent PNG face import, stored outputs, names, invalid files and actor fallback.
for i,(w,h,kind) in enumerate([(100,150,'opaque'),(40,60,'opaque'),(68,68,'opaque'),(100,150,'alpha'),(40,60,'alpha'),(68,68,'alpha'),(68,68,'empty'),(100,150,'solid'),(90,90,'alpha'),(100,150,'alpha'),(40,60,'alpha')]):
 p=png(f'faces/{i}/'+('角色表情.png' if i==9 else '.png' if i==10 else 'Face '+str(i)+'.png'),w,h,kind,seed=i)
 cases.append(dict(op='face',source=p,actor=actors if i%4 else 'missing-actor'))
p=fixture/'faces/notpng.jpeg';p.parent.mkdir(exist_ok=True);Image.new('RGB',(68,68)).save(p)
cases.extend([dict(op='face',source='faces/notpng.jpeg',actor=actors),dict(op='face',source='faces/missing.png',actor=actors)])
# List persistent synthetic integer ids, invalid dirs, name BOM, same names.
for id,name in [('100000','beta'),('100001','ALPHA'),('100002','alpha'),('100003','Beta'),('99999','bad'),('abc','bad'),('100006','missing')]:
 p=fixture/'list'/id;p.mkdir(parents=True,exist_ok=True);(p/'name.txt').write_text(name,encoding='utf-8-sig')
 if id!='100006':png(f'list/{id}/large.png',1,1)
cases.append(dict(op='list',root='list'))
data=''.join(json.dumps(c,ensure_ascii=False)+'\n'for c in cases);(e/'input.jsonl').write_text(data,encoding='utf-8')
run(['dotnet','build',str(proj),'-c','Release','--nologo','-v','q'])
expected=run(['dotnet',str(r/'oracle/bin/Release/net10.0/Oracle.dll'),str(fixture),str(e/'cs')],data);(e/'csharp.jsonl').write_text(expected,encoding='utf-8')
run([cargo,'fmt','--all']);run([cargo,'build','--release','--offline','--examples'])
actual=run([str(r/'target/release/examples/oracle_runner.exe'),str(fixture),str(e/'rust')],data);(e/'rust.jsonl').write_text(actual,encoding='utf-8')
a=[json.loads(s)for s in expected.splitlines()];b=[json.loads(s)for s in actual.splitlines()]
assert len(a)==len(b)==len(cases)
diff=[i for i,(x,y)in enumerate(zip(a,b))if x!=y];print('result diff',[(i,cases[i],a[i],b[i])for i in diff[:8]],flush=True)
pixdiff=[];total=0;pixels=0;matched=0
for i in range(len(cases)):
 ap=e/'cs'/str(i);bp=e/'rust'/str(i);aa={x.name:x for x in ap.glob('*.png')};bb={x.name:x for x in bp.glob('*.png')}
 if aa.keys()!=bb.keys():pixdiff.append((i,'files',sorted(aa),sorted(bb)));continue
 for name in aa:
  x=Image.open(aa[name]).convert('RGBA');y=Image.open(bb[name]).convert('RGBA');total+=1
  if x.size!=y.size:pixdiff.append((i,name,'size',x.size,y.size));continue
  pixels+=x.width*x.height
  bad=[(j//x.width,j%x.width,p,q)for j,(p,q)in enumerate(zip(x.getdata(),y.getdata()))if p!=q]
  if bad:pixdiff.append((i,name,len(bad),bad[:4]))
  else:matched+=1
(e/'pixel-diff.json').write_text(json.dumps(pixdiff,ensure_ascii=False,indent=2),encoding='utf-8')
print('pixel files',total,'exact',matched,'pixels',pixels,'diff first',pixdiff[:10],flush=True)
assert not diff and not pixdiff
run([cargo,'test','--offline']);run([cargo,'clippy','--offline','--all-targets','--','-D','warnings'])
result={'cases':len(cases),'by_op':{op:sum(c['op']==op for c in cases)for op in sorted({c['op']for c in cases})},'mismatch':0,'pixel_files':total,'exact_pixel_files':matched,'pixels_compared':pixels,'actual_skia':'3.119.4','cargo_test':'pass','clippy':'pass','oracle_sha256':hashlib.sha256((e/'csharp.jsonl').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');print(result,flush=True)
