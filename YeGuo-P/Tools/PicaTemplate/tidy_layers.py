from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py")
s=p.read_text("utf8")
needle='  blocks=[]\n  for i,(name,kind,locked,export) in enumerate(entries):'
replacement='''  # Reduce timeline clutter: one locked composite guide per character, all edit layers on top.
  guides={}
  for name,kind,locked,export in entries:
   if not locked or not name.startswith("参考_"):continue
   area="大人物" if "大人物" in name else ("小人正面" if "小人正面" in name else "小人背面")
   guides.setdefault(area,[]).append(kind)
  reference_entries=[(f"参考_{area}_底模","reference:"+area,True,False) for area in ("大人物","小人正面","小人背面") if area in guides]
  drawing_entries=[entry for entry in entries if entry[0] in mapped]
  # Aseprite places later layers higher in the stack.
  entries=reference_entries+drawing_entries
  blocks=[]
  def paint_reference(kind):
   if kind in ("head","body","leg"):
    return source_sprite(actor/f"model_{sex}{kind}.png",BIG)
   if kind=="face":
    fp=faces/f"001_{sex}.png"
    if not fp.exists():fp=actor/f"face_default_{sex}.png"
    return source_sprite(fp,BIG)
   if kind.startswith("small"):
    d=int(kind[5]);component=kind.split("_")[1]
    return source_sprite(directions/f"dir{d}_{component}.png",SMALL_FRONT if d==3 else SMALL_BACK)
   return Image.new("RGBA",(W,H))
  for i,(name,kind,locked,export) in enumerate(entries):'''
assert needle in s
s=s.replace(needle,replacement)
s=s.replace('   if kind=="layout":\n    pass  # Transparent layout layer: no painted background, grid, or gender tile.','''   if kind.startswith("reference:"):
    for component in guides[kind.split(":",1)[1]]:
     canvas.alpha_composite(paint_reference(component))
   elif kind=="layout":
    pass''')
p.write_text(s,"utf8")
q=Path("DiyAtlasDraft.cs")
t=q.read_text("utf8").replace('"正面身体预览"','"大人物上衣"')
q.write_text(t,"utf8")
q=Path("LibreSpriteExchange.cs")
t=q.read_text("utf8").replace('stem + "_v14.ase"','stem + "_v15.ase"')
q.write_text(t,"utf8")
print("simplified guide layers and renamed preview")
