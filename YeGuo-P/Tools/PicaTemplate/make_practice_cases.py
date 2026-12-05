"""
Create beginner-friendly examples with actual paint on individual drawing layers.
These are *practice* outfits, not copies of official intellectual property,
and should not be mistaken for pixel-perfect official materials.
"""
from pathlib import Path
from PIL import Image, ImageDraw
import json,struct,zlib,shutil,collections

ROOT=Path(__file__).parent
OUT=ROOT/"output"
PARTS=("cset","hair","clot","pant","coat","hats","bear","glas","mask","wing")
PALETTE={
 "cset":((62,158,224),(249,184,75)),
 "hair":((161,98,242),(239,136,179)),
 "clot":((66,163,226),(245,128,145)),
 "pant":((81,177,127),(188,137,233)),
 "coat":((94,120,221),(224,141,89)),
 "hats":((243,185,79),(122,189,229)),
 "bear":((112,77,65),(110,69,118)),
 "glas":((84,195,220),(207,122,216)),
 "mask":((232,123,145),(91,178,235)),
 "wing":((121,190,231),(194,150,239))
}
def parse_name(blob):
    length=struct.unpack_from("<H",blob,16)[0]
    return blob[18:18+length].decode("utf8")
def draw_part(part,name,sex):
    out=Image.new("RGBA",(240,250),(0,0,0,0))
    d=ImageDraw.Draw(out)
    front="正面" in name
    back="背面" in name
    small="小人" in name
    head=(part in ("hair","hats","bear","glas","mask"))
    c=PALETTE[part][0 if sex=="f" else 1]
    dark=tuple(max(0,k-44) for k in c)+(255,)
    light=tuple(min(255,k+40) for k in c)+(255,)
    base=c+(255,)
    if small:
        x=201 if front else 198
        hy=96 if front else 182
        ty=115 if front else 201
        leg=128 if front else 214
        size=1
    else:
        x=69;hy=76;ty=111;leg=141;size=3
    # A fitted first T-shirt aligned to the real 100x150 / 40x60 base model.
    # Optional long hems stay empty: a short shirt must not hide the legs.
    if part == "clot":
        if "下摆" in name:
            return out
        if small:
            ox, oy = 181, (86 if front else 172)
            pts = [(16,29),(18,30),(21,30),(23,29),(26,31),(25,34),
                   (23,33),(24,39),(15,39),(16,33),(13,34),(13,31)]
            d.polygon([(ox+a,oy+b) for a,b in pts],fill=base)
            d.line([(ox+16,oy+38),(ox+23,oy+38)],fill=dark,width=1)
            d.line([(ox+17,oy+30),(ox+21,oy+30)],fill=light,width=1)
        else:
            ox, oy = 19, 48
            pts = [(40,57),(44,59),(55,59),(59,57),(66,60),(71,68),
                   (64,72),(60,67),(60,84),(39,84),(39,67),(35,72),(28,68),(33,60)]
            d.polygon([(ox+a,oy+b) for a,b in pts],fill=base)
            d.line([(ox+40,oy+57),(ox+44,oy+61),(ox+55,oy+61),(ox+59,oy+57)],fill=light,width=1)
            d.line([(ox+40,oy+83),(ox+59,oy+83)],fill=dark,width=1)
        return out
    nm=name
    # Layer variants for the same body split: draw only that component.
    is_arm="手臂" in nm
    is_leg="腿部" in nm or "下摆" in nm
    is_back_hair="后发" in nm
    is_front_hair="前发" in nm
    is_wing_front="前景" in nm
    is_wing_back="背景" in nm
    sx=small
    if part=="hair":
        if is_back_hair or (small and not is_front_hair):
            if sx:
                d.ellipse((x-8,hy-4,x+8,hy+9),fill=dark)
                if not back:
                    d.rectangle((x-8,hy+2,x-6,hy+17),fill=dark)
                    d.rectangle((x+6,hy+2,x+8,hy+17),fill=dark)
            else:
                d.ellipse((x-21,hy-7,x+21,hy+11),fill=dark)
                # Keep the eyes, nose and cheeks transparent in the lower area.
                d.rectangle((x-22,hy+6,x-17,hy+31),fill=dark)
                d.rectangle((x+17,hy+6,x+22,hy+31),fill=dark)
        else:
            if sx:
                d.pieslice((x-10,hy-5,x+10,hy+10),180,360,fill=base)
                d.rectangle((x-4,hy+1,x,hy+6),fill=base)
            else:
                d.pieslice((x-22,hy-10,x+22,hy+13),180,360,fill=base)
                d.rectangle((x-9,hy+2,x-1,hy+11),fill=base)
        return out
    if part=="hats":
        if sx:
            d.ellipse((x-9,hy-4,x+9,hy+7),fill=base);d.rectangle((x-12,hy+4,x+12,hy+7),fill=dark)
        else:
            d.ellipse((x-26,hy-9,x+26,hy+12),fill=base);d.rectangle((x-32,hy+8,x+32,hy+13),fill=dark)
        return out
    if part=="bear":
        if sx:
            d.polygon([(x-7,hy+13),(x+7,hy+13),(x+3,hy+22),(x-3,hy+22)],fill=base)
        else:
            d.polygon([(x-16,hy+19),(x+16,hy+19),(x+10,hy+33),(x,hy+37),(x-10,hy+33)],fill=base)
        return out
    if part=="glas":
        if sx:
            d.rectangle((x-9,hy+8,x-2,hy+14),outline=dark,width=1)
            d.rectangle((x+2,hy+8,x+9,hy+14),outline=dark,width=1)
            d.line((x-2,hy+10,x+2,hy+10),fill=base,width=1)
        else:
            d.rectangle((x-19,hy+12,x-3,hy+26),outline=dark,width=3)
            d.rectangle((x+3,hy+12,x+19,hy+26),outline=dark,width=3)
            d.line((x-3,hy+16,x+3,hy+16),fill=base,width=2)
        return out
    if part=="mask":
        if sx:
            d.rectangle((x-8,hy+12,x+8,hy+18),fill=base)
            d.line((x-5,hy+12,x+5,hy+12),fill=dark,width=1)
        else:
            d.polygon([(x-20,hy+20),(x+20,hy+20),(x+16,hy+34),(x-16,hy+34)],fill=base)
            d.line((x-15,hy+20,x+15,hy+20),fill=dark,width=2)
        return out
    if part=="wing":
        if sx:
            d.polygon([(x-1,ty+3),(x-14,ty-15),(x-18,ty+8),(x-4,ty+20)],fill=dark if is_wing_back else base)
            d.polygon([(x+1,ty+3),(x+14,ty-15),(x+18,ty+8),(x+4,ty+20)],fill=base)
        else:
            d.polygon([(x-8,ty+5),(x-34,ty-35),(x-45,ty+27),(x-10,ty+49)],fill=dark if is_wing_back else base)
            d.polygon([(x+8,ty+5),(x+34,ty-35),(x+45,ty+27),(x+10,ty+49)],fill=base)
        return out

    if is_arm:
        if sx:
            d.rectangle((x-12,ty+1,x-8,ty+13),fill=base)
            d.rectangle((x+8,ty+1,x+12,ty+13),fill=dark)
        else:
            d.rectangle((x-37,ty-1,x-25,ty+26),fill=base)
            d.rectangle((x+25,ty-1,x+37,ty+26),fill=dark)
        return out
    if is_leg:
        if sx:
            d.rectangle((x-7,leg,x-1,leg+12),fill=base)
            d.rectangle((x+1,leg,x+7,leg+12),fill=dark)
        else:
            d.rectangle((x-21,leg,x-3,leg+42),fill=base)
            d.rectangle((x+3,leg,x+21,leg+42),fill=dark)
        return out
    if part=="pant":
        if sx:
            d.rectangle((x-8,leg-4,x+8,leg+1),fill=base)
            d.rectangle((x-8,leg,x-2,leg+13),fill=base)
            d.rectangle((x+2,leg,x+8,leg+13),fill=dark)
        else:
            d.rectangle((x-23,leg-15,x+23,leg),fill=base)
            d.rectangle((x-23,leg,x-3,leg+43),fill=base)
            d.rectangle((x+3,leg,x+23,leg+43),fill=dark)
        return out
    # A simple jacket/T-shirt/suit (big body, or small front/back body).
    if sx:
        d.polygon([(x-7,ty-1),(x-10,ty+3),(x-8,ty+17),(x+8,ty+17),(x+10,ty+3),(x+7,ty-1)],fill=base)
        d.rectangle((x-4,ty+6,x+4,ty+8),fill=light)
        if front: d.rectangle((x-2,ty+9,x+2,ty+11),fill=dark)
        if part=="cset":
            d.rectangle((x-7,leg,x-2,leg+12),fill=dark)
            d.rectangle((x+2,leg,x+7,leg+12),fill=base)
        return out
    d.polygon([(x-20,ty-8),(x-31,ty),(x-23,ty+39),(x+23,ty+39),(x+31,ty),(x+20,ty-8)],fill=base)
    d.polygon([(x-12,ty-9),(x+12,ty-9),(x+5,ty+1),(x-5,ty+1)],fill=light)
    d.rectangle((x-17,ty+17,x+17,ty+21),fill=dark)
    if part=="coat":
        d.rectangle((x-4,ty+1,x+2,ty+43),fill=dark)
    if part=="cset":
        d.rectangle((x-20,leg,x-2,leg+38),fill=base)
        d.rectangle((x+2,leg,x+20,leg+38),fill=dark)
    return out

