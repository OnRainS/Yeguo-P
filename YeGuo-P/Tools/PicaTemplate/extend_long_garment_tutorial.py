from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py");s=p.read_text("utf8")
needle='''  # The direction-specific base order is not the same as the full-size one.
  # Direction 3 is a front render, direction 7 is a back render.'''
insert='''  # Optional lower-hem overlays: long shirts, coats, robes and mermaid-tail
  # garments may occupy the leg-position strips in the official H5 atlas.
  if part in ("clot", "coat"):
   garment = "上衣" if part == "clot" else "外套"
   entries.append((f"绘制_小人正面_{garment}_下摆","blank",False,True))
   entries.append((f"绘制_小人背面_{garment}_下摆","blank",False,True))
  # The direction-specific base order is not the same as the full-size one.
  # Direction 3 is a front render, direction 7 is a back render.'''
assert needle in s;s=s.replace(needle,insert)
needle='''      (part=="cset" and "_套装" in name) or
      False):continue'''
replace='''      (part=="cset" and "_套装" in name) or
      (part in ("clot","coat") and name.endswith("_下摆")) or
      False):continue'''
assert needle in s;s=s.replace(needle,replace)
needle='''     if "手臂" in suffix:target=[0,120] if front else [0,540]
     elif "腿部" in suffix:target=[0,300] if front else [0,720]'''
replace='''     if "下摆" in suffix:target=[0,300] if front else [0,720]
     elif "手臂" in suffix:target=[0,120] if front else [0,540]
     elif "腿部" in suffix:target=[0,300] if front else [0,720]'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
p=Path("ActionPoseExpander.cs");s=p.read_text("utf8")
needle='''        if (part is "cset" or "pant")
        {
            count += FillStrip(atlas, actor, sourceRow: 5, targetRow: 5, numberOfFrames: 12);
            count += FillStrip(atlas, actor, sourceRow: 12, targetRow: 12, numberOfFrames: 12);
        }'''
replace='''        if (part is "cset" or "pant" ||
            (part is "clot" or "coat" && HasPaint(atlas, 0, 5 * CellHeight)))
        {
            count += FillStrip(atlas, actor, sourceRow: 5, targetRow: 5, numberOfFrames: 12);
        }
        if (part is "cset" or "pant" ||
            (part is "clot" or "coat" && HasPaint(atlas, 0, 12 * CellHeight)))
        {
            count += FillStrip(atlas, actor, sourceRow: 12, targetRow: 12, numberOfFrames: 12);
        }'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
p=Path("Tools/PicaTemplate/make_tutorial_pack.py");s=p.read_text("utf8")
s=s.replace('''"rows":[1,2,3,8,9,10],"color":(85,166,255),"zone":"upper","note":"身体与手臂会分别写入 H5 区域；不要把参考人物合并进导出层。"''',
'''"rows":[1,2,3,5,8,9,10,12],"color":(85,166,255),"zone":"upper","note":"身体与手臂会分别写入 H5 区域；长款上衣可使用可选下摆层写入第5/12行。"''')
s=s.replace('''"rows":[1,2,3,8,9,10],"color":(174,139,255),"zone":"upper","note":"外套层级应在上衣外侧；长下摆需要单独核对动作格。"''',
'''"rows":[1,2,3,5,8,9,10,12],"color":(174,139,255),"zone":"upper","note":"外套层级应在上衣外侧；长下摆可使用可选下摆层写入第5/12行。"''')
needle='''        add_box(d,(195,200,206,214),c,"衣身");add_box(d,(193,202,198,218),c,"袖");add_box(d,(204,202,209,218),c,"袖")'''
replace='''        add_box(d,(195,200,206,214),c,"衣身");add_box(d,(193,202,198,218),c,"袖");add_box(d,(204,202,209,218),c,"袖")
        hem=(104,218,155)
        add_box(d,(48,126,89,193),hem,"可选下摆")
        add_box(d,(194,123,207,143),hem,"下摆")
        add_box(d,(194,209,208,229),hem,"下摆")'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
p=Path("Tools/PicaTemplate/build_pose_fixture.py");s=p.read_text("utf8")
needle='''   if names[idx]=="绘制_小人背面_上衣":
    draw.rectangle((194,199,207,211),fill=(255,80,180,255))'''
replace='''   if names[idx]=="绘制_小人背面_上衣":
    draw.rectangle((194,199,207,211),fill=(255,80,180,255))
   if names[idx]=="绘制_小人正面_上衣_下摆":
    draw.rectangle((194,125,207,140),fill=(255,80,180,255))
   if names[idx]=="绘制_小人背面_上衣_下摆":
    draw.rectangle((194,210,207,227),fill=(255,80,180,255))'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''        foreach (var strip in new[] { (row: 2, frames: 15), (row: 3, frames: 9),
            (row: 9, frames: 15), (row: 10, frames: 9) })'''
replace='''        foreach (var strip in new[] { (row: 2, frames: 15), (row: 3, frames: 9),
            (row: 9, frames: 15), (row: 10, frames: 9),
            (row: 5, frames: 12), (row: 12, frames: 12) })'''
assert needle in s;s=s.replace(needle,replace)
needle='''        Console.WriteLine("PASS: tutorial guide layer never leaks into exported atlas");'''
replace='''        Check(File.Exists(Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.ase")) &&
            File.Exists(Path.Combine(fixtureRoot, "output", "yeguo_coat_f_tutorial.ase")),
            "upper garment and coat templates include optional long-hem layers");
        Console.WriteLine("PASS: tutorial guide layer never leaks into exported atlas");'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
print("added optional long-garment hem layers and leg-pose expansion; tests updated")
