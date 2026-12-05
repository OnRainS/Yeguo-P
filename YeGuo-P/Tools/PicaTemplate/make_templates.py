"""Generate layered .ase files using verified YeGuo DiyAtlasDraft atlas cells.
Uses YeGuo ActorBase and ActorDirections files as reference-only layers.
"""
import json, struct, zlib, os
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
ROOT=Path(__file__).resolve().parent
OUT=ROOT/"output"; OUT.mkdir(parents=True,exist_ok=True)
ASSETS=ROOT.parent.parent/"Assets"
W,H=700,840
CELLS={"preview-head":(600,0,100,150),"preview-body":(600,300,100,150),"preview-head-back":(600,150,100,150),
"dir-head-front":(0,0,40,60),"dir-head-back":(0,420,40,60),
"dir-body-front":(0,60,40,60),"dir-body-back":(0,480,40,60),
"dir-arm-front":(0,120,40,60),"dir-arm-back":(0,540,40,60)}
PARTS={"hair":["preview-head","preview-head-back","dir-head-front","dir-head-back"],
"clot":["preview-body","dir-body-front","dir-body-back","dir-arm-front","dir-arm-back"]}
def u16(n):return struct.pack("<H",n)
def u32(n):return struct.pack("<I",n)
def chunk(t,b):return u32(len(b)+6)+u16(t)+b
def layer(name,opacity=255,locked=False,visible=True):
    b=name.encode("utf-8")
    flags=(1 if locked else 3) if visible else (0 if locked else 2)
    return chunk(0x2004,u16(flags)+u16(0)+u16(0)+u16(W)+u16(H)+u16(0)+bytes([opacity])+bytes(3)+u16(len(b))+b)
def cel(index,pixels):
    b=u16(index)+struct.pack("<hh",0,0)+bytes([255])+u16(2)+bytes(7)
    return chunk(0x2005,b+u16(W)+u16(H)+zlib.compress(pixels,9))
def transparent():return bytearray(W*H*4)
def rect(img,x,y,w,h,color):
    for px in range(x,x+w):
        for py in (y,y+h-1):img[(py*W+px)*4:(py*W+px)*4+4]=color
    for py in range(y,y+h):
        for px in (x,x+w-1):img[(py*W+px)*4:(py*W+px)*4+4]=color
