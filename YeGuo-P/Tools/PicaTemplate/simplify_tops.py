from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py")
s=p.read_text("utf8")
s=s.replace('  if part in ("clot","coat"):\n   for word in ("正面","背面"):\n    entries.append((f"绘制_小人{word}_手臂","blank",False,True))\n','')
s=s.replace('      (part in ("clot","coat") and name.endswith("_手臂"))','      False')
# Official atlas body output comes from the base artwork; sleeve output is a derived masked copy.
s=s.replace('  mapped={r["name"] for r in mappings}', '''  if part in ("clot","coat"):
   for word,origin,place in (("正面",[181,86],[0,120]),("背面",[181,172],[0,540])):
    mappings.append({"name":f"绘制_小人{word}_{'上衣' if part=='clot' else '外套'}",
                     "source":[*origin,40,60],"target":place,
                     "split":"arm","mask":f"Assets/ActorDirections/dir{3 if word=='正面' else 7}_arm.png"})
   for region in mappings:
    if region["name"].startswith("绘制_小人") and "split" not in region:
     region["split"]="body"
     region["mask"]="Assets/ActorDirections/dir3_arm.png" if "正面" in region["name"] else "Assets/ActorDirections/dir7_arm.png"
  mapped={r["name"] for r in mappings}''')
p.write_text(s,"utf8")
q=Path("LibreSpriteExchange.cs")
t=q.read_text("utf8").replace('stem + "_v13.ase"','stem + "_v14.ase"')
q.write_text(t,"utf8")
print("three paint layers for tops")
