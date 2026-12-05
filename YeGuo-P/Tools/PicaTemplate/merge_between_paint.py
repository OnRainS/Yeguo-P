from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py")
s=p.read_text("utf8")
s=s.replace('  blocks=[]\n  for i,(name,kind,locked,export) in enumerate(entries):','''  blocks=[]
  for i,(name,kind,locked,export) in enumerate(entries):''')
s=s.replace('   blocks.append(layer(name,locked)+cel(i,canvas))','''   blocks.append(layer(name,locked)+cel(i,canvas))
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
  blocks=[layer(name,locked)+cel(i,picture) for i,(name,locked,export,picture) in enumerate(composed)]''')
# prevent redoing image composition for original drawings: they are all transparent by definition
p.write_text(s,"utf8")
q=Path("LibreSpriteExchange.cs");t=q.read_text("utf8").replace('stem + "_v16.ase"','stem + "_v17.ase"');q.write_text(t,"utf8")
print("merged consecutive references only")
