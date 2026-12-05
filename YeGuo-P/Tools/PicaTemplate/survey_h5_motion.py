from path_config import legacy_costume_root
import zipfile,json,collections,random,pathlib,io,statistics
from PIL import Image
root = legacy_costume_root()
parts=("cset","clot","coat","pant","hair","hats","glas","mask","wing","bear")
files={p:[] for p in parts}
for f in root.glob("*/asset.zip"):
 name=f.parent.name
 for p in parts:
  if "_"+p in name:
   files[p].append(f)
   break
print("TOTAL",sum(map(len,files.values())))
for part,items in files.items():
 n=len(items); group=items if n<=200 else random.Random(8345).sample(items,200)
 anim=0; multis=0; alpha=0; shapes=collections.Counter(); anim_examples=[]; bad=0
 for f in group:
  try:
   with zipfile.ZipFile(f) as z:
    d=json.loads(z.read("data.json"))
    sym=d.get("symbols",[])
    frames=[len(s.get("frames",[])) for s in sym if s.get("type")==5]
    aa=[s.get("className","") for s in sym]
    is_anim=(len(sym)>2 or any("_Animate" in (s or "") for s in aa) or any(k>1 for k in frames))
    anim+=is_anim
    if is_anim and len(anim_examples)<6:anim_examples.append((f.parent.name,len(sym),frames,aa[:6]))
    multis+=len(sym)>2
    alpha+=any(s.get("alpha") for s in sym)
    # dimensions primary
    main=next((s for s in sym if s.get("type")==0 and s.get("path") and "_Animate" not in (s.get("className") or "")),None)
    if main:
     with Image.open(io.BytesIO(z.read(main["path"]))) as im:shapes[im.size]+=1
  except Exception as e:bad+=1
 print(part,"N",n,"SAMPLED",len(group),"dynamic_candidates",anim,"multi_symbols",multis,"alpha",alpha,"bad",bad,"sizes",shapes.most_common(8),"examples",anim_examples[:3])
