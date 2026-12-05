#pragma warning disable CS0618
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal sealed class PackageProcessResult
{
    public bool Success { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Part { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string OutputFolder { get; set; } = string.Empty;
}

internal static class CostumePackageProcessor
{
    private static readonly HashSet<string> HeadParts = new(StringComparer.OrdinalIgnoreCase)
        { "hair", "hats", "bear", "glas", "mask" };

    public static void ExtractAnimationFrame(string atlasPath, string part, string destination)
    {
        using var source = LoadBitmap(atlasPath);
        if (source.Width < 700 || source.Height < 450)
            throw new InvalidDataException("动画帧必须来自标准 700px 宽 H5 图集。");
        bool head = HeadParts.Contains(part);
        using var frame = Crop(source, 600, head ? 0 : 300, 100, 150);
        SavePng(frame, destination);
    }
    public static PackageProcessResult ProcessLooseImage(string imagePath, string code, string part, string outputFolder, bool useMask = false)
    {
        try
        {
            Directory.CreateDirectory(outputFolder);
            using var source = LoadBitmap(imagePath);
            ProcessImageOutputs(source, part, outputFolder, useMask);
            string ext = Path.GetExtension(imagePath);
            File.Copy(imagePath, Path.Combine(outputFolder, "source" + ext), true);
            File.WriteAllText(Path.Combine(outputFolder, "preview_schema.txt"), "2");
            File.WriteAllText(Path.Combine(outputFolder, "done.json"),
                System.Text.Json.JsonSerializer.Serialize(new { processor = "avalonia-skia-v1", code, source = "player-image" }));
            return new PackageProcessResult { Success = true, Code = code, Part = part, OutputFolder = outputFolder,
                Message = "已处理玩家图片 " + Path.GetFileName(imagePath) };
        }
        catch (Exception ex) { return Fail(code, part, outputFolder, ex.Message); }
    }

    public static PackageProcessResult ProcessOfficialZip(string zipPath, string code, string part, string outputFolder, bool useMask = false, string? sourceSymbolCode = null)
    {
        try
        {
            Directory.CreateDirectory(outputFolder);
            if (new FileInfo(zipPath).Length > 128L * 1024 * 1024)
                return Fail(code, part, outputFolder, "ZIP 超过 128 MiB 限制");
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > 2048 || archive.Entries.Any(entry => entry.Length > 64L * 1024 * 1024))
                    return Fail(code, part, outputFolder, "ZIP 条目数量或解压大小超限");
                var dataEntry = archive.GetEntry("data.json");
                if (dataEntry == null) return Fail(code, part, outputFolder, "ZIP 中没有 data.json");
                JObject data;
                using (var reader = new StreamReader(dataEntry.Open())) data = JObject.Parse(reader.ReadToEnd());
                var symbols = data["symbols"] as JArray;
                if (symbols == null) return Fail(code, part, outputFolder, "data.json 中没有 symbols");
                var symbol = symbols.OfType<JObject>().FirstOrDefault(item => (string?)item["className"] == (sourceSymbolCode ?? code) && item["path"] != null)
                    ?? symbols.OfType<JObject>().FirstOrDefault(item => item["path"] != null);
                if (symbol == null) return Fail(code, part, outputFolder, "没有可用图片 symbol");
                string imagePath = (string?)symbol["path"] ?? string.Empty;
                var imageEntry = archive.GetEntry(imagePath);
                if (imageEntry == null) return Fail(code, part, outputFolder, "找不到 " + imagePath);
                using var source = LoadBitmap(imageEntry);
                SKBitmap? alpha = null;
                SKBitmap? combined = null;
                try
                {
                    string alphaPath = (string?)symbol["alpha"] ?? string.Empty;
                    SKBitmap outputSource = source;
                    if (!string.IsNullOrWhiteSpace(alphaPath) && archive.GetEntry(alphaPath) is { } alphaEntry)
                    {
                        alpha = LoadBitmap(alphaEntry);
                        combined = ApplyAlpha(source, alpha);
                        outputSource = combined;
                    }
                    ProcessImageOutputs(outputSource, part, outputFolder, useMask);
                    // The native 160x60 sprite contains four *directional* frames, not full-size
                    // static preview frames. H5 eye accessories can also provide a distinct
                    // 400x150 animation atlas with four correctly positioned 100x150 poses.
                    // Use that native full-size art for the main preview and catalog instead
                    // of scaling the 40x60 sprite (which puts the eyes below the face).
                    if (part == "glas" && outputSource.Width == 160 && outputSource.Height == 60)
                    {
                        var animated = symbols.OfType<JObject>().FirstOrDefault(item =>
                            string.Equals((string?)item["className"],
                                (sourceSymbolCode ?? code) + "_Animate", StringComparison.OrdinalIgnoreCase)
                            && item["path"] != null);
                        if (animated != null)
                        {
                            var animEntry = archive.GetEntry((string)animated["path"]!);
                            if (animEntry != null)
                            {
                                using var animSource = LoadBitmap(animEntry);
                                if (animSource.Width >= 100 && animSource.Height == 150 &&
                                    animSource.Width % 100 == 0)
                                {
                                    int eyeFrameCount = Math.Min(4, animSource.Width / 100);
                                    for (int eyeFrame = 0; eyeFrame < eyeFrameCount; eyeFrame++)
                                    {
                                        using var frameImage = Crop(animSource, eyeFrame * 100, 0, 100, 150);
                                        SavePng(frameImage, Path.Combine(outputFolder,
                                            $"head_front_eye_{eyeFrame}.png"));
                                    }
                                    using var firstFrame = Crop(animSource, 0, 0, 100, 150);
                                    SavePng(firstFrame, Path.Combine(outputFolder, "catalog.png"));
                                    SavePng(firstFrame, Path.Combine(outputFolder, "head_front.png"));
                                    // Back-facing character should not show front-facing eyes.
                                    using var emptyBack = new SKBitmap(100, 150,
                                        SKColorType.Bgra8888, SKAlphaType.Premul);
                                    emptyBack.Erase(SKColors.Transparent);
                                    SavePng(emptyBack, Path.Combine(outputFolder, "head_back.png"));
                                }
                            }
                        }
                    }
                }
                finally { combined?.Dispose(); alpha?.Dispose(); }
            }
            string savedZip = Path.Combine(outputFolder, "asset.zip");
            if (!string.Equals(Path.GetFullPath(zipPath), Path.GetFullPath(savedZip), StringComparison.OrdinalIgnoreCase))
                File.Copy(zipPath, savedZip, true);
            File.WriteAllText(Path.Combine(outputFolder, "preview_schema.txt"), "2");
            File.WriteAllText(Path.Combine(outputFolder, "done.json"),
                System.Text.Json.JsonSerializer.Serialize(new { processor = "avalonia-skia-v1", code }));
            return new PackageProcessResult { Success = true, Code = code, Part = part, OutputFolder = outputFolder, Message = "已解析 " + code };
        }
        catch (Exception ex) { return Fail(code, part, outputFolder, ex.Message); }
    }

    private static void ProcessImageOutputs(SKBitmap source, string part, string folder, bool useMask)
    {
        if (source.Width >= 700 && source.Height >= 780) CreateStandardOutputs(source, part, folder, useMask);
        else if (source.Height >= 60 && source.Width >= 40 && HeadParts.Contains(part)) CreateSmallHeadOutputs(source, folder, useMask);
        else { using var scaled = ScaleToFit(source, 160, 160); SavePng(scaled, Path.Combine(folder, "catalog.png")); }
    }
    private static void CreateStandardOutputs(SKBitmap source, string part, string folder, bool useMask)
    {
        bool head = HeadParts.Contains(part);
        using (var catalog = Crop(source, 600, head ? 0 : 300, 100, 150))
            SavePng(catalog, Path.Combine(folder, "catalog.png"));
        using var headFront = Crop(source, 600, 0, 100, 150);
        using var headBack = Crop(source, 600, 150, 100, 150);
        using var body = Crop(source, 600, 300, 100, 150);
        using var wingMask = Crop(source, 600, 450, 100, 150);
        SavePng(headFront, Path.Combine(folder, "head_front.png"));
        SavePng(headBack, Path.Combine(folder, "head_back.png"));
        SavePng(body, Path.Combine(folder, "body.png"));
        SavePng(wingMask, Path.Combine(folder, "wing_mask.png"));
        if (useMask)
        {
            using var maskedFront = WhiteToTransparent(headFront);
            using var maskedBack = WhiteToTransparent(headBack);
            SavePng(maskedFront, Path.Combine(folder, "head_front_masked.png"));
            SavePng(maskedBack, Path.Combine(folder, "head_back_masked.png"));
        }
        // Preserve all native H5 action poses. The traditional dir1/3/5/7
        // preview files below are only neutral poses and cannot represent
        // the complete arm/leg action atlas.
        if (part is "clot" or "coat" or "cset")
        {
            SavePoseStrip(source, folder, "pose_front_arm_primary.png", 120, 15);
            SavePoseStrip(source, folder, "pose_front_arm_secondary.png", 180, 9);
            SavePoseStrip(source, folder, "pose_back_arm_primary.png", 540, 15);
            SavePoseStrip(source, folder, "pose_back_arm_secondary.png", 600, 9);
        }
        if (part is "pant" or "cset")
        {
            SavePoseStrip(source, folder, "pose_front_leg.png", 300, 12);
            SavePoseStrip(source, folder, "pose_back_leg.png", 720, 12);
        }
        foreach (int direction in new[] { 1, 3, 5, 7 })
        {
            if (head || part == "cset")
            {
                using var layer = DirectionCrop(source, 0, 420, direction);
                if (useMask) { using var masked = WhiteToTransparent(layer); SavePng(masked, Path.Combine(folder, "dir" + direction + "_head.png")); }
                else SavePng(layer, Path.Combine(folder, "dir" + direction + "_head.png"));
            }
            if (part == "clot" || part == "coat" || part == "cset")
            {
                using var bodyLayer = DirectionCrop(source, 60, 480, direction);
                using var armLayer = DirectionCrop(source, 120, 540, direction);
                SavePng(bodyLayer, Path.Combine(folder, "dir" + direction + "_body.png"));
                SavePng(armLayer, Path.Combine(folder, "dir" + direction + "_arm.png"));
            }
            if (part == "pant" || part == "cset")
            {
                using var legLayer = DirectionCrop(source, 300, 720, direction);
                SavePng(legLayer, Path.Combine(folder, "dir" + direction + "_leg.png"));
            }
            if (part == "wing")
            {
                using var wingLayer = DirectionCrop(source, 60, 480, direction);
                SavePng(wingLayer, Path.Combine(folder, "dir" + direction + "_wing.png"));
            }
        }
    }

    private static void SavePoseStrip(SKBitmap atlas, string folder, string file, int rowY, int frames)
    {
        using var pixels = Crop(atlas, 0, rowY, frames * 40, 60);
        SavePng(pixels, Path.Combine(folder, file));
    }

    private static void CreateSmallHeadOutputs(SKBitmap source, string folder, bool useMask)
    {
        // Compact H5 head symbols store directions 1,3,5,7 as horizontal 40x60 cells.
        // Directional previews use native cells; the main preview and catalog compositor
        // require 100x150 coordinate-space layers. Use front (3) for catalog/front and back (7) for back.
        if (source.Width == 160 && source.Height == 60)
        {
            int[] directions = { 1, 3, 5, 7 };
            for (int i = 0; i < directions.Length; i++)
            {
                using var cell = Crop(source, i * 40, 0, 40, 60);
                using var layer = useMask ? WhiteToTransparent(cell) : cell.Copy();
                SavePng(layer, Path.Combine(folder, "dir" + directions[i] + "_head.png"));
            }

            using var frontCell = Crop(source, 40, 0, 40, 60);
            using var backCell = Crop(source, 120, 0, 40, 60);
            using var front = useMask ? WhiteToTransparent(frontCell) : frontCell.Copy();
            using var back = useMask ? WhiteToTransparent(backCell) : backCell.Copy();
            using var frontFull = ScaleToSizeNearest(front, 100, 150);
            using var backFull = ScaleToSizeNearest(back, 100, 150);
            SavePng(frontFull, Path.Combine(folder, "catalog.png"));
            SavePng(frontFull, Path.Combine(folder, "head_front.png"));
            SavePng(backFull, Path.Combine(folder, "head_back.png"));
            return;
        }

        using var firstFrame = Crop(source, 0, 0, 40, 60);
        using var processed = useMask ? WhiteToTransparent(firstFrame) : firstFrame.Copy();
        foreach (int direction in new[] { 1, 3, 5, 7 })
        {
            using var layer = direction == 1 || direction == 5 ? FlipHorizontal(processed) : processed.Copy();
            SavePng(layer, Path.Combine(folder, "dir" + direction + "_head.png"));
        }
        using var full = ScaleToSizeNearest(processed, 100, 150);
        SavePng(full, Path.Combine(folder, "catalog.png"));
        SavePng(full, Path.Combine(folder, "head_front.png"));
        SavePng(full, Path.Combine(folder, "head_back.png"));
    }

    private static SKBitmap ScaleToSizeNearest(SKBitmap source, int width, int height)
    {
        var result = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
#pragma warning disable CS0618
        using var paint = new SKPaint { IsAntialias = false, FilterQuality = SKFilterQuality.None };
#pragma warning restore CS0618
        canvas.DrawBitmap(source, new SKRect(0, 0, source.Width, source.Height),
            new SKRect(0, 0, width, height), paint);
        canvas.Flush();
        return result;
    }
    private static SKBitmap DirectionCrop(SKBitmap source, int frontY, int backY, int direction)
    {
        int y = direction == 3 || direction == 5 ? frontY : backY;
        using var crop = Crop(source, 0, y, 40, 60);
        return direction == 1 || direction == 5 ? FlipHorizontal(crop) : crop.Copy();
    }

    private static SKBitmap Crop(SKBitmap source, int x, int y, int width, int height)
    {
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || x + width > source.Width || y + height > source.Height)
            throw new InvalidDataException("图片尺寸不足，无法按 H5 图集规则裁切。");
        var result = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
#pragma warning disable CS0618
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
#pragma warning restore CS0618
        canvas.DrawBitmap(source, new SKRect(x, y, x + width, y + height), new SKRect(0, 0, width, height), paint);
        canvas.Flush();
        return result;
    }

    private static SKBitmap FlipHorizontal(SKBitmap source)
    {
        var result = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
#pragma warning disable CS0618
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
#pragma warning restore CS0618
        canvas.Translate(source.Width, 0);
        canvas.Scale(-1, 1);
        canvas.DrawBitmap(source, 0, 0, paint);
        canvas.Flush();
        return result;
    }
    private static SKBitmap LoadBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        return LoadBitmap(stream);
    }

    private static SKBitmap LoadBitmap(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        return LoadBitmap(memory);
    }

    private static SKBitmap LoadBitmap(Stream stream)
    {
        var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidDataException("无法解码图片。");
        if (bitmap.Width > 8192 || bitmap.Height > 8192 || (long)bitmap.Width * bitmap.Height > 16000000)
        {
            bitmap.Dispose();
            throw new InvalidDataException("图片尺寸过大，拒绝解码。");
        }
        return bitmap;
    }

    private static SKBitmap ApplyAlpha(SKBitmap color, SKBitmap alpha)
    {
        var result = color.Copy();
        int width = Math.Min(color.Width, alpha.Width);
        int height = Math.Min(color.Height, alpha.Height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                result.SetPixel(x, y, result.GetPixel(x, y).WithAlpha(alpha.GetPixel(x, y).Red));
        return result;
    }

    private static SKBitmap WhiteToTransparent(SKBitmap source)
    {
        var result = source.Copy();
        for (int y = 0; y < result.Height; y++)
            for (int x = 0; x < result.Width; x++)
            {
                var pixel = result.GetPixel(x, y);
                if (pixel.Red == 255 && pixel.Green == 255 && pixel.Blue == 255 && pixel.Alpha == 255)
                    result.SetPixel(x, y, pixel.WithAlpha(0));
            }
        return result;
    }

    private static SKBitmap ScaleToFit(SKBitmap source, int maxWidth, int maxHeight)
    {
        double scale = Math.Min((double)maxWidth / source.Width, (double)maxHeight / source.Height);
        int width = Math.Max(1, (int)Math.Round(source.Width * Math.Min(1, scale)));
        int height = Math.Max(1, (int)Math.Round(source.Height * Math.Min(1, scale)));
        var result = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
#pragma warning disable CS0618
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
#pragma warning restore CS0618
        canvas.DrawBitmap(source, new SKRect(0, 0, source.Width, source.Height), new SKRect(0, 0, width, height), paint);
        canvas.Flush();
        return result;
    }

    private static void SavePng(SKBitmap source, string path)
    {
        using var image = SKImage.FromBitmap(source);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        if (data == null) throw new IOException("PNG 编码失败。");
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static PackageProcessResult Fail(string code, string part, string folder, string message) =>
        new() { Success = false, Code = code, Part = part, OutputFolder = folder, Message = message };
}
