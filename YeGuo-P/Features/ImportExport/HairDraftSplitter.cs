using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace YeGuo.UI.Prototype;

// The shipped LibreSprite v1.3 starter templates use one full-canvas RGBA compressed cel per layer.
// Preserve all Aseprite chunks other than the two explicitly selected target cels.
internal static class HairDraftSplitter
{
    private record Segment(ushort Type, byte[] Body);
    private record Layer(int Index, string Name);
    private const int Width = 700, Height = 840, BytesPerPixel = 4;

    public static void CopySketchToFrontAndBack(string source)
    {
        byte[] input = File.ReadAllBytes(source);
        if (input.Length < 144 || BitConverter.ToUInt16(input, 4) != 0xA5E0 ||
            BitConverter.ToUInt16(input, 6) != 1 ||
            BitConverter.ToUInt16(input, 8) != Width || BitConverter.ToUInt16(input, 10) != Height ||
            BitConverter.ToUInt16(input, 12) != 32)
            throw new InvalidDataException("只支持 YeGuo 的 700×840 单帧 RGBA 发型模板。");
        int frameStart = 128;
        if (BitConverter.ToUInt16(input, frameStart + 4) != 0xF1FA)
            throw new InvalidDataException("不是有效的 LibreSprite 帧。");
        int frameLength = BitConverter.ToInt32(input, frameStart);
        int chunksCount = BitConverter.ToUInt16(input, frameStart + 6);
        if (frameLength < 16 || frameStart + frameLength != input.Length)
            throw new InvalidDataException("模板帧长度不正确。");
        int pos = frameStart + 16;
        var chunks = new List<Segment>();
        var layers = new List<Layer>();
        for (int i = 0; i < chunksCount; i++)
        {
            if (pos + 6 > input.Length) throw new InvalidDataException("图层块不完整。");
            int size = BitConverter.ToInt32(input, pos);
            ushort type = BitConverter.ToUInt16(input, pos + 4);
            if (size < 6 || pos + size > input.Length) throw new InvalidDataException("图层块越界。");
            byte[] body = input.AsSpan(pos + 6, size - 6).ToArray();
            chunks.Add(new Segment(type, body));
            if (type == 0x2004)
            {
                if (body.Length < 18) throw new InvalidDataException("图层信息不完整。");
                int len = BitConverter.ToUInt16(body, 16);
                if (body.Length < 18 + len) throw new InvalidDataException("图层名称不完整。");
                layers.Add(new Layer(layers.Count, Encoding.UTF8.GetString(body, 18, len)));
            }
            pos += size;
        }
        if (pos != input.Length) throw new InvalidDataException("无法识别额外帧或尾部数据。");
        int sketchIndex = layers.Single(x => x.Name == "草稿_整体造型_不导出").Index;
        int frontIndex = layers.Single(x => x.Name == "绘制_头发前景层").Index;
        int backIndex = layers.Single(x => x.Name == "绘制_头发背景层").Index;
        var pixels = new Dictionary<int, byte[]>();
        var indexes = new Dictionary<int, int>();
        for (int i = 0; i < chunks.Count; i++)
        {
            if (chunks[i].Type != 0x2005) continue;
            byte[] b = chunks[i].Body;
            if (b.Length < 22 || BitConverter.ToUInt16(b, 7) != 2 ||
                BitConverter.ToUInt16(b, 16) != Width || BitConverter.ToUInt16(b, 18) != Height ||
                BitConverter.ToInt16(b, 2) != 0 || BitConverter.ToInt16(b, 4) != 0)
                throw new InvalidDataException("图层不是完整的 700×840 RGBA 压缩画布，请使用新模板。");
            int layer = BitConverter.ToUInt16(b, 0);
            using var rawStream = new MemoryStream(b, 20, b.Length - 20);
            using var decompressed = new ZLibStream(rawStream, CompressionMode.Decompress);
            using var buffer = new MemoryStream();
            decompressed.CopyTo(buffer);
            byte[] raw = buffer.ToArray();
            if (raw.Length != Width * Height * BytesPerPixel)
                throw new InvalidDataException("图层像素尺寸不符合模板。");
            pixels[layer] = raw;
            indexes[layer] = i;
        }
        if (!pixels.TryGetValue(sketchIndex, out var sketch) ||
            !pixels.TryGetValue(frontIndex, out var front) ||
            !pixels.TryGetValue(backIndex, out var back))
            throw new InvalidDataException("找不到草稿、前发或后发图层。");
        // The separate creative sketch lives at 315,320. Both target cells retain the exact
        // pixel position relative to a 100x150 head, preserving hand-drawn crisp edges.
        bool anySketch = false;
        for (int y = 0; y < 150; y++)
        for (int x = 0; x < 100; x++)
        {
            int at = ((320 + y) * Width + 315 + x) * 4;
            if (sketch[at + 3] != 0) anySketch = true;
            foreach (var target in new[] { (front, 0), (back, 150) })
            {
                int dst = ((target.Item2 + y) * Width + 600 + x) * 4;
                if (target.Item1[dst + 3] != 0)
                    throw new InvalidOperationException("前发或后发绘制区已有像素，为避免覆盖请先使用空白模板或自行拆分。");
            }
        }
        if (!anySketch) throw new InvalidOperationException("整体造型草稿区还是空白，请先在人物底模上绘制。");
        foreach (var target in new[] { (front, 0), (back, 150) })
        for (int y = 0; y < 150; y++)
            Buffer.BlockCopy(sketch, ((320 + y) * Width + 315) * 4,
                target.Item1, ((target.Item2 + y) * Width + 600) * 4, 100 * 4);
        foreach (int layer in new[] { frontIndex, backIndex })
        {
            var previous = chunks[indexes[layer]];
            using var mem = new MemoryStream();
            using (var z = new ZLibStream(mem, CompressionLevel.Optimal, true))
                z.Write(pixels[layer], 0, pixels[layer].Length);
            chunks[indexes[layer]] = new Segment(previous.Type,
                previous.Body.AsSpan(0, 20).ToArray().Concat(mem.ToArray()).ToArray());
        }
        using var result = new MemoryStream();
        result.Write(input, 0, 144);
        foreach (var c in chunks)
        {
            result.Write(BitConverter.GetBytes(c.Body.Length + 6));
            result.Write(BitConverter.GetBytes(c.Type));
            result.Write(c.Body);
        }
        byte[] output = result.ToArray();
        BitConverter.GetBytes(output.Length).CopyTo(output, 0);
        BitConverter.GetBytes(output.Length - 128).CopyTo(output, 128);
        string backup = source + ".before-split-" + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".bak";
        File.Copy(source, backup, false);
        string tmp = source + ".split.tmp";
        try { File.WriteAllBytes(tmp, output); File.Move(tmp, source, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