OUT.mkdir(exist_ok=True)
produced=[]
for part in PARTS:
    for sex in ("m","f"):
        source=OUT/f"yeguo_{part}_{sex}_tutorial.ase"
        manifest=OUT/f"yeguo_{part}_{sex}_tutorial.yeguo.json"
        if not source.exists() or not manifest.exists():raise FileNotFoundError(source)
        raw=source.read_bytes()
        old_chunks=[]
        names=[]
        pos=144
        painted=[]
        while pos < len(raw):
            length,typ=struct.unpack_from("<IH",raw,pos)
            chunk=bytearray(raw[pos:pos+length])
            body=chunk[6:]
            if typ==0x2004:
                names.append(parse_name(body))
            if typ==0x2005:
                idx=struct.unpack_from("<H",body,0)[0]
                name=names[idx]
                if name.startswith("绘制_"):
                    w,h=struct.unpack_from("<HH",body,16)
                    assert (w,h)==(240,250)
                    canvas=Image.frombytes("RGBA",(w,h),zlib.decompress(body[20:]))
                    canvas.alpha_composite(draw_part(part,name,sex))
                    newbody=bytes(body[:20])+zlib.compress(canvas.tobytes(),9)
                    chunk=bytearray(struct.pack("<IH",len(newbody)+6,typ)+newbody)
                    painted.append(name)
            old_chunks.append(bytes(chunk))
            pos+=length
        assert len(painted)>=3,(part,sex,painted)
        frame=bytearray(raw[128:144])
        newframe=b"".join(old_chunks)
        struct.pack_into("<I",frame,0,len(newframe)+16)
        header=bytearray(raw[:128])
        struct.pack_into("<I",header,0,len(newframe)+144)
        output=OUT/f"yeguo_{part}_{sex}_practice.ase"
        output.write_bytes(bytes(header)+bytes(frame)+newframe)
        cfg=json.loads(manifest.read_text("utf8"))
        cfg["practiceOnly"]=True
        cfg["tutorial"]["notes"] += " 这是彩色练习范例，不是官方物品或玩家正式作品。"
        (OUT/f"yeguo_{part}_{sex}_practice.yeguo.json").write_text(
            json.dumps(cfg,ensure_ascii=False,indent=2),"utf8")
        produced.append((part,sex,len(painted)))
print("Generated",len(produced),"editable practice ASE cases:",produced[:4])
