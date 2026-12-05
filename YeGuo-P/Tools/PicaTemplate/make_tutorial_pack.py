from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import json, struct, zlib, os

ROOT=Path(__file__).parent
OUT=ROOT/"output"
GUIDES=ROOT/"tutorials"
PARTS={
 "hair":{"name":"发型","paint":"后发、前发、正面发型、背面发型","rows":[0,7],"color":(238,113,205),"zone":"hair","note":"先画后发，再画前发；头发前后层不要合并。"},
 "hats":{"name":"帽子","paint":"大人物帽子、正面帽子、背面帽子","rows":[0,7],"color":(242,186,65),"zone":"hat","note":"帽子应按头顶位置绘制；正背面分别校正轮廓。"},
 "bear":{"name":"胡须","paint":"大人物胡须、正面胡须、背面胡须","rows":[0,7],"color":(232,143,80),"zone":"face_lower","note":"胡须只画面部下半部；不要把头部底模一起导出。"},
 "glas":{"name":"眼镜","paint":"大人物眼镜、正面眼镜、背面眼镜","rows":[0,7],"color":(77,205,235),"zone":"face","note":"静态镜框按头部方向绘制；_Animate 是时间动画，不是方向格。"},
 "mask":{"name":"面饰","paint":"大人物面饰、正面面饰、背面面饰","rows":[0,7],"color":(244,116,139),"zone":"face","note":"面饰按实际覆盖区域绘制；若覆盖眼睛/嘴部，单独检查遮挡。"},
 "clot":{"name":"上衣","paint":"大人物上衣、正面上衣、背面上衣","rows":[1,2,3,5,8,9,10,12],"color":(85,166,255),"zone":"upper","note":"身体与手臂会分别写入 H5 区域；长款上衣可使用可选下摆层写入第5/12行。"},
 "coat":{"name":"外套","paint":"大人物外套、正面外套、背面外套","rows":[1,2,3,5,8,9,10,12],"color":(174,139,255),"zone":"upper","note":"外套层级应在上衣外侧；长下摆可使用可选下摆层写入第5/12行。"},
 "pant":{"name":"裤装","paint":"大人物裤装、正面裤装、背面裤装","rows":[5,12],"color":(104,218,155),"zone":"legs","note":"裤装主要对应正面/背面腿部区域；不要把整个人物涂进腿部格。"},
 "cset":{"name":"套装","paint":"大人物套装、正背身体、正背手臂、正背腿部","rows":[1,2,3,5,8,9,10,12],"color":(255,157,89),"zone":"full","note":"普通套装默认 7 个绘制层；少数覆盖头部的特殊套装需高级模板。"},
 "wing":{"name":"翅膀","paint":"大人物翅膀背景/前景、正面翅膀、背面翅膀","rows":[1,8],"color":(85,220,230),"zone":"wings","note":"翅膀锚定身体背部；粒子/飞行动画可能在额外行或 Animate 符号中。"}
}
FONT_CANDIDATES=[]
if os.environ.get("WINDIR"):
    FONT_CANDIDATES.extend(Path(os.environ["WINDIR"])/"Fonts"/name for name in ("msyh.ttc", "simhei.ttf", "arial.ttf"))
FONT=next((p for p in FONT_CANDIDATES if p.is_file()),None)
def font(size):
    try:return ImageFont.truetype(str(FONT),size) if FONT else ImageFont.load_default()
    except:return ImageFont.load_default()

BIG=(19,48,119,198)
FRONT=(181,86,221,146)
BACK=(181,172,221,232)
def add_box(draw,box,color,label=None):
    x0,y0,x1,y1=box
    draw.rounded_rectangle(box,radius=2,fill=(*color,42),outline=(*color,245),width=1)
    if label:
        tw=draw.textbbox((0,0),label,font=font(7))[2]
        lx=max(1,min(240-tw-2,x0))
        ly=max(1,min(248-8,y0-8))
        draw.rounded_rectangle((lx-1,ly-1,lx+tw+1,ly+8),radius=1,fill=(16,24,39,220))
        draw.text((lx,ly),label,font=font(7),fill=(*color,255))

