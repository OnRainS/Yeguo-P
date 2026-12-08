using System;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal sealed record CatalogPngExport(byte[] Png);

internal static class CatalogPngExporter
{
    // Rebuild a genuine player-editable H5 atlas from the same normalized layers
    // consumed by the DIY importer. Only the large preview and neutral front/back
    // cells are copied; action strips stay empty for a later optional generation step.
    internal static CatalogPngExport Create(string part, Func<string, string?> find, bool useMask = false)
    {
        if (!DiyGarmentLibrary.Parts.Contains(part, StringComparer.Ordinal))
            throw new InvalidDataException("不支持的自制部件类型：" + part);

        using var atlas = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul);
        atlas.Erase(SKColors.Transparent);

        foreach (string id in DiyAtlasDraft.RequiredCells(part))
        {
            var cell = DiyAtlasDraft.Cell(id);
            string[] candidates = LayerFiles(part, id);
            if (!CopyLayer(atlas, cell, candidates, find, WhiteMaskCompositor.UsesBodyMask(part, useMask)))
                throw new InvalidDataException($"缺少{cell.Label}（{cell.Width}×{cell.Height}）。该素材没有完整的正背基础图，不能导出为可再导入图集。");
        }

        // Hair uses independent rear and front portrait layers. The rear portrait
        // is optional in older caches, but must be retained whenever it exists.
        if (part == "hair")
        {
            var rear = DiyAtlasDraft.Cell("preview-back");
            CopyLayer(atlas, rear, new[] { "head_back_masked.png", "head_back.png" }, find);
        }

        // Keep this file as the player's editable base atlas: no original action
        // strips are copied and no approximate motion frames are baked into it.
        // The existing action-generation command remains a separate optional step.

        using var image = SKImage.FromBitmap(atlas);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new IOException("PNG 编码失败。");
        byte[] png = encoded.ToArray();

        // Validate the actual exported bytes with the exact same gate used by
        // DiyBatchImport, before showing the Save dialog.
        string temp = Path.Combine(ManagedCache.TemporaryDirectory,
            "yeguo-catalog-atlas-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            File.WriteAllBytes(temp, png);
            var inspection = DiyAtlasDraft.Inspect(temp, part);
            if (!inspection.CanWearInSimulator)
                throw new InvalidDataException("导出图集未通过自制素材导入检查：" + inspection.Summary);
        }
        finally { try { File.Delete(temp); } catch (IOException) { } }

        return new CatalogPngExport(png);
    }

    private static string[] LayerFiles(string part, string cell) => (part, cell) switch
    {
        (_, "preview-head") => new[] { "head_front_masked.png", "head_front.png", "catalog.png" },
        (_, "preview-body") => new[] { "body.png", "catalog.png" },
        (_, "preview-wing") => new[] { "wing_mask.png" },
        (_, "dir-head-front") => new[] { "dir3_head.png" },
        (_, "dir-head-back") => new[] { "dir7_head.png" },
        (_, "dir-body-front") when part == "wing" => new[] { "dir3_wing.png" },
        (_, "dir-body-back") when part == "wing" => new[] { "dir7_wing.png" },
        (_, "dir-body-front") => new[] { "dir3_body.png" },
        (_, "dir-body-back") => new[] { "dir7_body.png" },
        (_, "dir-arm-front") => new[] { "dir3_arm.png" },
        (_, "dir-arm-back") => new[] { "dir7_arm.png" },
        (_, "dir-leg-front") => new[] { "dir3_leg.png" },
        (_, "dir-leg-back") => new[] { "dir7_leg.png" },
        _ => Array.Empty<string>()
    };

    private static bool CopyLayer(SKBitmap target, DiyAtlasCell cell, string[] candidates,
        Func<string, string?> find, bool whiteMask = false)
    {
        foreach (string filename in candidates)
        {
            string? path = find(filename);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            using var source = SKBitmap.Decode(path);
            if (source == null || source.Width != cell.Width || source.Height != cell.Height)
                continue;

            for (int y = 0; y < cell.Height; y++)
                for (int x = 0; x < cell.Width; x++)
                {
                    var pixel = source.GetPixel(x, y);
                    // PNG uses actual alpha, not the source format's white cutout marker.
                    target.SetPixel(cell.X + x, cell.Y + y,
                        whiteMask && WhiteMaskCompositor.IsCutout(pixel) ? SKColors.Transparent : pixel);
                }
            return true;
        }

        return false;
    }
}