def create(part,ids,sex):
    layers=[
      ("参考_区域框_不导出","guide",100,False),
      (f"参考_{sex}_头部底模","head",100,False),
      (f"参考_{sex}_身体底模","body",100,False),
      ("参考_手臂底模_不导出","arm",100,False),
      ("参考_方向1与5镜像对照_不导出","side",140,False),
     ]+[("绘制_"+({"preview-head":"头发前景层","preview-head-back":"头发背景层","dir-head-front":"方向3正面","dir-head-back":"方向7背面"}.get(cid,cid) if part=="hair" else cid),cid,255,True) for cid in ids]+([("草稿_整体造型_不导出","sketch",255,False)] if part=="hair" else [])
    blocks=[]
    manifest={"schema":1,"part":part,"sex":sex,"canvas":{"width":W,"height":H},
      "source":"YeGuo DiyAtlasDraft.Cells","requiredCells":ids,
      "cells":{k:{"x":CELLS[k][0],"y":CELLS[k][1],"width":CELLS[k][2],"height":CELLS[k][3]} for k in ids},
      "referenceStatus":"YeGuo ActorBase and ActorDirections; 1/5 mirror 7/3, never export side references","directionRule":{"1":"horizontal mirror of 7","3":"front","5":"horizontal mirror of 3","7":"back"},"layers":[]}
    for index,(name,kind,opacity,export) in enumerate(layers):
        blocks.append(layer(name,opacity,locked=(not export and kind!="sketch"),visible=(kind not in ("guide","side") and (not export or part!="hair"))))
        img=transparent()
        if kind=="guide":
            # Reference-only guidance, never included in the exported PNG.
            guide = Image.new("RGBA", (W,H))
            painter = ImageDraw.Draw(guide)
            font = ImageFont.load_default()
            windows_dir = os.environ.get("WINDIR")
            if windows_dir:
                candidate = Path(windows_dir) / "Fonts" / "msyh.ttc"
                if candidate.is_file():
                    try:
                        font = ImageFont.truetype(str(candidate), 13)
                    except OSError:
                        pass
            captions = {
                "preview-head":"头发前景层（刘海）100×150",
                "preview-head-back":"头发背景层（后发）100×150",
                "preview-body":"高清预览 · 身体 100×150",
                "dir-head-front":"小人方向3（正面）40×60",
                "dir-head-back":"小人方向7（背面）40×60",
                "dir-body-front":"方向3 · 身体 40×60",
                "dir-body-back":"方向7 · 身体 40×60",
                "dir-arm-front":"方向3 · 手臂 40×60",
                "dir-arm-back":"方向7 · 手臂 40×60"
            }
            for key in ids:
                x,y,w,h=CELLS[key]
                hue=(43,124,240,220) if key.startswith("preview") else (34,164,121,220)
                painter.rectangle((x,y,x+w-1,y+h-1),outline=hue,width=1)
                label=captions[key]
                lx=x if x>0 else 48
                ly=max(0,y+3)
                painter.text((lx,ly),label,font=font,fill=hue)
            painter.text((205,35),"顺序：先画整体草稿 → 分前后发 → 画小人方向帧",font=font,fill=(82,90,103,235))
            if part=="hair":
                # The official-style workbench is only a reference, not the atlas.
                # Keep the editable 100x150 sketch at its original position for the splitter.
                painter.rectangle((30,220,269,579),outline=(177,190,208,255),width=2)
                painter.text((46,190),"人物整体参考｜放大观察轮廓",font=font,fill=(65,84,110,255))
                painter.rectangle((305,310,424,489),outline=(150,116,216,210),width=1)
                painter.rectangle((314,319,415,470),outline=(150,116,216,210),width=1)
                painter.text((303,283),"① 完整发型总稿 100×150",font=font,fill=(150,116,216,235))
                painter.text((306,499),"在紫色区域画总稿",font=font,fill=(114,97,149,235))
                painter.rectangle((460,320,559,469),outline=(60,158,134,230),width=1)
                painter.text((453,295),"方向3 · 正面参考",font=font,fill=(60,158,134,255))
                painter.rectangle((460,510,559,659),outline=(60,158,134,230),width=1)
                painter.text((453,485),"方向7 · 背面参考",font=font,fill=(60,158,134,255))
                painter.text((265,704),"② 从总稿复制到前发/后发  ③ 修剪遮挡  ④ 完成方向帧",font=font,fill=(65,84,110,235))
            painter.text((205,80),"方向1 = 方向7水平镜像",font=font,fill=(160,91,42,235))
            painter.text((205,108),"方向5 = 方向3水平镜像",font=font,fill=(160,91,42,235))
            painter.text((205,150),"只在 绘制_ 图层作画；参考图层不导出",font=font,fill=(100,100,100,235))
            img=bytearray(guide.tobytes())
        if kind in ("head","body","arm","side"):
            sheet=Image.new("RGBA",(W,H))
            actor=ASSETS/"ActorBase"
            directional=ASSETS/"ActorDirections"
            def overlay(path,xy,size):
                if path.exists():
                    with Image.open(path) as src:
                        src=src.convert("RGBA")
                        if src.size!=size:src=src.resize(size,Image.Resampling.NEAREST)
                        sheet.alpha_composite(src,xy)
            if kind=="head" and part=="hair":
                # Visual working references. Pixels here cannot be exported.
                full=Image.new("RGBA",(100,150))
                for name in ("leg","body","head"):
                    src=actor/f"model_{sex}{name}.png"
                    if src.exists():
                        with Image.open(src) as base:
                            full.alpha_composite(base.convert("RGBA").resize((100,150),Image.Resampling.NEAREST))
                sheet.alpha_composite(full.resize((240,360),Image.Resampling.NEAREST),(30,220))
                for d,y in ((3,320),(7,510)):
                    thumb=Image.new("RGBA",(40,60))
                    for name in ("leg","body","head","arm"):
                        f=directional/f"dir{d}_{name}.png"
                        if f.exists():
                            with Image.open(f) as tile:thumb.alpha_composite(tile.convert("RGBA"))
                    sheet.alpha_composite(thumb.resize((100,150),Image.Resampling.NEAREST),(460,y))
                overlay(actor/f"model_{sex}head.png",(315,320),(100,150))
                # The export atlas cells stay free of preview-only reference art.
                # Artists edit the sketch and two small-angle references in a clean region.
            if kind=="body" and part=="clot":
                overlay(actor/f"model_{sex}body.png",(600,300),(100,150))
                for d,y in ((3,60),(7,480)):
                    overlay(directional/f"dir{d}_body.png",(0,y),(40,60))
            if kind=="arm" and part=="clot":
                for d,y in ((3,120),(7,540)):
                    overlay(directional/f"dir{d}_arm.png",(0,y),(40,60))
            if kind=="side":
                # Preview-only sidebar. Directions 1/5 mirror 7/3 by CostumePackageProcessor.DirectionCrop.
                layers = ("head",) if part=="hair" else ("head","body","leg","arm")
                for n,d in enumerate((1,5)):
                    preview=Image.new("RGBA",(40,60))
                    for component in layers:
                        src=directional/f"dir{d}_{component}.png"
                        if src.exists():
                            with Image.open(src) as original:
                                preview.alpha_composite(original.convert("RGBA"))
                    sheet.alpha_composite(preview,(100+n*60,55))
            img=bytearray(sheet.tobytes())
        blocks.append(cel(index,img))
        manifest["layers"].append({"name":name,"export":export,"opacity":opacity,"lockedRecommended":(not export and kind!="sketch")})
    data=b"".join(blocks)
    frame=u32(16+len(data))+u16(0xF1FA)+u16(len(blocks))+u16(100)+bytes(6)+data
    header=bytearray(128)
    struct.pack_into("<IHHHHH",header,0,128+len(frame),0xA5E0,1,W,H,32)
    struct.pack_into("<H",header,16,100)
    header[28]=0
    (OUT/f"yeguo_{part}_{sex}_layered.ase").write_bytes(header+frame)
    (OUT/f"yeguo_{part}_{sex}_layered.yeguo.json").write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding="utf-8")
    print(part,len(blocks),len(frame))
for sex in ("f","m"):
    for p,ids in PARTS.items():create(p,ids,sex)
