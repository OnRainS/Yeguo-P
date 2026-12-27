from pathlib import Path
from PIL import Image
import struct,json,math,collections,itertools
f=lambda x:struct.unpack('f',struct.pack('f',x))[0]
def p(v):return tuple((c*v[3]+127)//255 for c in v[:3])+(v[3],)
def src_over(s,d):return tuple(min(255,s[i]+(d[i]*(256-s[3])>>8))for i in range(4))
e=Path('evidence-r002');cases=[json.loads(s)for s in(e/'input.jsonl').read_text(encoding='utf-8').splitlines()]
score=collections.Counter();focus=collections.defaultdict(collections.Counter)
for i,c in enumerate(cases):
 if not (c['op']=='white' or (c['op']=='thumbnail' and i<85)):continue
 out=Image.open(e/'cs'/str(i)/'image.png').convert('RGBA')
 if c['op']=='white':
  src=Image.open(e/'fixture'/c['source']).convert('RGBA');dst=Image.open(e/'fixture'/c['target']).convert('RGBA');l,t,r,b=map(f,c['rect']);dw=f(r-l);dh=f(b-t)
 else:
  src=Image.open(e/'fixture'/c['catalog']).convert('RGBA');dst=Image.new('RGBA',out.size)
  if c['mask'] and c['part'] in ['clot','coat','cset']:src.putdata([(0,0,0,0)if v==(255,255,255,255)else v for v in src.getdata()])
  pts=[(x,y)for y in range(src.height)for x in range(src.width)if src.getpixel((x,y))[3]>8]
  if pts:
   l=min(x for x,y in pts);r=max(x for x,y in pts)+1;t=min(y for x,y in pts);b=max(y for x,y in pts)+1;m=max(2,min(7,min(r-l-1,b-t-1)//8));src=src.crop((max(0,l-m),max(0,t-m),min(src.width,r+m),min(src.height,b+m)))
  w,h=src.size;tw,th=out.size;sc=min(f(tw/w),f(th/h),3.0);dw=f(w*sc);dh=f(h*sc);l=f(f(tw-dw)/2);r=f(f(tw+dw)/2);t=f(f(th-dh)/2);b=f(f(th+dh)/2);dw=f(r-l);dh=f(b-t)
 width,height=src.size
 x0=max(0,math.floor(l+.5));y0=max(0,math.floor(t+.5));x1=min(out.width,math.floor(r+.5));y1=min(out.height,math.floor(b+.5))
 for mode,accum,bias in itertools.product(range(8), ['direct','fixed16','fixed32','floatstep'], [0,1/65536]):
  def samples(start,dest,size,first,last,axis):
   scale=f(dest/size);ratio=f(size/dest);inv=f(1/scale)
   sx=ratio if mode//4==0 else inv
   tx=f(-start*sx) if mode%2==0 else f(-start/scale)
   mapped=lambda pos:f(f((pos+.5)*sx)+tx) if mode%4<2 else f((pos+.5)*sx+tx)
   origin=mapped(first)-bias
   if axis=='x' and accum=='fixed16':return [max(0,min(size-1,(math.floor(origin*65536)+(pos-first)*math.floor(sx*65536))//65536))for pos in range(first,last)]
   if axis=='x' and accum=='fixed32':return [max(0,min(size-1,(math.floor(origin*2**32)+(pos-first)*math.floor(sx*2**32))//2**32))for pos in range(first,last)]
   if axis=='x' and accum=='floatstep':return [max(0,min(size-1,math.floor(origin+(pos-first)*sx) if bias else math.ceil(origin+(pos-first)*sx)-1))for pos in range(first,last)]
   return [max(0,min(size-1,math.floor(mapped(pos)-bias) if bias else math.ceil(mapped(pos))-1))for pos in range(first,last)]
  xs=samples(l,dw,width,x0,x1,'x');ys=samples(t,dh,height,y0,y1,'y')
  error=0
  for yy,sy in zip(range(y0,y1),ys):
   for xx,sx in zip(range(x0,x1),xs):
    v=p(src.getpixel((sx,sy)));d=p(dst.getpixel((xx,yy)))
    if c['op']=='white'and c['mask']and v==(255,255,255,255):got=(0,0,0,0)
    else:got=src_over(v,d)
    error+=got!=p(out.getpixel((xx,yy)))
  k=(mode,accum,bias);score[k]+=error;focus[i][k]+=error
print('ALL',sorted(score.items(),key=lambda x:x[1])[:12],flush=True)
for i in [67,70,76]:print(i,sorted(focus[i].items(),key=lambda x:x[1])[:12],flush=True)
