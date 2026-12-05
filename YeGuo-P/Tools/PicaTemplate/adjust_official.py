from pathlib import Path
p=Path('Tools/PicaTemplate/make_compact.py')
s=p.read_text('utf8')
s=s.replace('source_sprite(actor/f"model_{sex}{kind}.png",(38,45))','source_sprite(actor/f"model_{sex}{kind}.png",BIG)')
s=s.replace('source_sprite(fp,(38,45))','source_sprite(fp,BIG)')
s=s.replace('(235,45 if direction==3 else 145)','(SMALL_FRONT if direction==3 else SMALL_BACK)')
s=s.replace('[38,45,100,150]','[19,48,100,150]')
s=s.replace('[235,45,40,60]','[181,86,40,60]')
s=s.replace('[235,145,40,60]','[181,172,40,60]')
# Background follows the official template grid, below all drawing layers.
s=s.replace('entries=[\n', 'entries=[\n  ("参考_官方版式", "layout", True, False),\n',1)
s=s.replace('  if kind in ("head","body","leg"):', '''  if kind=="layout":
   from PIL import ImageDraw, ImageFont
   paint=ImageDraw.Draw(canvas)
   paint.rectangle((0,0,159,249),fill=(251,251,251,255))
   paint.rectangle((160,0,239,48),fill=(248,69,137,255))
   paint.rectangle((160,49,239,163),fill=(253,253,253,255))
   paint.rectangle((160,164,239,249),fill=(253,253,253,255))
   for y in (0,49,164):
    paint.line((160,y,239,y),fill=(194,194,194,255),width=2)
   paint.line((159,0,159,249),fill=(194,194,194,255),width=2)
   # Small vector gender glyphs; not part of clothing export.
   paint.ellipse((187,7,212,30),outline=(255,255,255,255),width=4)
   if sex=="f":
    paint.line((199,30,199,43),fill=(255,255,255,255),width=4)
    paint.line((192,37,206,37),fill=(255,255,255,255),width=4)
   else:
    paint.line((208,11,221,3),fill=(255,255,255,255),width=4)
    paint.line((211,3,221,3),fill=(255,255,255,255),width=4)
    paint.line((221,3,221,13),fill=(255,255,255,255),width=4)
  elif kind in ("head","body","leg"):''')
p.write_text(s,'utf8')
q=Path('LibreSpriteExchange.cs')
t=q.read_text('utf8').replace('part == "hair" ? "_v7.ase"','part == "hair" ? "_v8.ase"')
q.write_text(t,'utf8')
print('changed')
