using System;
using System.IO;
using System.Text.Json;
using SkiaSharp;
using YeGuo.UI.Prototype;

internal static class SnapshotExportSmoke
{
    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "yeguo-snapshot-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string manifest = Path.Combine(root, "fixture.yeguo.json");
            string snapshots = Path.Combine(root, "snapshot");
            Directory.CreateDirectory(snapshots);
            File.WriteAllText(manifest, JsonSerializer.Serialize(new
            {
                part = "clot",
                canvas = new { width = 700, height = 840 },
                layers = new[] { new { name = "绘制层", export = true } },
                regions = Array.Empty<object>()
            }));
            byte[] bgra = new byte[700 * 840 * 4];
            int offset = (123 * 700 + 234) * 4;
            bgra[offset] = 0x33;
            bgra[offset + 1] = 0x66;
            bgra[offset + 2] = 0xCC;
            bgra[offset + 3] = 0xFF;
            File.WriteAllBytes(Path.Combine(snapshots, "0.bgra"), bgra);
            string output = Path.Combine(root, "snapshot-export.png");
            PicaLayerExporter.Export(manifest, output, snapshots);
            using var image = SKBitmap.Decode(output) ?? throw new Exception("snapshot export PNG cannot be decoded");
            if (image.Width != 700 || image.Height != 840) throw new Exception("snapshot export dimensions changed");
            if (image.GetPixel(234, 123) != new SKColor(0xCC, 0x66, 0x33, 0xFF))
                throw new Exception("snapshot export BGRA channel order or pixel position changed");
            Console.WriteLine("PASS: current embedded snapshot exporter preserves BGRA pixels and 700x840 dimensions");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}