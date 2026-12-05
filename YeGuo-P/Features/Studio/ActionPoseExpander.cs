using System;
using System.IO;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

/// <summary>
/// Expand a user-painted neutral pose into the small-actor action atlas cells.
/// The reference comes from the native H5 actor8 image; this is a geometric
/// approximation, NOT a reproduction of an artist-authored official pose.
/// Fully authored official ZIPs bypass this method.
/// </summary>
internal static class ActionPoseExpander
{
    private const int CellWidth = 40;
    private const int CellHeight = 60;

    public static int Expand(SKBitmap atlas, string part, string? referencePath = null)
    {
        if (atlas.Width != 700 || atlas.Height != 840)
            throw new InvalidDataException("动作展开需要 700×840 H5 图集。");
        if (part is not ("cset" or "clot" or "coat" or "pant")) return 0;

        string path = referencePath ?? Path.Combine(AppContext.BaseDirectory,
            "Assets", "ActionPoseReference", "actor8_atlas.png");
        if (!File.Exists(path))
            path = Path.Combine(Directory.GetCurrentDirectory(),
                "Assets", "ActionPoseReference", "actor8_atlas.png");
        using var actor = SKBitmap.Decode(path) ??
            throw new InvalidDataException("缺少官方角色动作姿态参考图：" + path);
        if (actor.Width != 700 || actor.Height != 840)
            throw new InvalidDataException("动作参考图尺寸错误。");

        int count = 0;
        if (part is "cset" or "clot" or "coat")
        {
            count += FillStrip(atlas, actor, sourceRow: 2, targetRow: 2, numberOfFrames: 15);
            count += FillStrip(atlas, actor, sourceRow: 2, targetRow: 3, numberOfFrames: 9, includeFirst: true);
            count += FillStrip(atlas, actor, sourceRow: 9, targetRow: 9, numberOfFrames: 15);
            count += FillStrip(atlas, actor, sourceRow: 9, targetRow: 10, numberOfFrames: 9, includeFirst: true);
        }
        if ((part is "cset" or "pant") ||
            ((part is "clot" or "coat") && HasPaint(atlas, 0, 5 * CellHeight)))
        {
            count += FillStrip(atlas, actor, sourceRow: 5, targetRow: 5, numberOfFrames: 12);
        }
        if ((part is "cset" or "pant") ||
            ((part is "clot" or "coat") && HasPaint(atlas, 0, 12 * CellHeight)))
        {
            count += FillStrip(atlas, actor, sourceRow: 12, targetRow: 12, numberOfFrames: 12);
        }
        return count;
    }

    private static int FillStrip(SKBitmap destination, SKBitmap actor,
        int sourceRow, int targetRow, int numberOfFrames, bool includeFirst = false)
    {
        int sy = sourceRow * CellHeight;
        int dy = targetRow * CellHeight;
        var baseline = VisibleBounds(actor, 0, sy);
        if (baseline == null || !HasPaint(destination, 0, sy))
            return 0;

        var srcRect = baseline.Value;
        using var painted = new SKBitmap(CellWidth, CellHeight);
        for (int y = 0; y < CellHeight; y++)
        for (int x = 0; x < CellWidth; x++)
            painted.SetPixel(x, y, destination.GetPixel(x, sy + y));

        int generated = 0;
        for (int frame = includeFirst ? 0 : 1; frame < numberOfFrames; frame++)
        {
            int tx = frame * CellWidth;
            if (HasPaint(destination, tx, dy)) continue; // Never overwrite hand-authored cells.
            var reference = VisibleBounds(actor, tx, dy);
            if (reference == null) continue;
            var target = reference.Value;

            // An inverse nearest-neighbor mapping preserves pixel-art edges.
            // This scales / translates the drawn region according to an actual
            // official actor pose's bounding silhouette. It does not invent
            // detail hidden by limbs or simulate fabric folds.
            int emitted = 0;
            for (int y = 0; y < CellHeight; y++)
            for (int x = 0; x < CellWidth; x++)
            {
                int ox = srcRect.Left + (int)Math.Floor(
                    (x - target.Left + 0.5) * srcRect.Width / target.Width);
                int oy = srcRect.Top + (int)Math.Floor(
                    (y - target.Top + 0.5) * srcRect.Height / target.Height);
                if (ox < 0 || ox >= CellWidth || oy < 0 || oy >= CellHeight) continue;
                var pixel = painted.GetPixel(ox, oy);
                if (pixel.Alpha == 0) continue;
                destination.SetPixel(tx + x, dy + y, pixel);
                emitted++;
            }
            if (emitted > 0) generated++;
        }
        return generated;
    }

    private static bool HasPaint(SKBitmap image, int startX, int startY)
    {
        for (int y = 0; y < CellHeight; y++)
        for (int x = 0; x < CellWidth; x++)
            if (image.GetPixel(startX + x, startY + y).Alpha > 0) return true;
        return false;
    }

    private static SKRectI? VisibleBounds(SKBitmap image, int startX, int startY)
    {
        int minX = CellWidth, minY = CellHeight, maxX = -1, maxY = -1;
        for (int y = 0; y < CellHeight; y++)
        for (int x = 0; x < CellWidth; x++)
        {
            if (image.GetPixel(startX + x, startY + y).Alpha == 0) continue;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
        if (maxX < minX || maxY < minY) return null;
        return new SKRectI(minX, minY, maxX + 1, maxY + 1);
    }
}
