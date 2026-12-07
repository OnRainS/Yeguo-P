using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace YeGuo.UI.Prototype;

// A genuine ordinary ASE document, independent of garment assets and mappings.
internal static class StudioBlankDocument
{
    internal static string Create(string directory, int width, int height, int mode, int background)
    {
        if (width is < 1 or > 65535 || height is < 1 or > 65535 ||
            (long)width * height > 16_777_216 || mode is < 0 or > 2 || background is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(width), "画布尺寸或颜色参数超出范围（最多 16777216 像素）。");
        int depth = mode == 0 ? 32 : mode == 1 ? 16 : 8;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(0); writer.Write((ushort)0xA5E0); writer.Write((ushort)1);
        writer.Write((ushort)width); writer.Write((ushort)height); writer.Write((ushort)depth);
        writer.Write(1u); writer.Write((ushort)100); writer.Write(0u); writer.Write(0u);
        writer.Write(0u); writer.Write((ushort)256); writer.Write((byte)1); writer.Write((byte)1);
        writer.Write(new byte[128 - (int)stream.Position]);
        writer.Write(0); writer.Write((ushort)0xF1FA); writer.Write((ushort)0);
        writer.Write((ushort)100); writer.Write((ushort)0); writer.Write(0u);
        ushort chunks = 0;
        void Chunk(ushort type, Action<BinaryWriter> body)
        {
            long start = stream.Position;
            writer.Write(0); writer.Write(type);
            body(writer);
            long end = stream.Position;
            stream.Position = start; writer.Write((int)(end - start)); stream.Position = end;
            chunks++;
        }
        // Index zero is transparent; black and white have distinct opaque indices.
        Chunk(4, w =>
        {
            w.Write((ushort)1); w.Write((byte)0); w.Write((byte)0);
            for (int i = 0; i < 256; i++)
            {
                byte v = (byte)Math.Max(0, i - 1);
                if (i == 255) v = 255;
                w.Write(v); w.Write(v); w.Write(v);
            }
        });
        Chunk(0x2004, w =>
        {
            w.Write((ushort)3); // visible, editable normal layer
            for (int i = 0; i < 5; i++) w.Write((ushort)0);
            w.Write((byte)255); w.Write(new byte[3]);
            byte[] name = Encoding.UTF8.GetBytes("Layer 1");
            w.Write((ushort)name.Length); w.Write(name);
        });
        if (background != 0)
        {
            Chunk(0x2005, w =>
            {
                w.Write((ushort)0); w.Write((short)0); w.Write((short)0);
                w.Write((byte)255); w.Write((ushort)2); w.Write(new byte[7]);
                w.Write((ushort)width); w.Write((ushort)height);
                byte[] row = new byte[width * (depth / 8)];
                byte v = background == 1 ? (byte)255 : (byte)0;
                for (int x = 0; x < width; x++)
                {
                    int at = x * (depth / 8);
                    if (depth == 8) row[at] = background == 1 ? (byte)255 : (byte)1;
                    else {
                        for (int i = 0; i < depth / 8 - 1; i++) row[at + i] = v;
                        row[at + depth / 8 - 1] = 255;
                    }
                }
                using var compressed = new ZLibStream(stream, CompressionLevel.Fastest, true);
                for (int y = 0; y < height; y++) compressed.Write(row);
            });
        }
        int size = (int)stream.Length;
        stream.Position = 0; writer.Write(size);
        stream.Position = 128; writer.Write(size - 128);
        stream.Position = 134; writer.Write(chunks);
        stream.Position = 140; writer.Write((uint)chunks);
        writer.Flush();
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"Untitled_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.ase");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        stream.Position = 0; stream.CopyTo(output);
        return path;
    }
}
