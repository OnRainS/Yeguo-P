from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py")
s=p.read_text("utf8")
s=s.replace('{"后发","前发","方向3","方向7"}','{"后发","前发","发型"}')
s=s.replace('entries.append((f"绘制_{prefix}_方向{d}","blank",False,True))','entries.append((f"绘制_{prefix}_发型","blank",False,True))')
# Rendering/export mapping already recognizes small slots by their names, not numeric suffix.
p.write_text(s,"utf8")
q=Path("DiyAtlasDraft.cs")
t=q.read_text("utf8").replace("方向帧","素材")
t=t.replace('new[] { "方向1", "方向3（正面）", "方向5", "方向7（背面）" }','new[] { "小人背面（镜像）", "小人正面", "小人正面（镜像）", "小人背面" }')
q.write_text(t,"utf8")
q=Path("LibreSpriteExchange.cs");t=q.read_text("utf8").replace('stem + "_v12.ase"','stem + "_v13.ase"');q.write_text(t,"utf8")
print("removed direction-frame terminology")
