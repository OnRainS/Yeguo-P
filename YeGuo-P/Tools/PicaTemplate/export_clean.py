"""Export YeGuo .ase drawing layers only; never include guides or references.
Usage: python export_clean.py <input.ase> <manifest.yeguo.json> <output.png> <libresprite.exe>
"""
import json, subprocess, sys, tempfile
from pathlib import Path
from PIL import Image
source, manifest, output, exe=map(Path,sys.argv[1:5])
cfg=json.loads(manifest.read_text(encoding="utf-8"))
width,height=cfg["canvas"]["width"],cfg["canvas"]["height"]
result=Image.new("RGBA",(width,height))
with tempfile.TemporaryDirectory() as tmp:
    for i,entry in enumerate(cfg["layers"]):
        if not entry["export"]:continue
        target=Path(tmp)/f"{i}.png"
        proc=subprocess.run([str(exe),"-b","--layer",entry["name"],str(source),"--save-as",str(target)],capture_output=True,text=True,errors="replace")
        if proc.returncode!=0 or not target.is_file():
            raise RuntimeError(f"Layer export failed: {entry['name']}: {proc.stderr}")
        with Image.open(target) as img:
            if img.size!=(width,height):raise ValueError(f"Unexpected layer size: {img.size}")
            result.alpha_composite(img.convert("RGBA"))
output.parent.mkdir(parents=True,exist_ok=True)
result.save(output)
print(f"Clean export: {output} ({width}x{height})")
