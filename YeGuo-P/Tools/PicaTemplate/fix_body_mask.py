from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py");s=p.read_text("utf8")
s=s.replace('''   for region in mappings:
    if region["name"].startswith("绘制_小人") and "split" not in region:
     region["split"]="body"
     region["mask"]="Assets/ActorDirections/dir3_arm.png" if "正面" in region["name"] else "Assets/ActorDirections/dir7_arm.png"
''','''   # Body and arm are overlapping render layers in the original H5.
   # Never subtract the arm silhouette from the body; that punches transparent holes.
''')
p.write_text(s,"utf8")
q=Path("LibreSpriteExchange.cs");t=q.read_text("utf8").replace('stem + "_v17.ase"','stem + "_v18.ase"');q.write_text(t,"utf8")
print("body is no longer cut by arm silhouette")
