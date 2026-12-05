from pathlib import Path
import struct,zlib
root=Path(__file__).parent
b=(root/'output/yeguo_hair_f_layered.ase').read_bytes()
pos=144;names=[];chunks=[]
while pos<len(b):
 size,typ=struct.unpack_from('<IH',b,pos)
 chunk=bytearray(b[pos:pos+size])
 if typ==0x2004:
  n=struct.unpack_from('<H',chunk,22)[0]
  names.append(chunk[24:24+n].decode('utf8'))
 if typ==0x2005 and names[struct.unpack_from('<H',chunk,6)[0]]=='草稿_整体造型_不导出':
  raw=bytearray(zlib.decompress(chunk[26:]))
  ix=((320+34)*700+315+28)*4
  raw[ix:ix+4]=bytes((220,55,10,255))
  chunk=chunk[:26]+zlib.compress(raw)
  struct.pack_into('<I',chunk,0,len(chunk))
 chunks.append(chunk)
 pos+=size
new=bytearray(b[:144])+b''.join(chunks)
struct.pack_into('<I',new,0,len(new))
struct.pack_into('<I',new,128,len(new)-128)
(root/'output/split_fixture.ase').write_bytes(new)
print('fixture created')
