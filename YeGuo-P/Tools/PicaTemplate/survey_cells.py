from path_config import legacy_costume_root
import zipfile,io,json,pathlib,collections,random
from PIL import Image
root = legacy_costume_root()
samples=["f_cset001","f_cset3589","f_clot001","f_coat001","f_pant001","f_hair001","u_wing001","f_glas231"]
for name in samples:
 f=root/name/"asset.zip"
 if not f.exists():continue
 with zipfile.ZipFile(f) as z:
  d=json.loads(z.read("data.json"))
  sym=next(s for s in d["symbols"] if s.get("className")==name and s.get("path"))
  im=Image.open(io.BytesIO(z.read(sym["path"]))).convert("RGBA")
  print("\n",name,im.size)
  if im.width==700:
   for j in range(14):
    ys=j*60
    counts=[]
    for i in range(15):
     x=i*40
     a=im.crop((x,ys,x+40,ys+60)).getchannel("A")
     counts.append(sum(v>16 for v in a.getdata()))
    non=[f"{i}:{n}" for i,n in enumerate(counts) if n>3]
    print(f" row {j:02d}: {', '.join(non[:20])}")
  print("preview",[(n,sum(v>16 for v in im.crop((600,j*150,700,(j+1)*150)).getchannel("A").getdata())) for j,n in enumerate(("headFront","headBack","body","wing"))])
