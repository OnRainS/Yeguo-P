from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED
import json

root=Path(__file__).parent
out=root/"output"
guide=root/"tutorials"
zip_path=root/"YeGuo-Beginner-Character-Kit.zip"
intro="""# YeGuo 从零基础学会完整人物素材制作

本学习包和 YeGuo 的「素材制作」八步教程配套使用。

1. 首先阅读 tutorials/BEGINNER_CHARACTER.md。
2. 进入 YeGuo「素材制作」，选择部件与性别，点击「绘制范例」。
3. 先查看 output/yeguo_<部件>_<f或m>_practice.ase 的已完成彩色实例。
4. 再点击「打开模板并绘制」，开始自己的空白多图层工程。
5. 每次 Ctrl+S 保存后，回 YeGuo 点击「检查当前绘制」。
6. 检查基本像素通过后，填写名称，点击「完成并试穿」。
7. 继续制作发型/上衣/裤装/可选装饰；在我的衣柜保存角色十槽位搭配。

注意：练习是人为构建的入门示范，不是官方素材的逐像素复制。
动作姿态的几何自动补帧只提供初稿，完整官方帧需要专业校正。
本地预览和官方服务器接纳自制资源是不同问题。
"""

needed=[]
for p in ("cset","hair","clot","pant","coat","hats","bear","glas","mask","wing"):
 for sex in ("f","m"):
  for variant in ("tutorial","practice"):
   stem=f"yeguo_{p}_{sex}_{variant}"
   needed += [out/(stem+".ase"), out/(stem+".yeguo.json")]
assert len(needed)==80 and all(p.exists() for p in needed)
assert (guide/"BEGINNER_CHARACTER.md").exists()
with ZipFile(zip_path,"w",ZIP_DEFLATED,compresslevel=8) as z:
 z.writestr("READ_ME_FIRST.md",intro)
 for f in needed:
  z.write(f, "output/"+f.name)
 for f in guide.rglob("*"):
  if f.is_file():
   z.write(f,"tutorials/"+f.relative_to(guide).as_posix())
z=ZipFile(zip_path)
assert z.testzip() is None
assert len([x for x in z.namelist() if x.endswith(".ase")])==40
print("Created",zip_path,"size",zip_path.stat().st_size,"bytes, entries",len(z.namelist()))
