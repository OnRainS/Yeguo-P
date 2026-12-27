from pathlib import Path
from PIL import Image
import json,math,struct,collections,itertools,sys
e=Path(sys.argv[1])
cases=[json.loads(x) for x in (e/'input.jsonl').read_text(encoding='utf-8').splitlines()]
def p(pix): return tuple((c*pix[3]+127)//255 for c in pix[:3])+(pix[3],)
def f32(x):return struct.unpack('f',struct.pack('f',x))[0]
def apply_rule(s,d,rule):
 sa=s[3]
 if rule=='floor256':mul=lambda d:(d*(256-sa))>>8
 elif rule=='round256':mul=lambda d:(d*(256-sa)+128)>>8
 elif rule=='floor255':mul=lambda d:d*(255-sa)//255
 elif rule=='round255':mul=lambda d:(d*(255-sa)+127)//255
 elif rule=='f256':mul=lambda d:d*(255-sa)>>8
 else:raise ValueError(rule)
 return tuple(min(255,s[i]+mul(d[i]))for i in range(4))
score=collections.Counter()
for i,c in enumerate(cases):
 if c['op']!='white':continue
 expected=e/'cs'/str(i)/'image.png'
 if not expected.exists():continue
 src=Image.open(e/'fixture'/c['source']).convert('RGBA')
 dst=Image.open(e/'fixture'/c['target']).convert('RGBA')
 actual=Image.open(expected).convert('RGBA')
 l,t,r,b=map(f32,c['rect']);w=f32(r-l);h=f32(b-t)
 for x in range(dst.width):
  for y in range(dst.height):
   exp=p(actual.getpixel((x,y)));d=p(dst.getpixel((x,y)))
   for edge in ['round','center_open','center_closed','center_left_open']:
    inrect={'round':math.floor(l+.5)<=x<math.floor(r+.5) and math.floor(t+.5)<=y<math.floor(b+.5),'center_open':l<=x+.5<r and t<=y+.5<b,'center_closed':l<=x+.5<=r and t<=y+.5<=b,'center_left_open':l<x+.5<=r and t<y+.5<=b}[edge]
    for sample in ['ceil64','floor64','ceil32','floor32','ceil32scale','floor32scale','ceil32inverse','floor32inverse']:
     if inrect:
      xx=(x+.5-l)*src.width/w;yy=(y+.5-t)*src.height/h
      if sample.endswith('32'):xx=f32(xx);yy=f32(yy)
      if sample.endswith('32scale'):xx=f32(f32(x+.5-l)*f32(src.width/w));yy=f32(f32(y+.5-t)*f32(src.height/h))
      if sample.endswith('32inverse'):xx=f32(f32((x+.5)*f32(src.width/w))-f32(l*f32(src.width/w)));yy=f32(f32((y+.5)*f32(src.height/h))-f32(t*f32(src.height/h)))
      fn=(lambda z:math.ceil(z)-1) if sample.startswith('ceil') else math.floor
      xx=max(0,min(src.width-1,fn(xx)));yy=max(0,min(src.height-1,fn(yy)))
      s=p(src.getpixel((xx,yy)))
     for rule in ['floor256','round256','floor255','round255','f256']:
      got=d if not inrect else (0,0,0,0) if c['mask'] and s==(255,255,255,255) else apply_rule(s,d,rule)
      score[edge,sample,rule]+=(got!=exp)
print(score.most_common()[-20:])
