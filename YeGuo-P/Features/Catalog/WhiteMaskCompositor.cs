using SkiaSharp;

namespace YeGuo.UI.Prototype;

// Apply a layer's explicit opaque-white cutout marker without erasing white
// pixels elsewhere in the outfit. The transparent cutout affects lower layers
// but does not prevent subsequent layers from covering the same area.
internal static class WhiteMaskCompositor
{
    internal static bool IsCutout(SKColor pixel) => pixel == SKColors.White;

    internal static bool UsesBodyMask(string part, bool useMask) =>
        useMask && part is "clot" or "coat" or "cset";

    internal static void Draw(SKCanvas canvas, SKBitmap bitmap, SKRect destination, SKPaint paint, bool whiteMask)
    {
        var source = new SKRect(0, 0, bitmap.Width, bitmap.Height);
        canvas.DrawBitmap(bitmap, source, destination, paint);
        if (!whiteMask) return;

        var pixels = bitmap.Pixels;
        bool hasMask = false;
        for (int i = 0; i < pixels.Length; i++)
        {
            bool cutout = IsCutout(pixels[i]);
            hasMask |= cutout;
            pixels[i] = cutout ? SKColors.White : SKColors.Transparent;
        }
        if (!hasMask) return;
        using var mask = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        mask.Pixels = pixels;
        using var erase = new SKPaint { IsAntialias = false, BlendMode = SKBlendMode.DstOut };
#pragma warning disable CS0618
        erase.FilterQuality = SKFilterQuality.None;
#pragma warning restore CS0618
        canvas.DrawBitmap(mask, source, destination, erase);
    }
}
