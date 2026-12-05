from path_config import legacy_costume_root
import zipfile,io,json,pathlib,random,collections
from PIL import Image
root = legacy_costume_root()
files=list(root.glob("*_cset*/asset.zip"))
ss=random.Random(5).sample(files,300)
cnt=collections.Counter()
for f in ss:
 try:
  with zipfile.ZipFile(f) as z:
   ds=json.loads(z.read("data.json"));symbol=next(i for i in ds["symbols"] if i.get("path") and i.get("className")==f.parent.name)
   im=Image.open(io.BytesIO(z.read(symbol["path"]))).convert("RGBA")
   if im.size!=(700,840):continue
   for key,box in {"big_head":(600,0,700,150),"big_body":(600,300,700,450),"front_head":(0,0,40,60),"back_head":(0,420,40,480),"front_body":(0,60,40,120),"front_arm":(0,120,40,180),"front_leg":(0,300,40,360),"back_body":(0,480,40,540),"back_arm":(0,540,40,600),"back_leg":(0,720,40,780)}.items():
    if im.crop(box).getchannel('A').getbbox():cnt[key]+=1
 except:pass
print(dict(cnt))
