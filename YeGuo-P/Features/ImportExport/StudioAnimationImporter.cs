using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal static class StudioAnimationImporter
{
    internal static string? SourceCode(string source) => Regex.Matches(source.Replace('\\', '/'),
        @"[mfu]_(?:cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)\d+", RegexOptions.IgnoreCase)
        .Cast<Match>().LastOrDefault()?.Value.ToLowerInvariant();

    private static string? Find(string relative) => new[] { Path.Combine(ResourcePaths.Root, relative), Path.Combine(ResourceLocator.SourceRoot, relative),
        Path.Combine(AppContext.BaseDirectory, relative), Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, relative) }.FirstOrDefault(File.Exists);

    internal static bool TryCreate(string source, string primaryPng, string? code, string target, string part, int sex)
    {
        if (code == null) return false;
        string? cachedMeta = Find(Path.Combine("Assets", "Dynamic", code, "meta.json"));
        string? motion = null; int available = 0;
        if (cachedMeta != null) {
            using var metadata = JsonDocument.Parse(File.ReadAllText(cachedMeta));
            motion = metadata.RootElement.GetProperty("motionName").GetString();
            available = metadata.RootElement.GetProperty("frames").GetInt32();
        } else {
            string? settings = Find(Path.Combine("data", "costume_render_meta.json"));
            if (settings != null) {
                using var metadata = JsonDocument.Parse(File.ReadAllText(settings));
                if (metadata.RootElement.TryGetProperty(code, out var item) && item.TryGetProperty("motionName", out var value)) motion = value.GetString();
            }
        }
        SKBitmap? strip = null;
        try {
            if (Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
                using var zip = ZipFile.OpenRead(source);
                using var data = JsonDocument.Parse(zip.GetEntry("data.json")!.Open());
                var symbols = data.RootElement.GetProperty("symbols");
                var animations = symbols.EnumerateArray().Where(x => x.TryGetProperty("className", out var c) &&
                    (c.GetString() ?? "").StartsWith(code + "_Animate", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (animations.Length > 0) {
                    var symbol = animations.FirstOrDefault(x => string.Equals(x.GetProperty("className").GetString(), code + "_Animate", StringComparison.OrdinalIgnoreCase));
                    if (symbol.ValueKind == JsonValueKind.Undefined || !symbol.TryGetProperty("path", out var path))
                        throw new InvalidDataException("该素材包含尚未识别的动画符号，未截取第一帧导入。");
                    var entry = zip.GetEntry(path.GetString()!) ?? throw new InvalidDataException("动画图片缺失。");
                    using var input = entry.Open(); strip = SKBitmap.Decode(input) ?? throw new InvalidDataException("动画图片无法解码。");
                    if (symbol.TryGetProperty("alpha", out var alphaPath) && !string.IsNullOrWhiteSpace(alphaPath.GetString())) {
                        var alphaEntry = zip.GetEntry(alphaPath.GetString()!) ?? throw new InvalidDataException("动画透明度图片缺失。");
                        using var alphaInput = alphaEntry.Open(); using var alpha = SKBitmap.Decode(alphaInput) ?? throw new InvalidDataException("动画透明度图片无法解码。");
                        if (alpha.Width != strip.Width || alpha.Height != strip.Height) throw new InvalidDataException("动画透明度尺寸不一致。");
                        for (int y = 0; y < strip.Height; y++) for (int x = 0; x < strip.Width; x++)
                            strip.SetPixel(x, y, strip.GetPixel(x, y).WithAlpha(alpha.GetPixel(x, y).Red));
                    }
                    if (strip.Width > 8192 || strip.Height > 8192 || (long)strip.Width * strip.Height > 16_000_000) throw new InvalidDataException("动画图集尺寸超限。");
                    int cellWidth = strip.Height == 150 ? 100 : strip.Height == 840 ? 700 : 0;
                    if (cellWidth == 0 || (cellWidth == 700 && strip.Width % cellWidth != 0) ||
                        ((strip.Width + cellWidth - 1) / cellWidth * cellWidth - strip.Width > 10))
                        throw new InvalidDataException("动画图集帧尺寸尚未识别，未截取第一帧导入。");
                    available = (strip.Width + cellWidth - 1) / cellWidth;
                }
            }
            if (strip == null && cachedMeta == null) return false;
            if (available < 1 || available > 256)
                throw new InvalidDataException("动态素材缺少有效帧，请更新完整资源。");
            motion = string.IsNullOrWhiteSpace(motion) ? "local-frames" : motion;
            string? timingFile = Find(Path.Combine("data", "costume_motion_timing.json"));
            List<MotionFrameStep>? known = null;
            if (timingFile != null)
            {
                using var timing = JsonDocument.Parse(File.ReadAllText(timingFile));
                if (timing.RootElement.TryGetProperty(motion, out var sequence))
                    known = JsonSerializer.Deserialize<List<MotionFrameStep>>(sequence.GetRawText());
            }
            var steps = MotionFrameSelector.PreviewSteps(motion, Enumerable.Range(1, available).ToArray(), known, authored: true)
                .Select(x => (Frame: x.frame, Duration: x.duration)).ToArray();
            if (steps.Length is < 1 or > 256 || steps.Any(x => x.Frame < 1 || x.Frame > available || x.Duration is < 10 or > 65535))
                throw new InvalidDataException("动画时序引用缺失帧或时长超出范围，未部分导入。");
            var aseFrames = new List<byte[]>(); var originals = new JsonArray();
            using var primary = ReadPrimary(source, primaryPng, code, target);
            string folder = Path.Combine(Path.GetDirectoryName(target)!, "AnimationSource"); Directory.CreateDirectory(folder);
            JsonObject? finalMeta = null;
            for (int i = 0; i < steps.Length; i++) {
                using var frame = ReadFrame(strip, cachedMeta, code, steps[i].Frame - 1);
                using var atlas = MakeAtlas(primary, frame, part);
                string png = Path.Combine(folder, i.ToString("000") + ".png");
                using (var image = SKImage.FromBitmap(atlas)) using (var encoded = image.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(png, encoded.ToArray());
                string ase = Path.ChangeExtension(png, ".ase");
                StudioTemplateImporter.Create(png, ase, part, sex);
                aseFrames.Add(File.ReadAllBytes(ase)); originals.Add(Convert.ToBase64String(File.ReadAllBytes(png)));
                finalMeta ??= JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(ase, ".yeguo.json")))!.AsObject();
            }
            using var output = new MemoryStream(); output.Write(aseFrames[0], 0, 128);
            for (int i = 0; i < aseFrames.Count; i++) {
                byte[] input = aseFrames[i]; var chunks = new List<byte[]>();
                for (int at = 144; at < input.Length;) {
                    int length = BitConverter.ToInt32(input, at); ushort type = BitConverter.ToUInt16(input, at + 4);
                    if (i == 0 || type == 0x2005) chunks.Add(input.AsSpan(at, length).ToArray());
                    at += length;
                }
                using var writer = new BinaryWriter(output, Encoding.UTF8, true);
                writer.Write(16 + chunks.Sum(x => x.Length)); writer.Write((ushort)0xF1FA); writer.Write((ushort)chunks.Count);
                writer.Write((ushort)steps[i].Duration); writer.Write((ushort)0); writer.Write((uint)chunks.Count);
                foreach (var chunk in chunks) writer.Write(chunk);
            }
            byte[] result = output.ToArray(); BitConverter.GetBytes(result.Length).CopyTo(result, 0);
            BitConverter.GetBytes((ushort)steps.Length).CopyTo(result, 6); BitConverter.GetBytes((ushort)steps[0].Duration).CopyTo(result, 16);
            File.WriteAllBytes(target, result);
            finalMeta!["smallCharacterSource"] = primary.Width == 100 ? "missing" : strip?.Height == 840 ? "animated-atlas" : "static-original";
            finalMeta["baseAtlasFramesPng"] = originals;
            finalMeta["animationMotion"] = motion;
            finalMeta["animationSourceFrames"] = new JsonArray(steps.Select(x => JsonValue.Create(x.Frame)).ToArray());
            finalMeta["animationDurations"] = new JsonArray(steps.Select(x => JsonValue.Create(x.Duration)).ToArray());
            if (primary.Width == 160 && primary.Height == 60 && strip?.Height != 840) finalMeta["originalCompactDirectionsPng"] = Encode(primary);
            File.WriteAllText(Path.ChangeExtension(target, ".yeguo.json"), finalMeta.ToJsonString(new() { WriteIndented = true }));
            return true;
        } finally { strip?.Dispose(); }
    }

    // Portrait-only dynamic caches do not contain the small character. Recover the
    // original primary symbol instead of leaving every small paint layer empty.
    private static SKBitmap ReadPrimary(string source, string primaryPng, string code, string target)
    {
        var primary = SKBitmap.Decode(primaryPng) ?? throw new InvalidDataException("无法读取原图。");
        if (primary.Width != 100 || primary.Height != 150) return primary;
        string? package = new[] { Path.Combine(Path.GetDirectoryName(source)!, "asset.zip"),
            Find(Path.Combine("h5_costumes", code, "asset.zip")),
            Find(Path.Combine("cache", "h5_costumes", code, "asset.zip")),
            Find(Path.Combine("Assets", "CostumeSamples", code, "asset.zip")) }.FirstOrDefault(x => x != null && File.Exists(x));
        string? png = new[] { Path.Combine(Path.GetDirectoryName(source)!, "source.png"),
            Find(Path.Combine("h5_costumes", code, "source.png")),
            Find(Path.Combine("cache", "h5_costumes", code, "source.png")) }.FirstOrDefault(x => x != null && File.Exists(x));
        string recovered = Path.Combine(Path.GetDirectoryName(target)!, "small-character-source.png");
        if (package != null) {
            var info = H5CostumePackageCodec.ExtractPrimaryImage(package, recovered);
            if (!string.Equals(info.Code, code, StringComparison.OrdinalIgnoreCase)) {
                primary.Dispose(); throw new InvalidDataException("小人物原包编号与动画不一致。");
            }
            png = recovered;
        }
        if (png == null) return primary;
        using var original = SKBitmap.Decode(png) ?? throw new InvalidDataException("小人物原图无法读取。");
        if (!(original.Width == 700 && original.Height == 840 || original.Width == 160 && original.Height == 60)) return primary;
        primary.Dispose(); return original.Copy();
    }

    private static string Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(bytes.ToArray());
    }

    private static SKBitmap ReadFrame(SKBitmap? strip, string? cachedMeta, string code, int frame)
    {
        if (strip != null) {
            int width = strip.Height == 150 ? 100 : 700;
            var result = new SKBitmap(width, strip.Height); using var canvas = new SKCanvas(result);
            canvas.Clear(SKColors.Transparent);
            int actualWidth = Math.Min(width, strip.Width - frame * width);
            canvas.DrawBitmap(strip, new SKRect(frame * width, 0, frame * width + actualWidth, strip.Height), new SKRect(0, 0, actualWidth, strip.Height));
            return result;
        }
        string path = Path.Combine(Path.GetDirectoryName(cachedMeta!)!, frame.ToString("00") + ".png");
        return SKBitmap.Decode(path) ?? throw new InvalidDataException("缺少动画帧：" + code + "/" + Path.GetFileName(path));
    }

    private static SKBitmap MakeAtlas(SKBitmap primary, SKBitmap frame, string part)
    {
        if (frame.Width == 700 && frame.Height == 840) return frame.Copy();
        if (frame.Width != 100 || frame.Height != 150) throw new InvalidDataException("动态素材帧必须为100×150或700×840。");
        var atlas = new SKBitmap(700, 840); using var canvas = new SKCanvas(atlas); canvas.Clear(SKColors.Transparent);
        if (primary.Width == 700 && primary.Height == 840) canvas.DrawBitmap(primary, 0, 0);
        else if (primary.Width == 160 && primary.Height == 60 && part is "hair" or "hats" or "bear" or "glas" or "mask") {
            canvas.DrawBitmap(primary, new SKRect(40, 0, 80, 60), new SKRect(0, 0, 40, 60));
            canvas.DrawBitmap(primary, new SKRect(120, 0, 160, 60), new SKRect(0, 420, 40, 480));
        } else if (primary.Height == 60 && primary.Width >= 40 && primary.Width % 40 == 0 &&
                   part is "hair" or "hats" or "bear" or "glas" or "mask") {
            canvas.DrawBitmap(primary, new SKRect(0, 0, 40, 60), new SKRect(0, 0, 40, 60));
        } else if (primary.Width != 100 || primary.Height != 150) {
            atlas.Dispose(); throw new InvalidDataException("未识别动态素材的静态方向图集。");
        }
        int y = part is "hair" or "hats" or "bear" or "glas" or "mask" ? 0 : part == "wing" ? 450 : 300;
        using var clear = new SKPaint { BlendMode = SKBlendMode.Clear };
        canvas.DrawRect(new SKRect(600, y, 700, y + 150), clear); canvas.DrawBitmap(frame, 600, y);
        return atlas;
    }
}
