from pathlib import Path
from PIL import Image
import struct,json,math,collections
f=lambda x:struct.unpack('f',struct.pack('f',x))[0]
def p(v):return tuple((c*v[3]+127)//255 for c in v[:3])+(v[3],)
e=Path('evidence-r002');cases=[json.loads(s)for s in(e/'input.jsonl').read_text(encoding='utf-8').splitlines()]
for i in (67,70,76):
 c=cases[i];src=Image.open(e/'fixture'/c['catalog']).convert('RGBA');out=Image.open(e/'cs'/str(i)/'image.png').convert('RGBA')
 if c['mask'] and c['part'] in ['clot','coat','cset']:src.putdata([(0,0,0,0)if v==(255,255,255,255)else v for v in src.getdata()])
 pts=[(x,y)for y in range(src.height)for x in range(src.width)if src.getpixel((x,y))[3]>8]
 if pts:
  l=min(x for x,y in pts);r=max(x for x,y in pts)+1;t=min(y for x,y in pts);b=max(y for x,y in pts)+1;m=max(2,min(7,min(r-l-1,b-t-1)//8));src=src.crop((max(0,l-m),max(0,t-m),min(src.width,r+m),min(src.height,b+m)))
 w,h=src.size;tw,th=out.size;sc=min(f(tw/w),f(th/h),3.0);dw=f(w*sc);dh=f(h*sc);l=f(f(tw-dw)/2);r=f(f(tw+dw)/2);t=f(f(th-dh)/2);b=f(f(th+dh)/2);dw=f(r-l);dh=f(b-t)
 scores=collections.Counter()
 print(i,(w,h),(tw,th),(l,t,r,b),sc,flush=True)
 for y in range(math.floor(t+.5),math.floor(b+.5)):
  for x in range(math.floor(l+.5),math.floor(r+.5)):
   expected=p(out.getpixel((x,y)))
   for variant in range(12):
    def sample(pos,start,dest,source,variant):
     ratio=source/dest;sc1=f(dest/source);inv=f(1/sc1);invr=f(ratio)
     if variant==0:v=(pos+.5-start)*ratio
     if variant==1:v=f((pos+.5-start)*ratio)
     if variant==2:v=f(f(pos+.5-start)*invr)
     if variant==3:v=f(f(pos+.5-start)*inv)
     if variant==4:v=f(f((pos+.5)*invr)-f(start*invr))
     if variant==5:v=f(f((pos+.5)*inv)-f(start*inv))
     if variant==6:v=f((pos+.5)*invr-f(start*invr))
     if variant==7:v=f((pos+.5)*inv-f(start*inv))
     if variant==8:v=f((pos+.5)*invr+f(-start/sc1))
     if variant==9:v=f((pos+.5)*inv+f(-start/sc1))
     if variant==10:v=f((pos+.5)*invr)+f(-start/sc1)
     if variant==11:v=f((pos+.5)*inv)+f(-start/sc1)
     return v
    sx=sample(x,l,dw,w,variant);sy=sample(y,t,dh,h,variant)
    for rule in ['ceil','floor']:
     fn=(lambda q:math.ceil(q)-1)if rule=='ceil'else math.floor
     xx=min(w-1,max(0,fn(sx)));yy=min(h-1,max(0,fn(sy)))
     scores[variant,rule]+=p(src.getpixel((xx,yy)))!=expected
 print(sorted(scores.items(),key=lambda x:x[1])[:12],flush=True)
