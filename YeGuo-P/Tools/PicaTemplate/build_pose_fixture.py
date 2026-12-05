from pathlib import Path
from PIL import Image,ImageDraw
import struct,zlib,shutil
root=Path(__file__).parent
source=root/"output/yeguo_clot_f_compact.ase"
manifest=root/"output/yeguo_clot_f_compact.yeguo.json"
target=root/"fixtures/clot_pose_test.ase"
target.parent.mkdir(exist_ok=True)
raw=source.read_bytes()
chunks=[];offset=128+16;names=[]
while offset < len(raw):
 length,typ=struct.unpack_from("<IH",raw,offset)
 if length<=6:raise ValueError("broken ASE chunk")
 body=raw[offset+6:offset+length]
 if typ==0x2004:
  name_len=struct.unpack_from("<H",body,16)[0]
  names.append(body[18:18+name_len].decode("utf8"))
 if typ==0x2005:
  idx=struct.unpack_from("<H",body,0)[0]
  if names[idx].startswith("绘制_"):
   data=zlib.decompress(body[20:])
   canvas=Image.frombytes("RGBA",(240,250),data)
   draw=ImageDraw.Draw(canvas)
   if names[idx]=="绘制_大人物_上衣":
    draw.rectangle((68,101,89,119),fill=(255,80,180,255))
   if names[idx]=="绘制_小人正面_上衣":
    draw.rectangle((194,113,207,125),fill=(255,80,180,255))
   if names[idx]=="绘制_小人背面_上衣":
    draw.rectangle((194,199,207,211),fill=(255,80,180,255))
   if names[idx]=="绘制_小人正面_上衣_下摆":
    draw.rectangle((194,125,207,140),fill=(255,80,180,255))
   if names[idx]=="绘制_小人背面_上衣_下摆":
    draw.rectangle((194,210,207,227),fill=(255,80,180,255))
   body=body[:20]+zlib.compress(canvas.tobytes(),9)
 chunks.append(struct.pack("<IH",len(body)+6,typ)+body)
 offset+=length
frame_header=bytearray(raw[128:144])
struct.pack_into("<I",frame_header,0,16+sum(map(len,chunks)))
header=bytearray(raw[:128])
struct.pack_into("<I",header,0,128+len(frame_header)+sum(map(len,chunks)))
target.write_bytes(bytes(header)+bytes(frame_header)+b"".join(chunks))
print("WROTE",target,"layers",names)
