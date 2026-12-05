"""Compact 3-character drawing template. Export atlas is assembled separately."""
import json,struct,zlib
from pathlib import Path
from PIL import Image
ROOT=Path(__file__).parent
OUT=ROOT/"output"
ASSETS=ROOT.parent.parent/"Assets"
W,H=240,250
# Official-style template: big character left, gender tile / small front / small back on right.
BIG=(19,48)
SMALL_FRONT=(181,86)
SMALL_BACK=(181,172)
def u16(n):return struct.pack("<H",n)
def u32(n):return struct.pack("<I",n)
def chunk(t,b):return u32(len(b)+6)+u16(t)+b
def layer(name,locked=False):
 b=name.encode("utf8")
 return chunk(0x2004,u16(1 if locked else 3)+u16(0)+u16(0)+u16(W)+u16(H)+u16(0)+bytes([255])+bytes(3)+u16(len(b))+b)
def cel(i,img):
 return chunk(0x2005,u16(i)+struct.pack("<hh",0,0)+bytes([255])+u16(2)+bytes(7)+u16(W)+u16(H)+zlib.compress(img.tobytes(),9))
PARTS={
 "hair":("发型",{"后发","前发","发型"}, {"头","表情覆盖"}, {"头"}),
 "cset":("套装",{"套装"}, {"身体","腿"}, {"身体","腿","手臂"}),
 "clot":("上衣",{"上衣"}, {"身体","腿","头"}, {"头","身体","腿","手臂"}),
 "pant":("裤装",{"裤装"}, {"身体","腿"}, {"身体","腿","手臂"}),
 "coat":("外套",{"外套"}, {"身体","腿","头"}, {"头","身体","腿","手臂"}),
 "hats":("帽子",{"帽子"}, {"头","表情覆盖"}, {"头"}),
 "bear":("胡须",{"胡须"}, {"头","表情覆盖"}, {"头"}),
 "glas":("眼镜",{"眼镜"}, {"头","表情覆盖"}, {"头"}),
 "mask":("面饰",{"面饰"}, {"头","表情覆盖"}, {"头"}),
 "wing":("翅膀",{"翅膀背景","翅膀前景","翅膀"}, {"身体","腿"}, {"身体","腿","手臂"}),
}
for sex in ("f","m"):
 for part,(display,draw_names,big_refs,small_refs) in PARTS.items():
  actor=ASSETS/"ActorBase"
  directions=ASSETS/"ActorDirections"
  faces=ASSETS/"FaceLooks"
  def source_sprite(path,xy):
   image=Image.new("RGBA",(W,H))
   if path.exists():
    with Image.open(path) as f:
     source=f.convert("RGBA")
     image.alpha_composite(source,xy)
   return image
  # Ordered bottom -> top, matching RenderMainPreview: back hair -> body -> leg -> head -> face -> front hair.
  # Artwork is editable only on the four paint layers; character and directional bases remain locked.
  # Bottom-to-top logical layer order from MainWindow.RenderMainPreview.
  # References are locked; every item layer is a transparent, editable cel.
  entries=[
   ("参考_官方版式", "layout", True, False),
   ("绘制_大人物_后发","blank",False,True),
   ("绘制_大人物_翅膀背景","blank",False,False),
   ("参考_大人物_身体","body",True,False),
   ("参考_大人物_腿","leg",True,False),
   ("参考_大人物_头","head",True,False),
   ("参考_大人物_表情覆盖","face",True,False),
   ("绘制_大人物_裤装","blank",False,False),
   ("绘制_大人物_上衣","blank",False,False),
   ("绘制_大人物_外套","blank",False,False),
   ("绘制_大人物_胡须","blank",False,False),
   ("绘制_大人物_眼镜","blank",False,False),
   ("绘制_大人物_套装","blank",False,False),
   ("绘制_大人物_前发","blank",False,True),
   ("绘制_大人物_面饰","blank",False,False),
   ("绘制_大人物_帽子","blank",False,False),
   ("绘制_大人物_翅膀前景","blank",False,False),
  ]
  # Optional lower-hem overlays: long shirts, coats, robes and mermaid-tail
  # garments may occupy the leg-position strips in the official H5 atlas.
  if part in ("clot", "coat"):
   garment = "上衣" if part == "clot" else "外套"
   entries.append((f"绘制_小人正面_{garment}_下摆","blank",False,True))
   entries.append((f"绘制_小人背面_{garment}_下摆","blank",False,True))
  # The direction-specific base order is not the same as the full-size one.
  # Direction 3 is a front render, direction 7 is a back render.
  for d,word in ((3,"正面"),(7,"背面")):
   prefix="小人"+word
   for component,cn in (("leg","腿"),("body","身体"),("head","头"),("arm","手臂")):
    entries.append((f"参考_{prefix}_{cn}",f"small{d}_{component}",True,False))
   for garment in ("翅膀","裤装","上衣","外套","胡须","眼镜","套装","头发","帽子","面饰"):
    entries.append((f"绘制_{prefix}_{garment}","blank",False,False))
   entries.append((f"绘制_{prefix}_发型","blank",False,True))
  # Extra independent paint targets for multi-region garments (never copy references into output).
  if part=="cset":
   # Official atlas survey: 300/300 normal suits have small body/arm/leg,
   # but only 5/300 contain a small independent head component.
   # The default suit template therefore asks for seven editable layers:
   # big body, small front/back body, front/back arms, front/back legs.
   # Head-covering / special suits require a dedicated advanced variant.
   for word in ("正面","背面"):
    for slot in ("手臂","腿部"):
     entries.append((f"绘制_小人{word}_套装{slot}","blank",False,True))
  # Retain reference layers only for the current garment, plus relevant painting layers.
  filtered=[]
  for item in entries:
   name=item[0]
   if name=="参考_官方版式":continue
   if name.startswith("绘制_") and not (any(name.endswith("_"+part_name) for part_name in draw_names) or
      (part=="cset" and "_套装" in name) or
      (part in ("clot","coat") and name.endswith("_下摆")) or
      False):continue
   if name.startswith("参考_大人物_") and name.split("_")[-1] not in big_refs:continue
   if name.startswith("参考_小人") and name.split("_")[-1] not in small_refs:continue
   filtered.append(item)
  entries=filtered
  # Regions align with the atlas crop contract in DiyAtlasDraft.Cells.
  mappings=[]
  def add_mapping(name,target,small=False):
   source=[*(SMALL_FRONT if "正面" in name else SMALL_BACK),40,60] if small else [*BIG,100,150]
   mappings.append({"name":name,"source":source,"target":target})
  for name,kind,locked,previous_export in entries:
   if not name.startswith("绘制_"):continue
   small="小人" in name
   front="正面" in name
   target=None
   if part=="hair":
    target=({"后发":[600,150],"前发":[600,0]}.get(name.split("_")[-1]) if not small else
            ([0,0] if front else [0,420]))
   elif part in ("hats","bear","glas","mask"):
    target=([0,0] if front else [0,420]) if small else [600,0]
   elif part in ("clot","coat","cset"):
    suffix=name.split("_")[-1]
    if small:
     if "下摆" in suffix:target=[0,300] if front else [0,720]
     elif "手臂" in suffix:target=[0,120] if front else [0,540]
     elif "腿部" in suffix:target=[0,300] if front else [0,720]
     elif "头部" in suffix:target=[0,0] if front else [0,420]
     else:target=[0,60] if front else [0,480]
    else:
     target=[600,0] if "头部" in suffix else ([600,300] if "身体" in suffix or suffix in ("套装","上衣","外套") else None)
   elif part=="pant":
    target=([0,300] if front else [0,720]) if small else [600,300]
   elif part=="wing":
    target=([0,60] if front else [0,480]) if small else [600,450]
   if target is not None:add_mapping(name,target,small)
  if part in ("clot","coat"):
   for word,origin,place in (("正面",[181,86],[0,120]),("背面",[181,172],[0,540])):
    mappings.append({"name":f"绘制_小人{word}_{'上衣' if part=='clot' else '外套'}",
                     "source":[*origin,40,60],"target":place,
                     "split":"arm","mask":f"Assets/ActorDirections/dir{3 if word=='正面' else 7}_arm.png"})
   # Body and arm are overlapping render layers in the original H5.
   # Never subtract the arm silhouette from the body; that punches transparent holes.
  mapped={r["name"] for r in mappings}
  entries=[(name,kind,locked,name in mapped) for name,kind,locked,_ in entries]
  # Keep reference sprites interleaved with artwork in H5 draw order.
  # In particular, back hair and background wings must remain underneath the actor.
  # Retain only reference pieces needed for this part, never flatten across occlusion boundaries.
  # Aseprite displays later entries above earlier entries.
  entries=[item for item in entries if item[0] in mapped or item[0].startswith("参考_")]
  blocks=[]
  for i,(name,kind,locked,export) in enumerate(entries):
   canvas=Image.new("RGBA",(W,H))
   if kind=="layout":
    pass
   elif kind in ("head","body","leg"):
    canvas=source_sprite(actor/f"model_{sex}{kind}.png",BIG)
   elif kind=="face":
    fp=faces/f"001_{sex}.png"
    if not fp.exists():fp=actor/f"face_default_{sex}.png"
    # H5 ActorModel.setFace assigns the _f_show/_m_show overlay separately.
    # Keep the selected face overlay intact, even when its outline matches the base head.
    if fp.exists():
     canvas=source_sprite(fp,BIG)
   elif kind.startswith("small"):
    direction=int(kind[5])
    component=kind.split("_")[1]
    canvas=source_sprite(directions/f"dir{direction}_{component}.png",(SMALL_FRONT if direction==3 else SMALL_BACK))
   blocks.append(layer(name,locked)+cel(i,canvas))
  # Collapse only consecutive reference layers, preserving their exact place
  # between editable layers. Alpha-composite in original back-to-front order.
  composed=[]
  buffer=[]
  def flush_references():
   if not buffer:return
   merged=Image.new("RGBA",(W,H))
   for _,picture in buffer:merged.alpha_composite(picture)
   label="参考_底模" if len(buffer)>1 else buffer[0][0]
   composed.append((label,True,False,merged))
   buffer.clear()
  for idx,(name,kind,locked,export) in enumerate(entries):
   # The above temporary blocks encode the same source pictures, but for
   # grouping we reconstruct only the relevant reference pixels.
   if name.startswith("参考_"):
    if kind in ("head","body","leg"):
     picture=source_sprite(actor/f"model_{sex}{kind}.png",BIG)
    elif kind=="face":
     fp=faces/f"001_{sex}.png"
     if not fp.exists():fp=actor/f"face_default_{sex}.png"
     picture=source_sprite(fp,BIG)
    elif kind.startswith("small"):
     direction=int(kind[5]);component=kind.split("_")[1]
     picture=source_sprite(directions/f"dir{direction}_{component}.png",SMALL_FRONT if direction==3 else SMALL_BACK)
    else:picture=Image.new("RGBA",(W,H))
    buffer.append((name,picture))
   else:
    flush_references()
    composed.append((name,locked,export,Image.new("RGBA",(W,H))))
  flush_references()
  entries=[(name,"merged",locked,export) for name,locked,export,_ in composed]
  blocks=[layer(name,locked)+cel(i,picture) for i,(name,locked,export,picture) in enumerate(composed)]
  frame=u32(16+sum(len(b) for b in blocks))+u16(0xF1FA)+u16(len(blocks)*2)+u16(100)+bytes(6)+b"".join(blocks)
  header=bytearray(128)
  struct.pack_into("<IHHHHH",header,0,128+len(frame),0xA5E0,1,W,H,32)
  struct.pack_into("<H",header,16,100)
  names=[x[0] for x in entries]
  stem=f"yeguo_{part}_{sex}_compact"
  (OUT/(stem+".ase")).write_bytes(header+frame)
  cfg={"schema":3,"part":part,"sex":sex,"canvas":{"width":W,"height":H},
       "layout":"compact-hair" if part=="hair" else "compact-parts",
       "layers":[{"name":name,"export":entry[3]} for name,entry in zip(names,entries)],
       "regions":mappings,
       "motionExpansion":"auto-reference-poses-v1" if part in ("clot","coat","pant","cset") else "none"}
  (OUT/(stem+".yeguo.json")).write_text(json.dumps(cfg,ensure_ascii=False,indent=2),"utf8")
  print(stem,W,H)
