using System;
using System.IO;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal static class CatalogThumbnailRenderer
{
    // Mirrors the original WPF catalog: head accessories receive a head-only
    // composite, all other items lose transparent padding before fitting.
    private static readonly string[] HeadParts = { "hair", "hats", "glas", "mask", "bear" };

    public static SKBitmap Build(string catalogPath, string part, int sex, string actorBasePath,
        int maxWidth = 80, int maxHeight = 80, bool useMask = false)
    {
        using var original = DecodeAsset(catalogPath) ?? throw new InvalidDataException("Missing costume PNG");
        using var composite = IsHead(part)
            ? TryCompositeHead(original, catalogPath, part, sex, actorBasePath)
            : null;
        using var masked = WhiteMaskCompositor.UsesBodyMask(part, useMask)
            ? MaskBodyThumbnail(original)
            : null;
        using var trimmed = TrimTransparent(composite ?? masked ?? original);
        return Fit(trimmed, maxWidth, maxHeight);
    }

    private static SKBitmap MaskBodyThumbnail(SKBitmap original)
    {
        var result = new SKBitmap(original.Width, original.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        result.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(result);
        using var paint = new SKPaint { IsAntialias = false };
        WhiteMaskCompositor.Draw(canvas, original, new SKRect(0, 0, original.Width, original.Height), paint, true);
        canvas.Flush();
        return result;
    }

    private static bool IsHead(string part) => Array.Exists(HeadParts,
        item => string.Equals(item, part, StringComparison.OrdinalIgnoreCase));

    private static string? ResolveSibling(string assetPath, string fileName)
    {
        if (ResourcePaths.TryParseCostumeAssetUri(assetPath, out var code, out _))
            return ResourcePaths.CostumeAssetUri(code, fileName);
        string? directory = Path.GetDirectoryName(assetPath);
        return directory == null ? null : Path.Combine(directory, fileName);
    }

    private static bool Exists(string? path) =>
        !string.IsNullOrWhiteSpace(path) && ResourcePaths.AssetExists(path);

    private static SKBitmap? DecodeAsset(string path)
    {
        try
        {
            using var stream = ResourcePaths.OpenAssetRead(path);
            return SKBitmap.Decode(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static SKBitmap? TryCompositeHead(SKBitmap catalog, string catalogPath, string part, int sex, string actorBasePath)
    {
        string? backFile = ResolveSibling(catalogPath, "head_back.png");
        string? bodyFile = ResolveSibling(catalogPath, "body.png");
        string? frontFile = ResolveSibling(catalogPath, "head_front.png");
        string? backDirectionFile = ResolveSibling(catalogPath, "dir7_head.png");
        string? frontDirectionFile = ResolveSibling(catalogPath, "dir3_head.png");
        bool hasBack = Exists(backFile) || Exists(backDirectionFile);
        bool hasFront = Exists(frontFile) || Exists(frontDirectionFile);
        bool hasLayers = hasBack || Exists(bodyFile) || hasFront;
        var prefix = sex == 1 ? "m" : "f";
        string headPath = Path.Combine(actorBasePath, "model_" + prefix + "head.png");
        string facePath = Path.Combine(actorBasePath, "face_default_" + prefix + ".png");
        if (!Exists(headPath)) return null;

        string? staticFrame = null;
        if (ResourcePaths.TryParseCostumeAssetUri(catalogPath, out var costumeCode, out _))
        {
            string? assetsRoot = Directory.GetParent(actorBasePath)?.FullName;
            if (assetsRoot != null)
            {
                string dynamicCandidate = Path.Combine(assetsRoot, "Dynamic", costumeCode, "00.png");
                if (Exists(dynamicCandidate)) staticFrame = dynamicCandidate;
            }
        }
        staticFrame ??= ResolveSibling(catalogPath, "00.png");
        bool hasStaticFrame = Exists(staticFrame);
        bool usableCatalog = catalog.Width == 100 && catalog.Height == 150;
        bool hasDirectionalFrame = Exists(frontDirectionFile);
        if (!hasLayers && !hasStaticFrame && !usableCatalog && !hasDirectionalFrame) return null;
        bool eyeAccessory = part.Equals("glas", StringComparison.OrdinalIgnoreCase);
        string? animatedPortrait = ResolveSibling(catalogPath, "00.png");
        using var full = new SKBitmap(100, 150, SKColorType.Bgra8888, SKAlphaType.Premul);
        full.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(full))
        {
            if (part.Equals("hair", StringComparison.OrdinalIgnoreCase))
                DrawLayer(canvas, Exists(backFile) ? backFile : backDirectionFile);
            DrawLayer(canvas, headPath);
            DrawLayer(canvas, facePath);
            if (Exists(animatedPortrait))
            {
                DrawLayer(canvas, animatedPortrait);
            }
            else if (hasLayers && !eyeAccessory)
            {
                DrawLayer(canvas, bodyFile);
                DrawLayer(canvas, Exists(frontFile) ? frontFile : frontDirectionFile);
            }
            else if (eyeAccessory && Exists(frontFile))
            {
                DrawLayer(canvas, frontFile);
            }
            else if (hasStaticFrame)
            {
                DrawLayer(canvas, staticFrame);
            }
            else if (usableCatalog)
            {
                DrawLayer(canvas, catalogPath);
            }
            else if (hasDirectionalFrame)
            {
                DrawLayer(canvas, frontDirectionFile);
            }
            canvas.Flush();
        }

        var cropped = new SKBitmap(68, 68, SKColorType.Bgra8888, SKAlphaType.Premul);
        cropped.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(cropped))
        {
            canvas.DrawBitmap(full, new SKRect(16, 0, 84, 68), new SKRect(0, 0, 68, 68));
            canvas.Flush();
        }
        return cropped;
    }

    private static void DrawLayer(SKCanvas canvas, string? path)
    {
        if (!Exists(path)) return;
        using var bitmap = DecodeAsset(path!);
        if (bitmap == null) return;
        if (bitmap.Width == 100 && bitmap.Height == 150)
        {
            canvas.DrawBitmap(bitmap, 0, 0);
            return;
        }
        if (bitmap.Width == 40 && bitmap.Height == 60)
        {
#pragma warning disable CS0618
            using var paint = new SKPaint { IsAntialias = false, FilterQuality = SKFilterQuality.None };
#pragma warning restore CS0618
            canvas.DrawBitmap(bitmap, new SKRect(0, 0, 40, 60), new SKRect(0, 0, 100, 150), paint);
        }
    }
    private static SKRectI? VisibleBounds(SKBitmap bitmap, byte threshold)
    {
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            if (bitmap.GetPixel(x, y).Alpha <= threshold) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        return right < left ? null : new SKRectI(left, top, right + 1, bottom + 1);
    }

    private static SKBitmap TrimTransparent(SKBitmap input)
    {
        var bounds = VisibleBounds(input, 8);
        if (!bounds.HasValue) return input.Copy();
        var box = bounds.Value;
        int margin = Math.Max(2, Math.Min(7, Math.Min(box.Width - 1, box.Height - 1) / 8));
        int l = Math.Max(0, box.Left - margin), t = Math.Max(0, box.Top - margin);
        int r = Math.Min(input.Width, box.Right + margin), b = Math.Min(input.Height, box.Bottom + margin);
        var result = new SKBitmap(r - l, b - t, SKColorType.Bgra8888, SKAlphaType.Premul);
        result.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(result);
        canvas.DrawBitmap(input, new SKRect(l, t, r, b), new SKRect(0, 0, r - l, b - t));
        canvas.Flush();
        return result;
    }

    private static SKBitmap Fit(SKBitmap source, int width, int height)
    {
        // Fit every visible sprite to the same optical envelope.
        // Integer floor division made 51px sprites stay at 1x while 50px
        // sprites jumped to 2x, producing inconsistent thumbnail sizes.
        float scale = Math.Min((float)width / source.Width, (float)height / source.Height);
        scale = Math.Min(scale, 3f);
        float w = source.Width * scale, h = source.Height * scale;
        var result = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        result.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(result);
        #pragma warning disable CS0618 // nearest-neighbor pixels on existing SkiaSharp draw overload
        using var paint = new SKPaint { IsAntialias = false, FilterQuality = SKFilterQuality.None };
#pragma warning restore CS0618
        canvas.DrawBitmap(source, new SKRect(0, 0, source.Width, source.Height),
            new SKRect((width - w) / 2f, (height - h) / 2f, (width + w) / 2f, (height + h) / 2f),
            paint);
        canvas.Flush();
        return result;
    }
}