def guide_overlay(part):
    info=PARTS[part]
    im=Image.new("RGBA",(240,250),(0,0,0,0));d=ImageDraw.Draw(im)
    d.rounded_rectangle(BIG,radius=3,outline=(215,224,238,175),width=1)
    d.rounded_rectangle(FRONT,radius=3,outline=(215,224,238,175),width=1)
    d.rounded_rectangle(BACK,radius=3,outline=(215,224,238,175),width=1)
    d.rounded_rectangle((2,2,238,15),radius=3,fill=(15,23,42,225),outline=(148,163,184,170))
    d.text((6,4),f"【{info['name']}】实例教程 · 仅提示，不导出",font=font(8),fill=(255,255,255,255))
    d.text((21,37),"大人物预览",font=font(7),fill=(235,241,250,255))
    d.text((182,76),"正面",font=font(7),fill=(235,241,250,255))
    d.text((182,162),"背面",font=font(7),fill=(235,241,250,255))
    c=info["color"];zone=info["zone"]
    if zone=="hair":
        add_box(d,(47,64,91,106),c,"头发");add_box(d,(191,92,215,118),c,"正发");add_box(d,(188,179,212,204),c,"背发")
    elif zone=="hat":
        add_box(d,(48,65,90,86),c,"帽子");add_box(d,(192,92,214,106),c,"正帽");add_box(d,(189,179,211,194),c,"背帽")
    elif zone in ("face","face_lower"):
        if zone=="face_lower":
            add_box(d,(54,88,84,103),c,"胡须");add_box(d,(198,106,210,116),c,"正面");add_box(d,(195,193,207,202),c,"背面")
        else:
            add_box(d,(53,80,84,98),c,"面部");add_box(d,(197,101,210,113),c,"正面");add_box(d,(194,188,207,200),c,"背面")
    elif zone=="upper":
        add_box(d,(43,103,95,147),c,"衣身");add_box(d,(31,105,48,139),c,"袖");add_box(d,(90,105,107,139),c,"袖")
        add_box(d,(195,114,206,128),c,"衣身");add_box(d,(193,115,198,132),c,"袖");add_box(d,(204,115,209,132),c,"袖")
        add_box(d,(195,200,206,214),c,"衣身");add_box(d,(193,202,198,218),c,"袖");add_box(d,(204,202,209,218),c,"袖")
        hem=(104,218,155)
        add_box(d,(48,126,89,193),hem,"可选下摆")
        add_box(d,(194,123,207,143),hem,"下摆")
        add_box(d,(194,209,208,229),hem,"下摆")
    elif zone=="legs":
        add_box(d,(47,126,89,193),c,"裤腿");add_box(d,(194,123,207,143),c,"正腿");add_box(d,(194,209,208,229),c,"背腿")
    elif zone=="full":
        add_box(d,(43,68,96,193),c,"全身套装");add_box(d,(193,94,214,143),c,"正面");add_box(d,(190,181,211,229),c,"背面")
        add_box(d,(44,104,94,146),(85,166,255),"身");add_box(d,(31,105,48,139),(244,116,139),"臂");add_box(d,(90,105,107,139),(244,116,139),"臂");add_box(d,(48,128,89,192),(104,218,155),"腿")
    elif zone=="wings":
        add_box(d,(30,92,48,151),c,"后翼");add_box(d,(89,92,108,151),c,"后翼")
        add_box(d,(190,111,198,137),c,"翼");add_box(d,(205,111,215,137),c,"翼");add_box(d,(187,198,196,224),c,"翼");add_box(d,(202,198,213,224),c,"翼")
    d.rounded_rectangle((2,235,238,248),radius=2,fill=(15,23,42,225),outline=(*c,220))
    d.text((6,238),"参考层锁定；只在“绘制_”图层画图。",font=font(7),fill=(255,255,255,255))
    return im

def ase_layer(name,flags=1):
    b=name.encode("utf8")
    body=struct.pack("<HHHHHH",flags,0,0,240,250,0)+bytes([255])+bytes(3)+struct.pack("<H",len(b))+b
    return struct.pack("<IH",len(body)+6,0x2004)+body
