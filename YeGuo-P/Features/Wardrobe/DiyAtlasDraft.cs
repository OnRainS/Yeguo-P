using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal sealed record DiyAtlasCell(string Id, string Label, int X, int Y, int Width, int Height);
internal sealed record DiyAtlasCheck(bool CanWearInSimulator, IReadOnlyList<string> Missing, bool ValidFormat, bool HasArt)
{
    public bool CanImportLocally => ValidFormat && HasArt;
    public string Summary => !ValidFormat ? string.Join("、", Missing)
        : !HasArt ? "图集尚无绘制内容。"
        : CanWearInSimulator
        ? "尺寸及必要图层检查通过，可在 YeGuo 本地换装预览；这不代表游戏服务器认可自制装备。"
        : "仍缺少：" + string.Join("、", Missing) + "（可入库，缺失区域暂不显示）";
}

// This is a strict image staging tool, not a generator of imaginary rear or side art.
// Cell coordinates are based on the actual CostumePackageProcessor crop layout.
internal static class DiyAtlasDraft
{
    public static readonly IReadOnlyList<DiyAtlasCell> Cells = new[]
    {
        new DiyAtlasCell("preview-head", "正面头部预览", 600, 0, 100, 150),
        new DiyAtlasCell("preview-back", "背面头部预览", 600, 150, 100, 150),
        new DiyAtlasCell("preview-body", "大人物上衣", 600, 300, 100, 150),
        new DiyAtlasCell("preview-wing", "背部装饰预览", 600, 450, 100, 150),
        new DiyAtlasCell("dir-head-front", "正面头部素材", 0, 0, 40, 60),
        new DiyAtlasCell("dir-head-back", "背面头部素材", 0, 420, 40, 60),
        new DiyAtlasCell("dir-body-front", "正面身体素材", 0, 60, 40, 60),
        new DiyAtlasCell("dir-body-back", "背面身体素材", 0, 480, 40, 60),
        new DiyAtlasCell("dir-arm-front", "正面手臂素材", 0, 120, 40, 60),
        new DiyAtlasCell("dir-arm-back", "背面手臂素材", 0, 540, 40, 60),
        new DiyAtlasCell("dir-leg-front", "正面裤腿素材", 0, 300, 40, 60),
        new DiyAtlasCell("dir-leg-back", "背面裤腿素材", 0, 720, 40, 60)
    };

    public static DiyAtlasCell Cell(string id) =>
        Cells.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("未知的官方图层区域。", nameof(id));

    public static string[] RequiredCells(string part)
    {
        return part switch
        {
            "hair" or "hats" or "bear" or "glas" or "mask" =>
                new[] { "preview-head", "dir-head-front", "dir-head-back" },
            "clot" or "coat" =>
                new[] { "preview-body", "dir-body-front", "dir-body-back", "dir-arm-front", "dir-arm-back" },
            "pant" => new[] { "preview-body", "dir-leg-front", "dir-leg-back" },
            "wing" => new[] { "preview-wing", "dir-body-front", "dir-body-back" },
            // Ordinary official suits do not require independent head graphics.
            // Advanced head-covering suits are validated separately when supported.
            "cset" => new[] { "preview-body",
                "dir-body-front", "dir-body-back", "dir-arm-front", "dir-arm-back", "dir-leg-front", "dir-leg-back" },
            _ => throw new ArgumentException("请选择官方部件类型。", nameof(part))
        };
    }

    public static DiyAtlasCheck Inspect(string pngPath, string part)
    {
        using var image = LoadSource(pngPath);
        var missing = new List<string>();
        if (image.Width == 160 && image.Height == 60)
        {
            if (!IsHead(part)) return new DiyAtlasCheck(false, new[] { "160×60 仅可用于头部部件" }, false, false);
            for (int index = 0; index < 4; index++)
                if (!HasPixels(image, new SKRectI(index * 40, 0, (index + 1) * 40, 60)))
                    missing.Add(new[] { "小人背面（镜像）", "小人正面", "小人正面（镜像）", "小人背面" }[index]);
            return new DiyAtlasCheck(missing.Count == 0, missing, true, missing.Count < 4 || HasAnyArt(image));
        }
        if (image.Width != 700 || image.Height is < 780 or > 1024)
            return new DiyAtlasCheck(false, new[] { $"标准图集 700×840（当前 {image.Width}×{image.Height}）" }, false, false);
        foreach (var id in RequiredCells(part))
        {
            var cell = Cell(id);
            if (!HasPixels(image, new SKRectI(cell.X, cell.Y, cell.X + cell.Width, cell.Y + cell.Height)))
                missing.Add(cell.Label);
        }
        return new DiyAtlasCheck(missing.Count == 0, missing, true, missing.Count < RequiredCells(part).Length || HasAnyArt(image));
    }

