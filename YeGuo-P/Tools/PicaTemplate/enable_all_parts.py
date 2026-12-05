from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py");s=p.read_text("utf8")
needle='  # Retain reference layers only for the current garment, plus relevant painting layers.'
insert='''  # Extra independent paint targets for multi-region garments (never copy references into output).
  if part=="cset":
   for slot in ("头部","身体","手臂","腿部"):
    entries.append((f"绘制_大人物_套装{slot}","blank",False,True))
   for word in ("正面","背面"):
    for slot in ("头部","身体","手臂","腿部"):
     entries.append((f"绘制_小人{word}_套装{slot}","blank",False,True))
  if part in ("clot","coat"):
   for word in ("正面","背面"):
    entries.append((f"绘制_小人{word}_手臂","blank",False,True))
  # Retain reference layers only for the current garment, plus relevant painting layers.'''
s=s.replace(needle,insert)
s=s.replace('if name.startswith("绘制_") and not any(name.endswith("_"+part_name) for part_name in draw_names):continue',
'''if name.startswith("绘制_") and not (any(name.endswith("_"+part_name) for part_name in draw_names) or
      (part=="cset" and "_套装" in name) or
      (part in ("clot","coat") and name.endswith("_手臂"))):continue''')
# replace after filtering to include required export flags and manifest mapping.
marker='  blocks=[]'
inject='''  # Regions align with the atlas crop contract in DiyAtlasDraft.Cells.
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
     if "手臂" in suffix:target=[0,120] if front else [0,540]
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
  mapped={r["name"] for r in mappings}
  entries=[(name,kind,locked,name in mapped) for name,kind,locked,_ in entries]
  blocks=[]'''
s=s.replace(marker,inject)
start=s.index('  cfg={"schema":2,')
end=s.index('  (OUT/(stem+".yeguo.json"))',start)
s=s[:start]+'''  cfg={"schema":3,"part":part,"sex":sex,"canvas":{"width":W,"height":H},
       "layout":"compact-hair" if part=="hair" else "compact-parts",
       "layers":[{"name":name,"export":entry[3]} for name,entry in zip(names,entries)],
       "regions":mappings}
'''+s[end:]
p.write_text(s,"utf8")
q=Path("PicaLayerExporter.cs");t=q.read_text("utf8")
t=t.replace('layoutName is "compact-hair" or "compact-reference"','layoutName is "compact-hair" or "compact-parts" or "compact-reference"')
t=t.replace('if (layoutName == "compact-reference")','if (layoutName == "compact-reference")')
q.write_text(t,"utf8")
q=Path("LibreSpriteExchange.cs");t=q.read_text("utf8").replace('stem + "_v11.ase"','stem + "_v12.ase"');q.write_text(t,"utf8")
print("mapped all parts")
