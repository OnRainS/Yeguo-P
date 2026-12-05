using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace YeGuo.UI.Prototype;
internal readonly record struct RigPoint(float X, float Y);
internal sealed record RigChain(RigPoint Root, RigPoint Joint, RigPoint Tip);
internal sealed record RigStrip(int Row, int SourceRow, RigChain[] Source, RigChain[][] Frames);
internal sealed record ClothingRig(int Schema, int Width, int Height, RigStrip[] Strips);
internal sealed record RigDraft(string Project, int GeneratedFrames);

internal static class ClothingRigGenerator
{
    private readonly record struct Bone(RigPoint A, RigPoint B);
    private static Bone[] Bones(RigChain[] chains) => chains.SelectMany(c => new[] { new Bone(c.Root, c.Joint), new Bone(c.Joint, c.Tip) }).ToArray();
    private static double Distance(RigPoint p, Bone bone)
    {
        double dx = bone.B.X - bone.A.X, dy = bone.B.Y - bone.A.Y, length = dx * dx + dy * dy;
        double t = length < .01 ? 0 : Math.Clamp(((p.X - bone.A.X) * dx + (p.Y - bone.A.Y) * dy) / length, 0, 1);
        return Math.Pow(p.X - bone.A.X - t * dx, 2) + Math.Pow(p.Y - bone.A.Y - t * dy, 2);
    }
    private static RigPoint Map(RigPoint p, Bone from, Bone to)
    {
        double dx = from.B.X - from.A.X, dy = from.B.Y - from.A.Y, length = Math.Sqrt(dx * dx + dy * dy);
        double tx = to.B.X - to.A.X, ty = to.B.Y - to.A.Y, targetLength = Math.Sqrt(tx * tx + ty * ty);
        if (length < .25 || targetLength < .25) throw new InvalidDataException("骨骼关节距离过短。");
        double u = ((p.X - from.A.X) * dx + (p.Y - from.A.Y) * dy) / (length * length);
        double v = (-(p.X - from.A.X) * dy + (p.Y - from.A.Y) * dx) / length;
        return new((float)(to.A.X + u * tx - v * ty / targetLength), (float)(to.A.Y + u * ty + v * tx / targetLength));
    }
    private static int Owner(RigPoint p, Bone[] bones) => Enumerable.Range(0, bones.Length).MinBy(i => Distance(p, bones[i]));
    internal static SKBitmap Warp(SKBitmap source, RigChain[] sourceChains, RigChain[] targetChains)
    {
        if (source.Width != 40 || source.Height != 60 || sourceChains.Length != 2 || targetChains.Length != 2) throw new InvalidDataException("骨骼模板需要40×60双肢体基础图。");
        if (sourceChains.SequenceEqual(targetChains)) return source.Copy();
        var from = Bones(sourceChains); var to = Bones(targetChains); var result = new SKBitmap(40, 60); result.Erase(SKColors.Transparent);
        // Inverse sampling keeps source colors/alpha; separate upper/lower bones bend at the joint.
        for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) {
            RigPoint target = new(x + .5f, y + .5f); double best = double.MaxValue; SKColor color = SKColors.Transparent;
            for (int b = 0; b < to.Length; b++) {
                RigPoint mapped = Map(target, to[b], from[b]); int sx = (int)Math.Floor(mapped.X), sy = (int)Math.Floor(mapped.Y);
                if (sx < 0 || sy < 0 || sx >= 40 || sy >= 60) continue;
                var pixel = source.GetPixel(sx, sy); if (pixel.Alpha == 0) continue;
                RigPoint sample = new(sx + .5f, sy + .5f);
                int owner = Owner(sample, from);
                if (Distance(sample, from[b]) > Distance(sample, from[owner]) + .5) continue;
                double score = Distance(target, to[b]);
                if (score < best) { best = score; color = pixel; }
            }
            result.SetPixel(x, y, color);
        }
        // Fill uncovered nearest-neighbor joint pixels from their owning bone only.
        for (int sy = 0; sy < 60; sy++) for (int sx = 0; sx < 40; sx++) {
            var pixel = source.GetPixel(sx, sy); if (pixel.Alpha == 0) continue;
            RigPoint sample = new(sx + .5f, sy + .5f); int b = Owner(sample, from); var target = Map(sample, from[b], to[b]);
            int x = (int)Math.Floor(target.X), y = (int)Math.Floor(target.Y);
            if (x >= 0 && x < 40 && y >= 0 && y < 60 && result.GetPixel(x, y).Alpha == 0) result.SetPixel(x, y, pixel);
        }
        return result;
    }
    internal static ClothingRig ReadRig()
    {
        var rig = JsonSerializer.Deserialize<ClothingRig>(File.ReadAllText(StudioActorPose.Asset(Path.Combine("ActionPoseReference", "clothes-rig-v1.json")))) ?? throw new InvalidDataException("缺少衣裤关节预设。");
        if (rig.Schema != 1 || rig.Width != 40 || rig.Height != 60 || rig.Strips.Length != 6) throw new InvalidDataException("衣裤关节预设不兼容。");
        foreach (var strip in rig.Strips) {
            int expected = strip.Row is 120 or 540 ? 15 : strip.Row is 180 or 600 ? 9 : 12;
            if (strip.Frames.Length != expected || strip.Source.Length != 2 || strip.Frames.Any(f => f.Length != 2)) throw new InvalidDataException("衣裤关节帧数不正确。");
            foreach (var chain in strip.Source.Concat(strip.Frames.SelectMany(f => f))) foreach (var point in new[] { chain.Root, chain.Joint, chain.Tip })
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || point.X < 0 || point.X >= 40 || point.Y < 0 || point.Y >= 60) throw new InvalidDataException("衣裤关节坐标超限。");
        }
        return rig;
    }
    private static bool Painted(SKBitmap image, int row) { for (int y = row; y < row + 60; y++) for (int x = 0; x < 40; x++) if (image.GetPixel(x, y).Alpha != 0) return true; return false; }
    private static void Save(SKBitmap image, string path) { using var bitmap = SKImage.FromBitmap(image); using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, png.ToArray()); }
    internal static int Generate(SKBitmap atlas, string part)
    {
        if (part is not ("clot" or "pant")) throw new InvalidDataException("第一版支持普通上衣和裤子；长裙、披风需要专用规则。");
        if (atlas.Width != 700 || atlas.Height != 840) throw new InvalidDataException("请使用标准衣裤模板。");
        int front = part == "clot" ? 120 : 300, back = front + 420;
        if (!Painted(atlas, front) || !Painted(atlas, back) || part == "clot" && (!Painted(atlas, 60) || !Painted(atlas, 480)))
            throw new InvalidDataException(part == "clot" ? "请先画好小人物正背面的衣身和袖子，再生成动作草稿。" : "请先画好小人物正背面的裤子，再生成动作草稿。");
        if (part == "clot" && (Painted(atlas, 300) || Painted(atlas, 720))) throw new InvalidDataException("这件上衣有长下摆，请先用普通短上衣模板；长裙/长下摆尚无专用骨骼规则。");
        using var original = atlas.Copy(); int count = 0;
        foreach (var strip in ReadRig().Strips.Where(s => part == "clot" ? s.Row is 120 or 180 or 540 or 600 : s.Row is 300 or 720)) {
            using var source = new SKBitmap(40, 60);
            for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) source.SetPixel(x, y, original.GetPixel(x, strip.SourceRow + y));
            for (int frame = 0; frame < strip.Frames.Length; frame++) {
                using var pose = Warp(source, strip.Source, strip.Frames[frame]);
                if (!Enumerable.Range(0, 40 * 60).Any(i => pose.GetPixel(i % 40, i / 40).Alpha != 0)) throw new InvalidDataException("有动作生成空白，请补画袖子或裤腿后重试。");
                for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) atlas.SetPixel(frame * 40 + x, strip.Row + y, pose.GetPixel(x, y));
                count++;
            }
        }
        return count / 2;
    }
    internal static RigDraft Create(string neutralAtlas, string workspace, string sourceManifest, string name)
    {
        using var metadata = JsonDocument.Parse(File.ReadAllText(sourceManifest)); string part = metadata.RootElement.GetProperty("part").GetString()!;
        int sex = metadata.RootElement.GetProperty("sex").GetString() == "m" ? 1 : 2;
        using var atlas = SKBitmap.Decode(neutralAtlas) ?? throw new InvalidDataException("基础图无法读取。"); int count = Generate(atlas, part);
        string folder = Path.Combine(workspace, "GeneratedActions", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string png = Path.Combine(folder, "生成动作图集.png"), project = Path.Combine(folder, "动作草稿.ase"); Save(atlas, png);
        StudioTemplateImporter.Create(png, project, part, sex); StudioPoseImporter.Append(project); StudioPoseImporter.RefreshActorReferences(project);
        string manifest = Path.ChangeExtension(project, ".yeguo.json"); var output = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        output["generatedActions"] = new JsonObject { ["algorithm"] = "two-bone-nearest-v1", ["name"] = name, ["sourceManifest"] = Path.GetFullPath(sourceManifest), ["needsManualReview"] = true };
        File.WriteAllText(manifest, output.ToJsonString(new() { WriteIndented = true }));
        return new(project, count);
    }
}
