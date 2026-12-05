from pathlib import Path
from PIL import Image
import json,struct,subprocess,tempfile,os
root=Path(__file__).parent
out=root/"output"
exe=root.parent.parent/"ThirdParty"/"LibreSprite"/"libresprite.exe"
assert exe.exists(),exe
def layer_names(p):
 raw=p.read_bytes();assert struct.unpack_from("<I",raw,0)[0]==len(raw)
 pos=144;names=[]
 while pos<len(raw):
  n,t=struct.unpack_from("<IH",raw,pos);assert n>=6 and pos+n<=len(raw)
  if t==0x2004:
   body=raw[pos+6:pos+n];ln=struct.unpack_from("<H",body,16)[0]
   names.append(body[18:18+ln].decode("utf8"))
  pos+=n
 return names
count=0
with tempfile.TemporaryDirectory(prefix="yeguo-tutorial-check-") as td:
 for ase in sorted(out.glob("*_tutorial.ase")):
  manifest=ase.with_suffix(".yeguo.json")
  assert manifest.exists(),manifest
  cfg=json.loads(manifest.read_text("utf8"))
  names=layer_names(ase)
  assert "教程_绘制范围（不导出）" in names,(ase,names)
  assert cfg["layers"][-1]["name"]=="教程_绘制范围（不导出）" and not cfg["layers"][-1]["export"]
  assert all(x["name"] in names for x in cfg["layers"])
  png=Path(td)/(ase.stem+".png")
  r=subprocess.run([str(exe),"-b",str(ase),"--save-as",str(png)],capture_output=True,timeout=15)
  assert r.returncode==0 and png.exists(),(ase,r.stdout,r.stderr)
  with Image.open(png) as im: assert im.size==(240,250),(ase,im.size)
  guide=Path(td)/(ase.stem+"-guide.png")
  r=subprocess.run([str(exe),"-b","--layer","教程_绘制范围（不导出）",str(ase),"--save-as",str(guide)],capture_output=True,timeout=15)
  assert r.returncode==0 and guide.exists(),(ase,r.stdout,r.stderr)
  with Image.open(guide) as im:
   assert im.size==(240,250)
   assert im.getchannel("A").getbbox() is not None,(ase,"empty tutorial layer")
  count+=1
print("PASS: LibreSprite opened and rendered all",count,"tutorial ASE files")
print("PASS: every paired JSON names the same layers and excludes the locked tutorial layer from export")
