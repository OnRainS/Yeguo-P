from pathlib import Path
p=Path('Tools/PicaTemplate/make_compact.py')
s=p.read_text('utf8')
s=s.replace('for sex in ("f","m"):', '''PARTS={
 "hair":("发型",{"后发","前发","发型方向帧"}, {"头","表情覆盖"}, {"头"}),
 "cset":("套装",{"套装"}, {"身体","腿"}, {"头","身体","腿","手臂"}),
 "clot":("上衣",{"上衣"}, {"身体","腿","头"}, {"头","身体","腿","手臂"}),
 "pant":("裤装",{"裤装"}, {"身体","腿"}, {"身体","腿","手臂"}),
 "coat":("外套",{"外套"}, {"身体","腿","头"}, {"头","身体","腿","手臂"}),
 "hats":("帽子",{"帽子"}, {"头","表情覆盖"}, {"头"}),
 "bear":("胡须",{"胡须"}, {"头","表情覆盖"}, {"头"}),
 "glas":("眼镜",{"眼镜"}, {"头","表情覆盖"}, {"头"}),
 "mask":("面饰",{"面饰"}, {"头","表情覆盖"}, {"头"}),
 "wing":("翅膀",{"翅膀背景","翅膀前景","翅膀"}, {"身体","腿"}, {"身体","腿","手臂"}),
}
for sex in ("f","m"):
 for part,(display,draw_names,big_refs,small_refs) in PARTS.items():''')
# indent entire former sex body by one level, then inject filtering after entries
start=s.index(' for part,(display,draw_names,big_refs,small_refs) in PARTS.items():')+len(' for part,(display,draw_names,big_refs,small_refs) in PARTS.items():')
old=s[start:]
s=s[:start]+''.join((' '+line if line.strip() else line) for line in old.splitlines(keepends=True))
needle='  blocks=[]'
replacement='''  # Retain reference layers only for the current garment, plus relevant painting layers.
  filtered=[]
  for item in entries:
   name=item[0]
   if name=="参考_官方版式":continue
   if name.startswith("绘制_") and not any(("_"+part_name)==name[-len(part_name)-1:] for part_name in draw_names):continue
   if name.startswith("参考_大人物_") and name.split("_")[-1] not in big_refs:continue
   if name.startswith("参考_小人") and name.split("_")[-1] not in small_refs:continue
   filtered.append(item)
  entries=filtered
  blocks=[]'''
# use source snippet indentation check
s=s.replace(needle,replacement)
s=s.replace('stem=f"yeguo_hair_{sex}_compact"','stem=f"yeguo_{part}_{sex}_compact"')
s=s.replace('"part":"hair"','"part":part')
# mapping for non-hair is intentionally absent; no claim of export to official atlas.
s=s.replace('      "layout":"compact-hair"','      "layout":"compact-hair" if part=="hair" else "compact-reference"')
p.write_text(s,'utf8')
print('written')
