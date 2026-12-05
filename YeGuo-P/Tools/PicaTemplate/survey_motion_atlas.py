from path_config import legacy_costume_root
import zipfile,io,json,pathlib,collections,random
from PIL import Image,ImageChops
root = legacy_costume_root()
parts=["cset","clot","coat","pant","hair","hats","glas","mask","wing","bear"]
print("parts sample dynamic atlas multi-column usage")
for p in parts:
 files=[x for x in root.glob("*/asset.zip") if "_"+p in x.parent.name]
 sample=files if len(files)<=300 else random.Random(9321).sample(files,300)
 n=0; arm_front=0;arm_back=0;leg_front=0;leg_back=0;dynamic=0
 counts=collections.Counter(); categories=collections.Counter(); pose_changes=collections.Counter()
 for f in sample:
  try:
   with zipfile.ZipFile(f) as z:
    d=json.loads(z.read("data.json"))
    main=next((x for x in d["symbols"] if x.get("className")==f.parent.name and x.get("path")),None)
    if not main:continue
    with Image.open(io.BytesIO(z.read(main["path"]))) as im:im=im.convert("RGBA")
   if im.size!=(700,840):continue
   n+=1
   bands={}
   for row,id in [(2,"front_arm"),(3,"front_arm_secondary"),(9,"back_arm"),(10,"back_arm_secondary"),(5,"front_leg"),(12,"back_leg"),(1,"front_body"),(8,"back_body"),(0,"front_head"),(7,"back_head")]:
    alpha=im.crop((0,row*60,600,row*60+60)).getchannel("A")
    cc=[sum(a>16 for a in alpha.crop((x*40,0,(x+1)*40,60)).getdata()) for x in range(15)]
    bands[id+str(row)]=cc
   af=sum(x>3 for x in bands["front_arm2"])
   ab=sum(x>3 for x in bands["back_arm9"])
   lf=sum(x>3 for x in bands["front_leg5"])
   lb=sum(x>3 for x in bands["back_leg12"])
   if af>1:arm_front+=1
   if ab>1:arm_back+=1
   if lf>1:leg_front+=1
   if lb>1:leg_back+=1
   counts[(af,ab,lf,lb)]+=1
  except Exception:pass
 print(p,"N",n,"arm-front>1",arm_front,"arm-back>1",arm_back,"leg-front>1",leg_front,"leg-back>1",leg_back,"top patterns",counts.most_common(4))