def ase_cel(index,im):
    body=struct.pack("<HhhB",index,0,0,255)+struct.pack("<H",2)+bytes(7)+struct.pack("<HH",240,250)+zlib.compress(im.tobytes(),9)
    return struct.pack("<IH",len(body)+6,0x2005)+body
def add_layer(source,dest,name,overlay,visible=True):
    raw=source.read_bytes()
    if len(raw)<144:raise ValueError("ASE 文件过短: "+str(source))
    offset=144;layers=0
    while offset<len(raw):
        length,typ=struct.unpack_from("<IH",raw,offset)
        if length<6 or offset+length>len(raw):raise ValueError("ASE chunk损坏: "+str(source))
        if typ==0x2004:layers+=1
        offset+=length
    lc=ase_layer(name,1 if visible else 0);cc=ase_cel(layers,overlay)
    frame=bytearray(raw[128:144])
    struct.pack_into("<I",frame,0,struct.unpack_from("<I",frame,0)[0]+len(lc)+len(cc))
    struct.pack_into("<H",frame,6,struct.unpack_from("<H",frame,6)[0]+2)
    header=bytearray(raw[:128])
    struct.pack_into("<I",header,0,struct.unpack_from("<I",header,0)[0]+len(lc)+len(cc))
    dest.write_bytes(bytes(header)+bytes(frame)+raw[144:]+lc+cc)

def atlas_map(part=None):
    W,H=1120,1000;im=Image.new("RGB",(W,H),(13,20,34));d=ImageDraw.Draw(im)
    d.text((28,18),"皮卡堂 H5 官方图集 · 坐标教程",font=font(22),fill=(242,246,255))
    d.text((30,46),"标准画布 700×840 | 左侧 600px = 15列×14行，每格40×60；右侧100px为预览栏",font=font(12),fill=(177,193,216))
    ox,oy,scale=56,88,0.8;cw,ch=40*scale,60*scale
    rows={
      0:("头部正面/方向格",(177,137,255)),1:("身体正面",(94,169,255)),
      2:("手臂正面主姿态",(255,166,104)),3:("手臂正面补充姿态",(255,194,137)),
      4:("保留/特殊区域",(79,91,112)),5:("腿部正面姿态",(104,218,155)),
      6:("保留/特殊区域",(79,91,112)),7:("头部背面/方向格",(177,137,255)),
      8:("身体背面",(94,169,255)),9:("手臂背面主姿态",(255,166,104)),
      10:("手臂背面补充姿态",(255,194,137)),11:("保留/特殊区域",(79,91,112)),
      12:("腿部背面姿态",(104,218,155)),13:("保留/特殊区域",(79,91,112))}
    relevant=set(PARTS[part]["rows"]) if part else set(rows)
    for c in range(15):d.text((ox+c*cw+10,oy-15),str(c),font=font(8),fill=(136,153,177))
    for r,(label,color) in rows.items():
        y=oy+r*ch;active=(r in relevant) if part else True
        fill=tuple(int(v*(1 if active else .33)) for v in color)
        d.text((6,y+17),f"{r:02d}",font=font(10),fill=fill)
        for c in range(15):
            x=ox+c*cw;d.rectangle((x,y,x+cw,y+ch),fill=tuple(int(v*.22) for v in fill),outline=tuple(int(v*.9) for v in fill),width=1)
        d.text((ox+6,y+3),label,font=font(7),fill=tuple(int(v*.95) for v in fill))
    px=ox+600*scale;pw=100*scale;ph=150*scale
    previews=[("正面头部预览",(177,137,255)),("背面头部预览",(177,137,255)),("主体预览",(94,169,255)),("背部装饰预览",(85,220,230))]
    for i,(label,color) in enumerate(previews):
        y=oy+i*ph;d.rectangle((px,y,px+pw,y+ph),fill=tuple(int(v*.28) for v in color),outline=color,width=2)
        d.text((px+3,y+8),label,font=font(9),fill=(250,250,255));d.text((px+3,y+24),f"x=600, y={i*150}",font=font(8),fill=(220,229,242))
    d.rectangle((ox,oy,ox+700*scale,oy+840*scale),outline=(210,220,236),width=2)
    tx=670;ty=100
    title=f"当前部件：{PARTS[part]['name']}" if part else "行号速查"
    d.text((tx,ty),title,font=font(16),fill=(246,248,255));ty+=34
    for r,(label,color) in rows.items():
        if part and r not in relevant:continue
        d.rectangle((tx,ty+2,tx+13,ty+15),fill=color)
        d.text((tx+20,ty),f"第{r:02d}行 y={r*60:03d}：{label}",font=font(10),fill=(222,230,242));ty+=24
    ty=max(ty,570)
    d.text((tx,ty),"注意",font=font(14),fill=(255,197,100));ty+=25
    for line in ["方向姿态格 ≠ 时间动画帧","空白行可能被特殊物品占用","不要把参考人物合并进导出层","以原 ZIP 的 data.json / className 为准","特殊帧应原样保留，勿强行重排"]:
        d.text((tx,ty),line,font=font(9),fill=(183,199,220));ty+=21
    if part:d.text((28,oy+840*scale+28),PARTS[part]["note"],font=font(12),fill=(243,220,180))
    else:d.text((28,oy+840*scale+28),"颜色仅表示常见 H5 布局语义；特殊服装、粒子与动态素材需结合实际符号结构判断。",font=font(12),fill=(243,220,180))
    return im

