from pathlib import Path
p=Path("Tools/PicaTemplate/make_tutorial_pack.py");s=p.read_text("utf8")
needle='''index += ["","## 官方 700×840 图集的常见行语义","",'''
replace='''index += ["","## 你发来的这张样例图","",
"该图的主图位于 x=600、y=300–449，即常见的主体预览区。左侧可见第1、2、3、5、8、9、10、12行有像素：其中第2/3与第9/10行是手臂姿态带，第5与第12行是腿部位置的姿态带。若它来自 f_clot001 上衣素材，则第5/12行的鱼尾/裙摆样式应视为该服装延伸到下半身的覆盖图层，不要因为位置在腿部就把它另归为裤装。仅凭导出的 PNG 仍不能可靠确认类别；请以对应 ZIP 的 data.json/className 为准。","",
"## 官方 700×840 图集的常见行语义","",'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
p=Path("README.md");s=p.read_text("utf8")
needle='''- 每个部件提供男女两份可编辑 ASE 模板和配套 JSON。完整中文教程与图集行号示意图在 Tools/PicaTemplate/tutorials/README.md，按部件的单独教程位于 tutorials/parts/。'''
replace='''- 每个部件提供男女两份可编辑 ASE 模板和配套 JSON。完整中文教程与图集行号示意图在 Tools/PicaTemplate/tutorials/README.md，按部件的单独教程位于 tutorials/parts/。一键打包位于 Tools/PicaTemplate/YeGuo-Part-Tutorial-Pack.zip。'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
p=Path("ACTION_POSE_DESIGN.md");s=p.read_text("utf8")
s += '''
## 长款上衣 / 外套的可选下摆

普通 clot/coat 仍以身体与手臂姿态为主，但官方长袍、长裙或鱼尾式服装可以把额外下摆覆盖画在腿部位置的姿态条带（前 y=300，背 y=720）。紧凑模板新增可选“绘制_小人正面_上衣_下摆 / 背面”及对应外套层；仅当这两个区域实际有绘制像素时，才对 12 格姿态进行初步几何展开。它们仍属于同一件上衣/外套，不应误当成裤装。参考 actor8 几何变形仍是初稿，需要手工校正。
'''
p.write_text(s,"utf8")
print("added explanation of the provided example and optional garment hem")
