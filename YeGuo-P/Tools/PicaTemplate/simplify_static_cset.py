from pathlib import Path
p=Path("Tools/PicaTemplate/make_compact.py");s=p.read_text("utf8")
a=s.index('  if part=="cset":\n')
b=s.index('  # Retain reference layers only',a)
s=s[:a]+'''  if part=="cset":
   # Official atlas survey: 300/300 normal suits have small body/arm/leg,
   # but only 5/300 contain a small independent head component.
   # The default suit template therefore asks for seven editable layers:
   # big body, small front/back body, front/back arms, front/back legs.
   # Head-covering / special suits require a dedicated advanced variant.
   for word in ("正面","背面"):
    for slot in ("手臂","腿部"):
     entries.append((f"绘制_小人{word}_套装{slot}","blank",False,True))
'''+s[b:]
p.write_text(s,"utf8")
p=Path("DiyAtlasDraft.cs");s=p.read_text("utf8")
old='''            "cset" => new[] { "preview-head", "preview-body", "dir-head-front", "dir-head-back",
                "dir-body-front", "dir-body-back", "dir-arm-front", "dir-arm-back", "dir-leg-front", "dir-leg-back" },'''
new='''            // Ordinary official suits do not require independent head graphics.
            // Advanced head-covering suits are validated separately when supported.
            "cset" => new[] { "preview-body",
                "dir-body-front", "dir-body-back", "dir-arm-front", "dir-arm-back", "dir-leg-front", "dir-leg-back" },'''
assert old in s;s=s.replace(old,new);p.write_text(s,"utf8")
p=Path("LibreSpriteExchange.cs");s=p.read_text("utf8").replace('stem + "_v19.ase"','stem + "_v20.ase"');p.write_text(s,"utf8")
print("default cset reduced to seven paint layers; head no longer required")