GUIDES.mkdir(parents=True,exist_ok=True)
(GUIDES/"parts").mkdir(parents=True,exist_ok=True)
(GUIDES/"atlas_maps").mkdir(parents=True,exist_ok=True)
index=["# YeGuo 官方素材实例教程模板包","",
"本目录为可编辑的 LibreSprite/Aseprite 实例模板与中文坐标教程。每个部件都提供男女两份教程版 ASE、对应 JSON、独立坐标示意图和逐部件说明。","",
"## 如何使用","",
"1. 在 output 中打开 yeguo_<part>_<sex>_tutorial.ase。上层 教程_绘制范围（不导出） 用彩色轮廓标出绘制区域；该层已锁定，可关闭。","2. 按 绘制_... 命名的图层绘制；参考_... 是底模，不要涂改或导出。","3. 使用配套同名 .yeguo.json，通过 YeGuo 素材制作中的“完成并试穿”导出，不能把教程层或底模合并进正式 PNG。","4. 先完成主预览，再校正正面和背面；需要方向动作的部件，按该部件教程中的行号检查全部姿态格。","",
"## 全部部件",""]
for part,info in PARTS.items():
    index.append(f"- **{info['name']}（{part}）**：parts/{part}.md；男女模板：output/yeguo_{part}_f_tutorial.ase、output/yeguo_{part}_m_tutorial.ase；图集图：atlas_maps/{part}.png。")
    atlas_map(part).save(GUIDES/"atlas_maps"/f"{part}.png")
    page=f"""# {info['name']}（{part}）实例教程

## 本部件要画什么

- 绘制层：{info['paint']}
- 常用图集行：{', '.join(str(x) for x in info['rows'])}
- 说明：{info['note']}

## 实操步骤

1. 打开 output/yeguo_{part}_f_tutorial.ase（女）或 output/yeguo_{part}_m_tutorial.ase（男）。
2. 保留参考_ 图层不动；观察 教程_绘制范围（不导出） 彩色提示层。
3. 在对应的 绘制_ 图层按参考人物的像素位置画图，不要把底模像素画进服装。
4. 先对齐大人物预览，再逐个校正小人物正面与背面。
5. 导出前可隐藏教程提示层。配套 JSON 的导出名单不包含提示层；通过 YeGuo 正式导出流程生成 H5 图集。
6. 检查 y 坐标 {', '.join(str(x*60) for x in info['rows'])}，确认透明背景、边缘、方向与遮挡。

## 常见错误

- 把参考人物与服装合并，造成重复身体或背景被导出。
- 把正面图复制到背面而不检查轮廓。
- 把姿态格误当成时间动画帧，或把 _Animate 动画帧当成方向格。
- 将特殊粒子、长裙摆、翅膀动态强行套进普通部件模板。特殊素材应保留官方原始 ZIP 并单独核对 data.json。
- 只检查预览图，不检查最终 700×840 PNG 和 H5 ZIP 结构。

![{info['name']} 图集区域图](../atlas_maps/{part}.png)
"""
    (GUIDES/"parts"/f"{part}.md").write_text(page,"utf8")