    private static bool HasAnyArt(SKBitmap image)
    {
        foreach (var pixel in image.Pixels)
            if (pixel.Alpha > 0) return true;
        return false;
    }

    private static bool IsHead(string part) => part is "hair" or "hats" or "bear" or "glas" or "mask";

    private static bool HasPixels(SKBitmap image, SKRectI rect)
    {
        int count = 0;
        for (int y = rect.Top; y < rect.Bottom; y++)
            for (int x = rect.Left; x < rect.Right; x++)
                if (image.GetPixel(x, y).Alpha > 12 && ++count >= 4) return true;
        return false;
    }

    private static SKBitmap LoadSource(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > 16L * 1024 * 1024)
            throw new InvalidDataException("图片不存在或文件超过 16 MB。");
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException("无法识别图片，请选择 PNG/JPEG/WebP。");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || info.Width > 8192 || info.Height > 8192 ||
            (long)info.Width * info.Height > 16_000_000)
            throw new InvalidDataException("图片像素尺寸超过限制。");
        return SKBitmap.Decode(path) ?? throw new InvalidDataException("图片无法解码。");
    }

    // Overlay one uploaded image on one explicitly selected H5 cell.
    // Center and fit; no cropping, no invented directions, no substitution for missing cells.
    public static void Place(string inputPath, string? existingAtlas, string outputPng, string cellId, bool clearWhite)
    {
        var cell = Cell(cellId);
        using var input = LoadSource(inputPath);
        using var baseImage = existingAtlas != null && File.Exists(existingAtlas) ? LoadSource(existingAtlas) :
            new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (baseImage.Width != 700 || baseImage.Height != 840)
            throw new InvalidDataException("工作草稿必须为 700×840；请新建草稿或重新选择。");
        using var output = baseImage.Copy();
        if (existingAtlas == null || !File.Exists(existingAtlas)) output.Erase(SKColors.Transparent);
        using var overlay = input.Copy();
        if (clearWhite)
        {
            for (int y = 0; y < overlay.Height; y++)
                for (int x = 0; x < overlay.Width; x++)
                {
                    var color = overlay.GetPixel(x, y);
                    if (color.Red >= 248 && color.Green >= 248 && color.Blue >= 248)
                        overlay.SetPixel(x, y, SKColors.Transparent);
                }
        }
        double scale = Math.Min((double)cell.Width / overlay.Width, (double)cell.Height / overlay.Height);
        double w = Math.Min(cell.Width, overlay.Width * scale);
        double h = Math.Min(cell.Height, overlay.Height * scale);
        float left = cell.X + (cell.Width - (float)w) / 2;
        float top = cell.Y + (cell.Height - (float)h) / 2;
        using var canvas = new SKCanvas(output);
        canvas.Save();
        canvas.ClipRect(new SKRect(cell.X, cell.Y, cell.X + cell.Width, cell.Y + cell.Height));
#pragma warning disable CS0618
        using var paint = new SKPaint { IsAntialias = false, FilterQuality = SKFilterQuality.None };
#pragma warning restore CS0618
        canvas.DrawBitmap(overlay, new SKRect(left, top, left + (float)w, top + (float)h), paint);
        canvas.Restore();
        canvas.Flush();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPng))!);
        using var image = SKImage.FromBitmap(output);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(outputPng);
        png.SaveTo(file);
    }

    public static void CreateEmpty(string path)
    {
        using var bitmap = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
