from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py")
s=p.read_text("utf8")
a=s.index("  # Reduce timeline clutter:")
b=s.index("  blocks=[]",a)
s=s[:a]+'''  # Keep reference sprites interleaved with artwork in H5 draw order.
  # In particular, back hair and background wings must remain underneath the actor.
  # Retain only reference pieces needed for this part, never flatten across occlusion boundaries.
  # Aseprite displays later entries above earlier entries.
  entries=[item for item in entries if item[0] in mapped or item[0].startswith("参考_")]
'''+s[b:]
# remove obsolete reference paint handling to avoid phantom layer groups
a=s.index("  def paint_reference(kind):")
b=s.index("  for i,(name,kind,locked,export) in enumerate(entries):",a)
s=s[:a]+s[b:]
a=s.index('   if kind.startswith("reference:"):')
b=s.index('   elif kind in ("head","body","leg"):',a)
s=s[:a]+'''   if kind=="layout":
    pass
'''+s[b:]
q=Path("LibreSpriteExchange.cs")
t=q.read_text("utf8").replace('stem + "_v15.ase"','stem + "_v16.ase"')
q.write_text(t,"utf8")
p.write_text(s,"utf8")
print("restored interleaved z-order")
