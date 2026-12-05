"""Prepare a private-path-free copy of unsigned, locally built native PE binaries.

Only CodeView PDB references and three known SDL2 assert-source strings are
changed. No instructions, imports, exports or file sizes are changed. The
original build is preserved. Run the release privacy audit on the output.
"""
import argparse
import ctypes
import hashlib
import json
import pathlib
import re
import struct

SDL_ASSERT_FILES = {b"SDL_render_gl.c", b"SDL_render_gles2.c", b"SDL_render_sw.c"}
ABS_PATH = re.compile(rb"(?i)[a-z]:[\\/][ -~]+")

def clean(data, name):
    d = bytearray(data)
    pe = struct.unpack_from("<I", d, 0x3c)[0]
    if d[pe:pe+4] != b"PE\0\0":
        raise ValueError("Not a PE file")
    nsec, = struct.unpack_from("<H", d, pe + 6)
    opt_size, = struct.unpack_from("<H", d, pe + 20)
    opt = pe + 24
    if struct.unpack_from("<H", d, opt)[0] != 0x20b:
        raise ValueError("Expected PE32+")
    dd = opt + 112
    if struct.unpack_from("<II", d, dd + 4*8) != (0,0):
        raise ValueError("Refusing signed PE")
    original_checksum, = struct.unpack_from("<I", d, opt + 64)
    sections = []
    for i in range(nsec):
        p = opt+opt_size+i*40
        sec = bytes(d[p:p+8]).rstrip(b"\0")
        vs, va, raw_size, raw = struct.unpack_from("<IIII", d, p+8)
        if raw+raw_size > len(d):
            raise ValueError("Truncated section")
        sections.append((sec, va, raw, raw_size))
    def offset(rva, size):
        for sec, va, raw, count in sections:
            if va <= rva and rva+size <= va+count:
                return raw+rva-va
        raise ValueError("RVA outside file")
    def replace(start, end, value):
        if not any(sec == b".rdata" and raw<=start<=end<=raw+count
                   for sec,va,raw,count in sections):
            raise ValueError("Refusing change outside .rdata")
        if len(value)>end-start or d[end:end+1]!=b"\0":
            raise ValueError("Unexpected diagnostic string")
        d[start:end] = value.ljust(end-start,b"\0")
    kinds=[]
    rva, size=struct.unpack_from("<II",d,dd+6*8)
    if size:
        if size%28:
            raise ValueError("Invalid debug directory")
        start=offset(rva,size)
        for i in range(start,start+size,28):
            typ, length, addr, ptr=struct.unpack_from("<IIII",d,i+12)
            if typ!=2:
                continue
            if length<25 or ptr+length>len(d) or d[ptr:ptr+4]!=b"RSDS":
                raise ValueError("Unexpected CodeView record")
            a=ptr+24
            b=d.index(0,a,ptr+length)
            path=bytes(d[a:b])
            if b"/" in path or b"\\" in path:
                leaf=re.split(rb"[\\/]",path)[-1]
                if not leaf.lower().endswith(b".pdb"):
                    raise ValueError("Unexpected PDB reference")
                replace(a,b,leaf)
                kinds.append("CodeView PDB basename")
    if name.lower()=="sdl2.dll":
        for sec, va, raw, count in sections:
            if sec!=b".rdata":
                continue
            for m in ABS_PATH.finditer(bytes(d[raw:raw+count])):
                path=m.group()
                leaf=re.split(rb"[\\/]",path)[-1]
                if leaf in SDL_ASSERT_FILES and b"src" in path.lower():
                    replace(raw+m.start(),raw+m.end(),leaf)
                    kinds.append("SDL assert "+leaf.decode("ascii"))
    if kinds and original_checksum:
        # Windows' PE checksum function excludes the checksum field itself.
        fn=ctypes.WinDLL("imagehlp").CheckSumMappedFile
        fn.argtypes=[ctypes.c_void_p,ctypes.c_uint32,
                     ctypes.POINTER(ctypes.c_uint32),ctypes.POINTER(ctypes.c_uint32)]
        fn.restype=ctypes.c_void_p
        buf=(ctypes.c_ubyte*len(d)).from_buffer(d)
        old=ctypes.c_uint32()
        new=ctypes.c_uint32()
        if not fn(buf,len(d),ctypes.byref(old),ctypes.byref(new)):
            raise ValueError("PE checksum calculation failed")
        struct.pack_into("<I",d,opt+64,new.value)
        kinds.append("PE checksum updated")
    return bytes(d),kinds

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("input",type=pathlib.Path)
    ap.add_argument("output",type=pathlib.Path)
    args=ap.parse_args()
    if args.output.exists():
        raise SystemExit("Output must not already exist")
    cleaned=[]
    for p in sorted([*args.input.glob("*.dll"), *args.input.glob("libresprite.exe")]):
        original=p.read_bytes()
        result,kinds=clean(original,p.name)
        cleaned.append((p.name,result,{"name":p.name,"before":hashlib.sha256(original).hexdigest(),
                        "after":hashlib.sha256(result).hexdigest(),"changes":kinds}))
    if not any(name=="yeguo-editor-host.dll" for name,_,_ in cleaned):
        raise SystemExit("Missing native host")
    args.output.mkdir(parents=True)
    for name,d,_ in cleaned:
        (args.output/name).write_bytes(d)
    (args.output.parent/(args.output.name+"-sanitization.json")).write_text(
        json.dumps([x[2] for x in cleaned],indent=2)+"\n",encoding="utf-8")
    print("Prepared",len(cleaned),"PE binaries; modified",sum(bool(x[2]["changes"]) for x in cleaned))

if __name__=="__main__":
    main()
