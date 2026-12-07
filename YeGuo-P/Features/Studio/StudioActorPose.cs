using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal sealed record StudioPoseSelection(string Component, int X, int FrontRow, int BackRow);

// Shared pixel coordinates for the editable reference and the dressed preview.
internal sealed class StudioActorPose : IDisposable
{
    private readonly SKBitmap atlas;
    private readonly Dictionary<(int Direction, string Part), SKBitmap> neutral = new();
    internal static string Asset(string relative)
    {
        string path = ResourceLocator.AssetPath(relative);
        return File.Exists(path) ? path :
            throw new FileNotFoundException("缺少人物动作底模：" + relative);
    }
    internal StudioActorPose()
    {
        atlas = SKBitmap.Decode(Asset(Path.Combine("ActionPoseReference", "actor8_atlas.png"))) ?? throw new InvalidDataException("人物动作图集损坏。");
        if (atlas.Width != 700 || atlas.Height != 840) throw new InvalidDataException("人物动作图集尺寸错误。");
        foreach (int direction in new[] { 3, 7 }) foreach (string part in new[] { "leg", "body", "head", "arm" })
            neutral[(direction, part)] = SKBitmap.Decode(Asset(Path.Combine("ActorDirections", $"dir{direction}_{part}.png"))) ?? throw new InvalidDataException("人物方向底模损坏。");
    }
    internal static StudioPoseSelection? Read(JsonElement metadata, int frame)
    {
        if (!metadata.TryGetProperty("poseFrames", out var poses)) return null;
        var pose = poses.EnumerateArray().FirstOrDefault(x => x.GetProperty("frame").GetInt32() == frame);
        if (pose.ValueKind != JsonValueKind.Object) return null;
        string label = pose.GetProperty("label").GetString() ?? "";
        bool arm = label.StartsWith("手臂", StringComparison.Ordinal);
        int front = arm ? label.StartsWith("手臂动作二", StringComparison.Ordinal) ? 180 : 120 : 300;
        var region = pose.GetProperty("regions").EnumerateArray().FirstOrDefault(x => x.GetProperty("target")[1].GetInt32() == front && x.GetProperty("source")[2].GetInt32() == 40);
        if (region.ValueKind != JsonValueKind.Object) throw new InvalidDataException("动作帧缺少人物姿态坐标。");
        return new(arm ? "arm" : "leg", region.GetProperty("target")[0].GetInt32(), front, front + 420);
    }
    internal SKBitmap Part(StudioPoseSelection pose, int direction)
    {
        int row = direction is 3 or 5 ? pose.FrontRow : pose.BackRow;
        var result = new SKBitmap(40, 60);
        for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) result.SetPixel(x, y, atlas.GetPixel(pose.X + (direction is 1 or 5 ? 39 - x : x), row + y));
        return result;
    }
    private SKBitmap Composite(int direction, int mask, StudioPoseSelection? pose)
    {
        var result = new SKBitmap(40, 60); using var canvas = new SKCanvas(result); canvas.Clear(SKColors.Transparent);
        string[] order = { "leg", "body", "head", "arm" };
        for (int i = 0; i < 4; i++) if ((mask & (1 << i)) != 0) {
            if (pose?.Component == order[i]) { using var part = Part(pose, direction); canvas.DrawBitmap(part, 0, 0); }
            else canvas.DrawBitmap(neutral[(direction, order[i])], 0, 0);
        }
        return result;
    }
    internal int ReferenceMask(SKBitmap original, int x, int y, int direction)
    {
        bool painted = false;
        for (int py = 0; py < 60; py++) for (int px = 0; px < 40; px++) if (original.GetPixel(x + px, y + py).Alpha != 0) painted = true;
        if (!painted) return 0;
        for (int mask = 1; mask < 16; mask++) {
            using var composed = Composite(direction, mask, null); bool same = true;
            for (int py = 0; py < 60 && same; py++) for (int px = 0; px < 40; px++) {
                var a = original.GetPixel(x + px, y + py); var b = composed.GetPixel(px, py);
                if (a != b && (a.Alpha != 0 || b.Alpha != 0)) { same = false; break; }
            }
            if (same) return mask;
        }
        throw new InvalidDataException("参考底模已改变或不匹配，未覆盖参考层。请保留原工程并使用标准模板。");
    }
    internal void ReplaceReference(SKBitmap original, int mask, int x, int y, int direction, StudioPoseSelection pose)
    {
        if (mask == 0) return;
        using var composed = Composite(direction, mask, pose);
        for (int py = 0; py < 60; py++) for (int px = 0; px < 40; px++) original.SetPixel(x + px, y + py, composed.GetPixel(px, py));
    }
    internal static SKBitmap DecodeCel(byte[] body)
    {
        if (BitConverter.ToUInt16(body, 7) != 2) throw new InvalidDataException("参考层需要独立RGBA画格。");
        int width = BitConverter.ToUInt16(body, 16), height = BitConverter.ToUInt16(body, 18);
        using var source = new MemoryStream(body, 20, body.Length - 20); using var z = new ZLibStream(source, CompressionMode.Decompress); using var raw = new MemoryStream(); z.CopyTo(raw); byte[] pixels = raw.ToArray();
        if (pixels.Length != width * height * 4) throw new InvalidDataException("参考画格像素长度错误。");
        var result = new SKBitmap(width, height);
        var colors = new SKColor[width * height];
        for (int i = 0, j = 0; i < colors.Length; i++, j += 4)
            colors[i] = new SKColor(pixels[j], pixels[j + 1], pixels[j + 2], pixels[j + 3]);
        result.Pixels = colors;
        return result;
    }
    internal static SKBitmap DecodeReferenceCanvas(byte[] body)
    {
        using var cropped = DecodeCel(body); int x = BitConverter.ToInt16(body, 2), y = BitConverter.ToInt16(body, 4);
        if (x < 0 || y < 0 || x + cropped.Width > 240 || y + cropped.Height > 250) throw new InvalidDataException("参考层超出模板。");
        var canvas = new SKBitmap(240, 250); using var draw = new SKCanvas(canvas); draw.Clear(SKColors.Transparent); draw.DrawBitmap(cropped, x, y); return canvas;
    }
    // Bulk Skia color transfer avoids a managed/native transition per pixel.
    internal static byte[] ReadRgba(SKBitmap bitmap)
    {
        var colors = bitmap.Pixels;
        var rgba = new byte[checked(colors.Length * 4)];
        for (int i = 0, j = 0; i < colors.Length; i++, j += 4) {
            var c = colors[i]; rgba[j] = c.Red; rgba[j + 1] = c.Green;
            rgba[j + 2] = c.Blue; rgba[j + 3] = c.Alpha;
        }
        return rgba;
    }
    internal static byte[] EncodeCel(byte[] original, SKBitmap pixels)
    {
        using var stream = new MemoryStream(); byte[] header = original.AsSpan(0, 20).ToArray();
        BitConverter.GetBytes((short)0).CopyTo(header, 2); BitConverter.GetBytes((short)0).CopyTo(header, 4);
        BitConverter.GetBytes((ushort)pixels.Width).CopyTo(header, 16); BitConverter.GetBytes((ushort)pixels.Height).CopyTo(header, 18);
        stream.Write(header);
        using (var z = new ZLibStream(stream, CompressionLevel.Fastest, true))
            z.Write(ReadRgba(pixels));
        return stream.ToArray();
    }
    internal static void WritePreview(string manifest, int frame, string folder)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(manifest)); var pose = Read(document.RootElement, frame);
        if (pose == null) return;
        using var actor = new StudioActorPose();
        foreach (int direction in new[] { 1, 3, 5, 7 }) {
            using var part = actor.Part(pose, direction); using var image = SKImage.FromBitmap(part); using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder, $"actor_dir{direction}_{pose.Component}.png"), png.ToArray());
        }
        File.WriteAllText(Path.Combine(folder, "actor-pose.json"), JsonSerializer.Serialize(pose));
    }
    public void Dispose() { atlas.Dispose(); foreach (var part in neutral.Values) part.Dispose(); }
}
