using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal static class LegacyPicaLayerExporter
{
    private static SKBitmap ReadSnapshot(string path, int width, int height)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length != checked(width * height * 4)) throw new InvalidDataException("实时图层尺寸错误");
        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        return bitmap;
    }
    internal static void RestoreOriginalSmallDirections(string manifestPath, string previewFolder)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        if (!document.RootElement.TryGetProperty("originalCompactDirectionsPng", out var encoded)) return;
        using var original = SKBitmap.Decode(Convert.FromBase64String(encoded.GetString()!))
            ?? throw new InvalidDataException("小人物四方向原图损坏。");
        if (original.Width != 160 || original.Height != 60) throw new InvalidDataException("小人物四方向原图尺寸错误。");
        // Front/back remain editable template layers. The two other native directions
        // must not be replaced with mirrors of different source cells.
        foreach (var pair in new[] { (Direction: 1, Cell: 0), (Direction: 5, Cell: 2) }) {
            using var cell = new SKBitmap(40, 60);
            for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) cell.SetPixel(x, y, original.GetPixel(pair.Cell * 40 + x, y));
            using var image = SKImage.FromBitmap(cell); using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(previewFolder, "dir" + pair.Direction + "_head.png"), png.ToArray());
        }
    }

    public static void Export(string source, string manifestPath, string destination, string libreSprite, string? snapshotDirectory = null, int frameIndex = 0, bool previewPose = false)
    {
        if (frameIndex < 0) throw new ArgumentOutOfRangeException(nameof(frameIndex));
        if (snapshotDirectory != null && File.Exists(Path.Combine(snapshotDirectory, "frame.txt")))
            frameIndex = int.Parse(File.ReadAllText(Path.Combine(snapshotDirectory, "frame.txt")), System.Globalization.CultureInfo.InvariantCulture);
        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var data = document.RootElement;
        JsonElement pose = default;
        if (data.TryGetProperty("poseFrames", out var poseFrames))
            pose = poseFrames.EnumerateArray().FirstOrDefault(x => x.GetProperty("frame").GetInt32() == frameIndex);
        var regions = pose.ValueKind == JsonValueKind.Object ? pose.GetProperty("regions") : data.GetProperty("regions");
        int width = data.GetProperty("canvas").GetProperty("width").GetInt32();
        int height = data.GetProperty("canvas").GetProperty("height").GetInt32();
        string layoutName = data.TryGetProperty("layout", out var layout) ? layout.GetString() ?? "" : "";
        bool compact = layoutName is "compact-hair" or "compact-parts" or "compact-reference";
        if (layoutName == "compact-reference")
            throw new NotSupportedException("当前部位的 240×250 专用模板尚未建立完整的官方图集映射，不能直接导出为官方素材。请使用“导入官方素材”测试原始 ZIP，或等待该部位图层转换支持。");
        if (!compact && (width != 700 || height != 840))
            throw new InvalidDataException("模板尺寸必须为 700×840。");
        if (compact && ((width != 240 && width != 320) || height != 250))
            throw new InvalidDataException("三人物发型模板尺寸必须为 240×250（兼容旧版 320×250）。");
        var names = data.GetProperty("layers").EnumerateArray()
            .Where(x => x.GetProperty("export").GetBoolean())
            .Select(x => x.GetProperty("name").GetString()!)
            .ToArray();
        if (names.Length == 0) throw new InvalidDataException("模板没有有效绘制层。");

        string temporary = Path.Combine(Path.GetTempPath(), "yeguo-layers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            using var surface = SKSurface.Create(new SKImageInfo(compact ? 700 : width, compact ? 840 : height, SKColorType.Bgra8888, SKAlphaType.Premul))
                ?? throw new InvalidOperationException("无法创建图层合成画布。");
            surface.Canvas.Clear(SKColors.Transparent);
            JsonElement basePng = default;
            if (data.TryGetProperty("baseAtlasFramesPng", out var originalFrames) && originalFrames.GetArrayLength() > 0)
                basePng = originalFrames[pose.ValueKind == JsonValueKind.Object ? 0 : Math.Min(frameIndex, originalFrames.GetArrayLength() - 1)];
            else if (data.TryGetProperty("baseAtlasPng", out var singleBase)) basePng = singleBase;
            if (basePng.ValueKind == JsonValueKind.String) {
                using var originalAtlas = SKBitmap.Decode(Convert.FromBase64String(basePng.GetString() ?? ""))
                    ?? throw new InvalidDataException("导入工程的原始图集损坏。");
                if (originalAtlas.Width != 700 || originalAtlas.Height != 840)
                    throw new InvalidDataException("导入工程原始图集尺寸不正确。");
                surface.Canvas.DrawBitmap(originalAtlas, 0, 0);
                using var clear = new SKPaint { BlendMode = SKBlendMode.Clear, IsAntialias = false };
                foreach (var region in regions.EnumerateArray()) {
                    var src = region.GetProperty("source").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    var dst = region.GetProperty("target").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    surface.Canvas.DrawRect(new SKRect(dst[0], dst[1], dst[0] + src[2], dst[1] + src[3]), clear);
                }
            }

            foreach (var (name, index) in names.Select((name, index) => (name, index)))
            {
                string layerPath = Path.Combine(temporary, index.ToString() + ".png");
                if (snapshotDirectory == null)
                {
                var start = new ProcessStartInfo(libreSprite)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                foreach (var arg in new[] { "-b", "--frame-range", $"{frameIndex},{frameIndex}", "--layer", name, "--sheet", layerPath, source })
                    start.ArgumentList.Add(arg);
                using var process = Process.Start(start) ?? throw new InvalidOperationException("LibreSprite 无法启动。");
                // Read both pipes asynchronously to avoid deadlocks.
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(30000))
                {
                    process.Kill(entireProcessTree: true);
                    throw new TimeoutException("图层导出超时：" + name);
                }
                System.Threading.Tasks.Task.WaitAll(stdout, stderr);
                if (process.ExitCode != 0 || !File.Exists(layerPath))
                    throw new InvalidDataException("图层导出失败：" + name + " " + stderr.Result);
                }
                using var image = snapshotDirectory == null ? SKBitmap.Decode(layerPath) : ReadSnapshot(Path.Combine(snapshotDirectory, index + ".bgra"), width, height);
                if (image == null) throw new InvalidDataException("无法读取绘制图层：" + name);
                if (image.Width != width || image.Height != height)
                    throw new InvalidDataException("导出图层尺寸不正确：" + name);
                using var paint = new SKPaint { IsAntialias = false };
                if (compact)
                {
                    foreach (var region in regions.EnumerateArray()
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
                }
                else surface.Canvas.DrawBitmap(image, 0, 0, paint);
            }
            using var snapshot = surface.Snapshot();
            using var finalAtlas = SKBitmap.FromImage(snapshot)
                ?? throw new InvalidOperationException("无法创建动作展开图集。");
            // Only explicit compact authoring templates use geometric pose expansion.
            // Original H5 ZIPs and imported atlas images are not modified.
            if (compact && data.TryGetProperty("motionExpansion", out var expansion) &&
                expansion.GetString() == "auto-reference-poses-v1")
                ActionPoseExpander.Expand(finalAtlas, data.GetProperty("part").GetString() ?? "");
            if (previewPose && pose.ValueKind == JsonValueKind.Object) {
                var canonical = data.GetProperty("regions").EnumerateArray().ToArray();
                foreach (var region in regions.EnumerateArray()) {
                    var normal = canonical.First(x => x.GetProperty("name").GetString() == region.GetProperty("name").GetString());
                    var dst = normal.GetProperty("target").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    var src = region.GetProperty("target").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    if (dst.SequenceEqual(src)) continue;
                    for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) finalAtlas.SetPixel(dst[0] + x, dst[1] + y, finalAtlas.GetPixel(src[0] + x, src[1] + y));
                }
            }
            using var finished = SKImage.FromBitmap(finalAtlas);
            using var encoded = finished.Encode(SKEncodedImageFormat.Png, 100);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var output = File.Create(destination);
            encoded.SaveTo(output);
        }
        finally
        {
            try { Directory.Delete(temporary, true); } catch (IOException) { }
        }
    }
}