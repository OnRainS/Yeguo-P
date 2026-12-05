from pathlib import Path
p=Path(__file__).parents[2]/"PicaLayerExporter.cs"
s=p.read_text("utf8")
s=s.replace('''        if (width != 700 || height != 840)
            throw new InvalidDataException("模板尺寸必须为 700×840。");''','''        bool compact = data.TryGetProperty("layout", out var layout) && layout.GetString() == "compact-hair";
        if (!compact && (width != 700 || height != 840))
            throw new InvalidDataException("模板尺寸必须为 700×840。");
        if (compact && (width != 320 || height != 250))
            throw new InvalidDataException("三人物发型模板尺寸必须为 320×250。");''')
s=s.replace('''            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))''','''            using var surface = SKSurface.Create(new SKImageInfo(compact ? 700 : width, compact ? 840 : height, SKColorType.Bgra8888, SKAlphaType.Premul))''')
s=s.replace('''                surface.Canvas.DrawBitmap(image, 0, 0, paint);''','''                if (compact)
                {
                    var region = data.GetProperty("regions").EnumerateArray()
                        .First(x => x.GetProperty("name").GetString() == name);
                    var src = region.GetProperty("source").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    var dst = region.GetProperty("target").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    surface.Canvas.DrawBitmap(image,
                        new SKRect(src[0], src[1], src[0] + src[2], src[1] + src[3]),
                        new SKRect(dst[0], dst[1], dst[0] + src[2], dst[1] + src[3]), paint);
                }
                else surface.Canvas.DrawBitmap(image, 0, 0, paint);''')
p.write_text(s,"utf8")
p=Path(__file__).parents[2]/"LibreSpriteExchange.cs"
s=p.read_text("utf8")
s=s.replace('string stem = $"yeguo_{part}_{sex}_layered";','string stem = part == "hair" ? $"yeguo_hair_{sex}_compact" : $"yeguo_{part}_{sex}_layered";')
s=s.replace('(part == "hair" ? "_v8.ase" : "_v2.ase")','(part == "hair" ? "_v1.ase" : "_v2.ase")')
s=s.replace('''            HairDraftSplitter.CopySketchToFrontAndBack(_lastTemplate);''','''            if (Path.GetFileName(_lastTemplate).Contains("_compact_", StringComparison.OrdinalIgnoreCase))
            {
                LibreSpriteStatus.Text = "三人物模板可直接在重叠的前发/后发图层绘制，无需拆分总稿。";
                return;
            }
            HairDraftSplitter.CopySketchToFrontAndBack(_lastTemplate);''')
p.write_text(s,"utf8")
print("export and template selection patched")
