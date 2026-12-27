from pathlib import Path
from PIL import Image
import subprocess,os,json,struct,collections,math
r=Path.cwd();e=r/'lut-test';e.mkdir(exist_ok=False);fixture=e/'fixture';fixture.mkdir()
# Each pixel (pre,alpha) contains a straight-alpha channel selected to give that premultiplied byte.
im=Image.new('RGBA',(256,256))
im.putdata([(min(255,(p*255+a//2)//a) if a else 0,0,0,a)for a in range(256)for p in range(256)])
im.save(fixture/'in.png');Image.new('RGBA',(256,256)).save(fixture/'out.png')
case={'op':'white','source':'in.png','target':'out.png','rect':[0,0,256,256],'mask':False}
env=os.environ.copy();env.update(DOTNET_CLI_HOME=str(r/'dotnet'),TEMP=str(r/'tmp'),TMP=str(r/'tmp'),DOTNET_NOLOGO='1')
q=subprocess.run(['dotnet',str(r/'oracle/bin/Release/net10.0/Oracle.dll'),str(fixture),str(e/'cs')],cwd=r,env=env,input=json.dumps(case)+'\n',text=True,capture_output=True)
print(q.stdout,q.stderr,flush=True)
expected=Image.open(e/'cs'/'0'/'image.png').convert('RGBA')
f=lambda x:struct.unpack('f',struct.pack('f',x))[0]
scores=collections.Counter();mismatch=[]
for a in range(1,256):
 for p in range(a+1):
  target=expected.getpixel((p,a))[0];num=p*255;q,rr=divmod(num,a)
  cand={
   'halfup':(num+a//2)//a,
   'halfdown':(num+(a-1)//2)//a,
   'ties_even':round(num/a),
   'float32_direct':round(f(f(255/a)*p)),
   'float32_norm_round':round(f(f(f(p/255)/f(a/255))*255)),
   'float32_norm_scale':round(f(f(f(p/255)*f(1/f(a/255)))*255)),
   'integer_scale16':((255<<16)//a*p+(1<<15))>>16,
   'integer_scale24':((255<<24)//a*p+(1<<23))>>24,
   'float32_halfup_norm':math.floor(f(f(f(p/255)*f(1/f(a/255)))*255)+.5),
   'float32_halfup_norm_div':math.floor(f(f(f(p/255)/f(a/255))*255)+.5),
   'float32_round16':math.floor(f(f(p*f(255/a))+.5))
  }
  for k,v in cand.items():scores[k]+=v!=target
  if cand['halfup']!=target:mismatch.append((a,p,target,cand['halfup'],cand['halfdown']))
print(scores,flush=True);print('halfup mismatches',len(mismatch),mismatch[:30],flush=True)
(e/'lut.json').write_text(json.dumps({'scores':scores,'mismatch':mismatch}),encoding='utf-8')
