using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

// Inverse of the shipped region mapping. Coordinates are copied exactly, never stretched.
internal static class StudioTemplateImporter
{
    private sealed record Chunk(ushort Type, byte[] Bytes);
    internal static string Create(string atlasPath, string target, string part, int sex)
    {
        string stem = $"yeguo_{part}_{(sex == 1 ? "m" : "f")}_compact";
        string template = new[] { Path.Combine(AppContext.BaseDirectory, "PicaTemplate", stem + ".ase"),
            Path.Combine(ResourceLocator.SourceRoot, "Tools", "PicaTemplate", "output", stem + ".ase") }.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("找不到该分类的分层模板：" + part);
        var meta = JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(template, ".yeguo.json")))!.AsObject();
        if (meta["part"]!.GetValue<string>() != part || meta["layout"]!.GetValue<string>() == "compact-reference")
            throw new InvalidDataException("该分类暂无可用的素材映射。");
        using var atlas = SKBitmap.Decode(atlasPath) ?? throw new InvalidDataException("无法读取素材图集。");
        if (atlas.Width != 700 || atlas.Height != 840)
            throw new InvalidDataException($"分类素材需要700×840标准图集，当前为{atlas.Width}×{atlas.Height}；请提供完整图集，不能用预览图代替。");
        byte[] original = File.ReadAllBytes(template);
        if (BitConverter.ToUInt16(original, 4) != 0xA5E0 || BitConverter.ToUInt16(original, 6) != 1 ||
            BitConverter.ToUInt16(original, 8) != 240 || BitConverter.ToUInt16(original, 10) != 250 || BitConverter.ToUInt16(original, 12) != 32)
            throw new InvalidDataException("导入需要单帧240×250 RGBA分层模板。");
        var chunks = new List<Chunk>(); var layerNames = new List<string>();
        for (int at = 144; at < original.Length;) {
            int size = BitConverter.ToInt32(original, at); ushort type = BitConverter.ToUInt16(original, at + 4);
            if (size < 6 || size > original.Length - at) throw new InvalidDataException("模板块长度不正确。");
            byte[] body = original.AsSpan(at + 6, size - 6).ToArray(); chunks.Add(new(type, body));
            if (type == 0x2004) layerNames.Add(Encoding.UTF8.GetString(body, 18, BitConverter.ToUInt16(body, 16)));
            at += size;
        }
        var regions = meta["regions"]!.AsArray(); var layers = meta["layers"]!.AsArray();
        // Template authoring joins arm pixels and applies a silhouette mask on export.
        // Imported original arm art must retain its own pixels, including wide sleeves.
        foreach (var region in regions.OfType<JsonObject>()) {
            if (region["split"]?.GetValue<string>() == "arm") {
                string name = region["name"]!.GetValue<string>() + "_手臂";
                region["name"] = name; region.Remove("split"); region.Remove("mask");
                if (!layerNames.Contains(name)) {
                    layerNames.Add(name); layers.Add(new JsonObject { ["name"] = name, ["export"] = true });
                    using var body = new MemoryStream(); using var writer = new BinaryWriter(body);
                    byte[] utf = Encoding.UTF8.GetBytes(name);
                    writer.Write((ushort)3); writer.Write((ushort)0); writer.Write((ushort)0);
                    writer.Write((ushort)0); writer.Write((ushort)0); writer.Write((ushort)0);
                    writer.Write((byte)255); writer.Write(new byte[3]); writer.Write((ushort)utf.Length); writer.Write(utf);
                    chunks.Add(new(0x2004, body.ToArray()));
                }
            }
        }
        var pixels = layers.OfType<JsonObject>().Where(x => x["export"]!.GetValue<bool>())
            .ToDictionary(x => x["name"]!.GetValue<string>(), _ => new byte[240 * 250 * 4]);
        var usedTargets = new HashSet<string>();
        foreach (var region in regions.OfType<JsonObject>()) {
            string name = region["name"]!.GetValue<string>(); var src = region["source"]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();
            var dst = region["target"]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();
            string key = string.Join(",", dst) + $",{src[2]},{src[3]}";
            // Wings offer foreground/background paint layers for one source cell.
            // Put original pixels in the background layer once; keep foreground available.
            if (!usedTargets.Add(key)) continue;
            if (src[0] < 0 || src[1] < 0 || src[0] + src[2] > 240 || src[1] + src[3] > 250 ||
                dst[0] < 0 || dst[1] < 0 || dst[0] + src[2] > atlas.Width || dst[1] + src[3] > atlas.Height)
                throw new InvalidDataException("素材映射区域超出画布。");
            byte[] layer = pixels[name];
            for (int y = 0; y < src[3]; y++) for (int x = 0; x < src[2]; x++) {
                var color = atlas.GetPixel(dst[0] + x, dst[1] + y); int i = ((src[1] + y) * 240 + src[0] + x) * 4;
                layer[i] = color.Red; layer[i + 1] = color.Green; layer[i + 2] = color.Blue; layer[i + 3] = color.Alpha;
            }
        }
        var paintIds = pixels.Keys.ToDictionary(name => layerNames.IndexOf(name), name => pixels[name]);
        if (paintIds.ContainsKey(-1)) throw new InvalidDataException("模板绘制层缺失。");
        chunks.RemoveAll(c => c.Type == 0x2005 && paintIds.ContainsKey(BitConverter.ToUInt16(c.Bytes, 0)));
        foreach (var (index, rgba) in paintIds) {
            using var body = new MemoryStream(); using (var writer = new BinaryWriter(body, Encoding.UTF8, true)) {
                writer.Write((ushort)index); writer.Write((short)0); writer.Write((short)0);
                writer.Write((byte)255); writer.Write((ushort)2); writer.Write(new byte[7]); writer.Write((ushort)240); writer.Write((ushort)250);
            }
            using (var zlib = new ZLibStream(body, CompressionLevel.Optimal, true)) zlib.Write(rgba);
            chunks.Add(new(0x2005, body.ToArray()));
        }
        using var output = new MemoryStream(); output.Write(original, 0, 144);
        using (var writer = new BinaryWriter(output, Encoding.UTF8, true)) foreach (var chunk in chunks) {
            writer.Write(chunk.Bytes.Length + 6); writer.Write(chunk.Type); writer.Write(chunk.Bytes);
        }
        byte[] result = output.ToArray(); BitConverter.GetBytes(result.Length).CopyTo(result, 0);
        BitConverter.GetBytes(result.Length - 128).CopyTo(result, 128); BitConverter.GetBytes((ushort)chunks.Count).CopyTo(result, 134);
        BitConverter.GetBytes((uint)chunks.Count).CopyTo(result, 140); File.WriteAllBytes(target, result);
        meta.Remove("motionExpansion");
        // Preserve all unrepresented directional/action cells and their exact pixel positions.
        // Embed the original PNG in the sidecar so Save As remains portable with its mapping.
        meta["baseAtlasPng"] = Convert.ToBase64String(File.ReadAllBytes(atlasPath));
        meta["importMode"] = "classified-atlas-v1";
        File.WriteAllText(Path.ChangeExtension(target, ".yeguo.json"), meta.ToJsonString(new() { WriteIndented = true }));
        return target;
    }
}
