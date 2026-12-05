from pathlib import Path
p=Path("PicaLayerExporter.cs");s=p.read_text("utf8")
a=s.index('                    var region = data.GetProperty("regions").EnumerateArray()')
b=s.index('                }\n                else surface.Canvas.DrawBitmap',a)
s=s[:a]+'''                    foreach (var region in data.GetProperty("regions").EnumerateArray()
                        .Where(x => x.GetProperty("name").GetString() == name))
                    {
                        var src = region.GetProperty("source").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                        var dst = region.GetProperty("target").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                        string? split = region.TryGetProperty("split", out var mode) ? mode.GetString() : null;
                        if (split is "arm" or "body")
                        {
                            string relative = region.GetProperty("mask").GetString() ?? "";
                            string[] paths = {
                                Path.Combine(ResourceLocator.SourceRoot, relative.Replace('/', Path.DirectorySeparatorChar)),
                                Path.Combine(AppContext.BaseDirectory, relative.Replace('/', Path.DirectorySeparatorChar))
                            };
                            string maskPath = paths.FirstOrDefault(File.Exists)
                                ?? throw new FileNotFoundException("无法找到手臂参考轮廓，无法安全拆分上衣：" + relative);
                            using var mask = SKBitmap.Decode(maskPath)
                                ?? throw new InvalidDataException("手臂轮廓无法读取：" + relative);
                            if (mask.Width != src[2] || mask.Height != src[3])
                                throw new InvalidDataException("手臂轮廓尺寸不匹配：" + relative);
                            using var partial = new SKBitmap(src[2], src[3]);
                            for (int py = 0; py < src[3]; py++)
                            for (int px = 0; px < src[2]; px++)
                            {
                                var pixel = image.GetPixel(src[0] + px, src[1] + py);
                                bool arm = mask.GetPixel(px, py).Alpha > 0;
                                partial.SetPixel(px, py, arm == (split == "arm") ? pixel : SKColors.Transparent);
                            }
                            surface.Canvas.DrawBitmap(partial, dst[0], dst[1], paint);
                        }
                        else
                            surface.Canvas.DrawBitmap(image,
                                new SKRect(src[0], src[1], src[0] + src[2], src[1] + src[3]),
                                new SKRect(dst[0], dst[1], dst[0] + src[2], dst[1] + src[3]), paint);
                    }
'''+s[b:]
p.write_text(s,"utf8")
print("implemented masked top atlas split")