index += ["","## 你发来的这张样例图","",
"该图的主图位于 x=600、y=300–449，即常见的主体预览区。左侧可见第1、2、3、5、8、9、10、12行有像素：其中第2/3与第9/10行是手臂姿态带，第5与第12行是腿部位置的姿态带。若它来自 f_clot001 上衣素材，则第5/12行的鱼尾/裙摆样式应视为该服装延伸到下半身的覆盖图层，不要因为位置在腿部就把它另归为裤装。仅凭导出的 PNG 仍不能可靠确认类别；请以对应 ZIP 的 data.json/className 为准。","",
"## 官方 700×840 图集的常见行语义","",
"每格 40×60，左侧 600px 共 15 列。常见布局：第0行头部正面、第1行身体正面、第2/3行手臂正面主/补充姿态、第5行腿部正面、第7行头部背面、第8行身体背面、第9/10行手臂背面主/补充姿态、第12行腿部背面。第4/6/11/13行常为空，但特殊素材可能使用，不能一律删除。长款上衣/外套可使用可选下摆层写入第5/12行。","",
"右侧 x=600..699 通常是 100×150 的预览栏：y=0 正面头部、y=150 背面头部、y=300 主体预览、y=450 背部装饰预览。该图像区是预览，不是 15 列动作格的一部分。","",
"## 特殊动画说明","",
"普通 40×60 方向格与 _Animate 的时间动画是不同的数据。眼镜/眼睛等动态头部部件可能另有 400×150（4个 100×150 帧）动画图片；应通过 data.json 的 symbol/className/path 查找，不能只按 PNG 外观推断。","",
"## 质量边界","",
"这些模板用于教学、对齐与生成初稿，不承诺自动绘制出的服装像素与官方手绘逐帧一致，也不代表自制素材一定会被游戏服务器接受。官方素材的原始 ZIP、透明通道、帧结构和命名映射应保留。",""]
index.insert(3,"从零基础制作完整人物（推荐第一篇）：[BEGINNER_CHARACTER.md](BEGINNER_CHARACTER.md)。教程对应 YeGuo 的交互式八步课程与每部位男女练习案例。")
(GUIDES/"README.md").write_text("\n".join(index),"utf8")
atlas_map(None).save(GUIDES/"atlas_layout.png")
for part,info in PARTS.items():
    for sex in ("f","m"):
        stem=f"yeguo_{part}_{sex}_compact"
        src=OUT/(stem+".ase");cfg=OUT/(stem+".yeguo.json")
        if not src.exists() or not cfg.exists():raise FileNotFoundError(f"先生成基础模板：{src}")
        outstem=f"yeguo_{part}_{sex}_tutorial"
        overlay=guide_overlay(part)
        add_layer(src,OUT/(outstem+".ase"),"教程_绘制范围（不导出）",overlay,visible=True)
        manifest=json.loads(cfg.read_text("utf8"))
        manifest["tutorial"]={"title":f"{info['name']}实例教程","guideLayer":"教程_绘制范围（不导出）","notes":info["note"],"guideImage":f"tutorials/atlas_maps/{part}.png"}
        manifest["layers"].append({"name":"教程_绘制范围（不导出）","export":False})
        (OUT/(outstem+".yeguo.json")).write_text(json.dumps(manifest,ensure_ascii=False,indent=2),"utf8")
print("Generated",len(PARTS)*2,"tutorial ASE files and manifests,",len(PARTS),"part guides, and atlas layout maps.")
