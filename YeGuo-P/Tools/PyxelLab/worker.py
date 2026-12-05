"""Headless Pyxel worker. stdout is a length-prefixed binary protocol, never UI."""
import contextlib
import ctypes
import io
import json
from pathlib import Path
import struct
import sys
import traceback
import types

protocol = sys.stdout.buffer


def render(request):
    import pyxel
    from PIL import Image
    source = request["source"]
    filename = request["filename"]
    module = types.ModuleType("yeguo_scene")
    module.__file__ = filename
    exec(compile(source, filename, "exec"), module.__dict__)
    w, h = module.SIZE
    count, duration = module.FRAME_COUNT, module.DURATION_MS
    if any(type(v) is not int for v in (w, h, count, duration)):
        raise ValueError("尺寸、帧数和时长必须是整数")
    if not (1 <= w <= 512 and 1 <= h <= 512 and 1 <= count <= 64 and 10 <= duration <= 65535):
        raise ValueError("尺寸需为1..512，帧数1..64，时长10..65535毫秒")
    palette = module.PALETTE
    if not 1 <= len(palette) <= 16 or any(type(c) is not int or not 0 <= c <= 0xffffff for c in palette):
        raise ValueError("PALETTE 需为1..16个 RGB 十六进制颜色，0号色透明")
    colors = [component for c in palette for component in (c >> 16, (c >> 8) & 255, c & 255)]
    colors += [0] * (768 - len(colors))
    pixels = bytearray()
    for i in range(count):
        image = pyxel.Image(w, h)
        module.render(i, image)
        indices = ctypes.string_at(image.data_ptr(), w * h)
        if max(indices) >= len(palette):
            raise ValueError(f"第{i+1}帧使用了 PALETTE 中不存在的色号")
        indexed = Image.frombytes("P", (w, h), indices)
        indexed.putpalette(colors)
        indexed.info["transparency"] = 0
        pixels.extend(indexed.convert("RGBA").tobytes())
    return {"ok": True, "width": w, "height": h, "frames": count,
            "duration": duration, "format": "RGBA8-straight", "bytes": len(pixels)}, pixels


def main():
    for line in sys.stdin.buffer:
        log = io.StringIO()
        try:
            request = json.loads(line)
            with contextlib.redirect_stdout(log), contextlib.redirect_stderr(log):
                metadata, pixels = render(request)
            metadata["log"] = log.getvalue()[-8192:]
        except BaseException:
            metadata = {"ok": False, "error": traceback.format_exc()[-8192:], "log": log.getvalue()[-8192:]}
            pixels = b""
        header = json.dumps(metadata, ensure_ascii=False).encode("utf-8")
        protocol.write(struct.pack("<I", len(header)))
        protocol.write(header)
        protocol.write(pixels)
        protocol.flush()


if __name__ == "__main__":
    main()
