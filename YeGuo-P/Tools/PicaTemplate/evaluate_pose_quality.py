from path_config import legacy_costume_root
from PIL import Image
from pathlib import Path
from zipfile import ZipFile
import io,numpy as np,json,statistics
root = legacy_costume_root()
with ZipFile("Assets/ActorBase/actor8.zip") as z:
 ref=np.array(Image.open(io.BytesIO(z.read("symbols/6.png"))).convert("RGBA"))[:,:,3]>0

def bounds(a):
 ys,xs=np.nonzero(a)
 if not len(xs):return None
 return xs.min(),ys.min(),xs.max()+1,ys.max()+1

def estimate(base,base_ref,tar_ref):
 bb=bounds(base_ref);tb=bounds(tar_ref)
 if not bb or not tb:return np.zeros((60,40),dtype=bool)
 bx,by,bxe,bye=bb;tx,ty,txe,tye=tb
 yy,xx=np.indices((60,40))
 sx=bx+np.floor((xx-tx+.5)*(bxe-bx)/(txe-tx)).astype(int)
 sy=by+np.floor((yy-ty+.5)*(bye-by)/(tye-ty)).astype(int)
 valid=(sx>=0)&(sx<40)&(sy>=0)&(sy<60)
 out=np.zeros((60,40),dtype=bool)
 out[valid]=base[sy[valid],sx[valid]]
 return out

for part,codes in [("clot",["f_clot001","f_clot002","m_clot001","f_clot030"]),("coat",["f_coat001"]),("pant",["f_pant001"]),("cset",["f_cset3589"])]:
 for name in codes:
  f=root/name/"asset.zip"
  if not f.exists():continue
  with ZipFile(f) as z:
   data=json.loads(z.read("data.json"))
   main=next(s for s in data["symbols"] if s.get("className")==name and s.get("path"))
   atlas=np.array(Image.open(io.BytesIO(z.read(main["path"]))).convert("RGBA"))[:,:,3]>12
  pairs=[]
  if part in ("clot","coat","cset"):pairs.extend([(2,2,15),(2,3,9),(9,9,15),(9,10,9)])
  if part in ("pant","cset"):pairs.extend([(5,5,12),(12,12,12)])
  values=[]
  for row0,targetrow,n in pairs:
   base=atlas[row0*60:row0*60+60,:40]
   base_ref=ref[row0*60:row0*60+60,:40]
   for frame in range(n):
    if row0==targetrow and frame==0:continue
    tar=atlas[targetrow*60:targetrow*60+60,frame*40:(frame+1)*40]
    ref_tar=ref[targetrow*60:targetrow*60+60,frame*40:(frame+1)*40]
    predicted=estimate(base,base_ref,ref_tar)
    union=np.logical_or(predicted,tar).sum()
    if not union:continue
    values.append(np.logical_and(predicted,tar).sum()/union)
  print(name,'frames',len(values),'mean IoU',round(float(np.mean(values)),3),'median',round(float(np.median(values)),3),'min',round(float(np.min(values)),3),'max',round(float(np.max(values)),3))
