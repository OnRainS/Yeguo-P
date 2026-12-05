from pathlib import Path
import tempfile,subprocess,json,struct,zlib
from PIL import Image
root=Path(__file__).parent
out=root/"output"
exe=root.parent.parent/"ThirdParty"/"LibreSprite"/"libresprite.exe"
assert exe.is_file()
checks=[]
with tempfile.TemporaryDirectory(prefix="yeguo-beginner-") as temp:
 for p in sorted(out.glob("yeguo_*_practice.ase")):
  meta=p.with_suffix(".yeguo.json")
  assert meta.is_file(),meta
  cfg=json.loads(meta.read_text("utf8"))
  assert cfg["practiceOnly"] and len([x for x in cfg["layers"] if x.get("export")])>=3
  png=Path(temp)/(p.stem+".png")
  r=subprocess.run([str(exe),"-b",str(p),"--save-as",str(png)],
                   capture_output=True,timeout=18)
  assert r.returncode==0 and png.is_file(),(p,r.stdout,r.stderr)
  with Image.open(png) as im:
   assert im.size==(240,250)
   alpha=im.convert("RGBA").getchannel("A")
   assert alpha.getbbox() is not None
  checks.append(p.name)
assert len(checks)==20,(len(checks),checks)
print("PASS: all 20 beginner practice projects open and render with LibreSprite")
print("PASS: all 20 practice JSON files designate the authored paint layers")
