from pathlib import Path
p=Path(__file__).with_name("make_compact.py")
s=p.read_text("utf8")
s=s.replace('{"后发","前发","发型方向帧","头发"}','{"后发","前发","方向3","方向7"}')
s=s.replace('entries.append((f"绘制_{prefix}_发型方向帧","blank",False,True))','entries.append((f"绘制_{prefix}_方向{d}","blank",False,True))')
s=s.replace('"绘制_小人正面_发型方向帧"','"绘制_小人正面_方向3"')
s=s.replace('"绘制_小人背面_发型方向帧"','"绘制_小人背面_方向7"')
p.write_text(s,"utf8")
q=Path(__file__).resolve().parents[2]/"LibreSpriteExchange.cs"
t=q.read_text("utf8").replace('stem + "_v10.ase"','stem + "_v11.ase"')
q.write_text(t,"utf8")
print("updated four-layer hair template and v11")
