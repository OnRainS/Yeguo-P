using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

// H5 limb cells are artist-authored poses, separate from portrait motion timing.
internal static class StudioPoseImporter
{
    private sealed record Chunk(ushort Type, byte[] Body);
    private static List<Chunk> ReadChunks(byte[] bytes, int frame)
    {
        int end = frame + BitConverter.ToInt32(bytes, frame); var result = new List<Chunk>();
        for (int at = frame + 16; at < end;) {
            int length = BitConverter.ToInt32(bytes, at);
            if (length < 6 || at + length > end) throw new InvalidDataException("动作工程块损坏。");
            result.Add(new(BitConverter.ToUInt16(bytes, at + 4), bytes.AsSpan(at + 6, length - 6).ToArray())); at += length;
        }
        return result;
    }
    private static byte[] Frame(List<Chunk> chunks, int duration)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write(16 + chunks.Sum(c => c.Body.Length + 6)); w.Write((ushort)0xF1FA); w.Write((ushort)chunks.Count);
        w.Write((ushort)duration); w.Write((ushort)0); w.Write((uint)chunks.Count);
        foreach (var c in chunks) { w.Write(c.Body.Length + 6); w.Write(c.Type); w.Write(c.Body); }
        return stream.ToArray();
    }
    private static Chunk Cel(int layer, int x, int y, byte[] rgba, int atlasWidth, int ax, int ay)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.UTF8, true)) {
            w.Write((ushort)layer); w.Write((short)x); w.Write((short)y); w.Write((byte)255); w.Write((ushort)2); w.Write(new byte[7]); w.Write((ushort)40); w.Write((ushort)60);
        }
        using (var z = new ZLibStream(stream, CompressionLevel.Fastest, true))
            for (int py = 0; py < 60; py++)
                z.Write(rgba, ((ay + py) * atlasWidth + ax) * 4, 40 * 4);
        return new(0x2005, stream.ToArray());
    }
    private static bool HasPixels(byte[] rgba, int width, int row, int count)
    {
        for (int y = row; y < row + 60; y++) for (int x = 0; x < count * 40; x++) if (rgba[(y * width + x) * 4 + 3] != 0) return true;
        return false;
    }
    internal static void RefreshActorReferences(string project)
    {
        string manifest = Path.ChangeExtension(project, ".yeguo.json");
        var meta = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        if (meta["poseFrames"] is not JsonArray poses || poses.Count == 0 || meta["actorPoseReferenceVersion"]?.GetValue<int>() == 1) return;
        byte[] original = File.ReadAllBytes(project); int count = BitConverter.ToUInt16(original, 6);
        using var metadata = System.Text.Json.JsonDocument.Parse(meta.ToJsonString());
        var first = ReadChunks(original, 128);
        var paint = meta["layers"]!.AsArray().Select(x => x!["export"]!.GetValue<bool>()).ToArray();
        var references = new Dictionary<int, (byte[] Body, int Front, int Back)>();
        using var actor = new StudioActorPose();
        foreach (var c in first.Where(x => x.Type == 0x2005)) {
            int index = BitConverter.ToUInt16(c.Body, 0);
            if (index >= paint.Length || paint[index]) continue;
            using var image = StudioActorPose.DecodeReferenceCanvas(c.Body);
            int front = actor.ReferenceMask(image, 181, 86, 3), back = actor.ReferenceMask(image, 181, 172, 7);
            if (front != 0 || back != 0) references[index] = (c.Body, front, back);
        }
        using var output = new MemoryStream(); output.Write(original, 0, 128);
        int at = 128;
        for (int frame = 0; frame < count; frame++) {
            var pose = StudioActorPose.Read(metadata.RootElement, frame); var chunks = ReadChunks(original, at);
            if (pose != null) for (int i = 0; i < chunks.Count; i++) {
                var c = chunks[i]; if (c.Type != 0x2005 || !references.TryGetValue(BitConverter.ToUInt16(c.Body, 0), out var reference)) continue;
                using var image = StudioActorPose.DecodeReferenceCanvas(reference.Body);
                actor.ReplaceReference(image, reference.Front, 181, 86, 3, pose);
                actor.ReplaceReference(image, reference.Back, 181, 172, 7, pose);
                chunks[i] = new(0x2005, StudioActorPose.EncodeCel(reference.Body, image));
            }
            output.Write(Frame(chunks, BitConverter.ToUInt16(original, at + 8))); at += BitConverter.ToInt32(original, at);
        }
        byte[] result = output.ToArray(); BitConverter.GetBytes(result.Length).CopyTo(result, 0);
        meta["actorPoseReferenceVersion"] = 1;
        File.WriteAllBytes(project, result); File.WriteAllText(manifest, meta.ToJsonString(new() { WriteIndented = true }));
    }

    internal static void Append(string project)
    {
        string manifest = Path.ChangeExtension(project, ".yeguo.json"); var meta = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        string part = meta["part"]!.GetValue<string>();
        if (part is not ("clot" or "coat" or "cset" or "pant") || meta["poseFrames"] != null) return;
        using var atlas = SKBitmap.Decode(Convert.FromBase64String(meta["baseAtlasPng"]!.GetValue<string>()));
        if (atlas == null || atlas.Width != 700 || atlas.Height != 840) return;
        byte[] rgba = StudioActorPose.ReadRgba(atlas);
        byte[] original = File.ReadAllBytes(project); int originalCount = BitConverter.ToUInt16(original, 6);
        var first = ReadChunks(original, 128); var names = first.Where(c => c.Type == 0x2004)
            .Select(c => Encoding.UTF8.GetString(c.Body, 18, BitConverter.ToUInt16(c.Body, 16))).ToList();
        var regions = meta["regions"]!.AsArray(); var poses = new JsonArray(); var appended = new List<byte[]>();
        var tags = new List<(string Name, int From, int To)> { (originalCount > 1 ? "大人物动画" : "默认姿态", 0, originalCount - 1) };
        var groups = new List<(string Name, int Front, int Back, int Count, int CanonicalFront, int CanonicalBack)>();
        if (part is "clot" or "coat" or "cset") {
            groups.Add(("手臂动作一", 120, 540, 15, 120, 540)); groups.Add(("手臂动作二", 180, 600, 9, 120, 540));
        }
        if (part is "pant" or "cset" || regions.Any(r => r!["target"]![1]!.GetValue<int>() == 300 && r["source"]![2]!.GetValue<int>() == 40))
            groups.Add((part is "clot" or "coat" ? "下摆动作" : "腿部动作", 300, 720, 12, 300, 720));
        foreach (var group in groups) {
            if (!HasPixels(rgba, atlas.Width, group.Front, group.Count) && !HasPixels(rgba, atlas.Width, group.Back, group.Count)) continue;
            int from = originalCount + appended.Count;
            for (int pose = 0; pose < group.Count; pose++) {
                var mapping = regions.DeepClone().AsArray(); var replacements = new Dictionary<int, Chunk>();
                foreach (var r in mapping.OfType<JsonObject>()) {
                    var target = r["target"]!.AsArray(); var source = r["source"]!.AsArray();
                    int ty = target[1]!.GetValue<int>(); if (source[2]!.GetValue<int>() != 40 || ty != group.CanonicalFront && ty != group.CanonicalBack) continue;
                    int y = ty == group.CanonicalFront ? group.Front : group.Back;
                    string name = r["name"]!.GetValue<string>(); int layer = names.IndexOf(name);
                    if (layer < 0 || replacements.ContainsKey(layer)) throw new InvalidDataException("动作绘制层映射不唯一。");
                    replacements[layer] = Cel(layer, source[0]!.GetValue<int>(), source[1]!.GetValue<int>(), rgba, atlas.Width, pose * 40, y);
                    target[0] = pose * 40; target[1] = y;
                }
                var cels = first.Where(c => c.Type == 0x2005).Select(c => replacements.TryGetValue(BitConverter.ToUInt16(c.Body, 0), out var replacement) ? replacement : c).ToList();
                appended.Add(Frame(cels, 100));
                poses.Add(new JsonObject { ["frame"] = originalCount + appended.Count - 1, ["label"] = group.Name + " " + (pose + 1), ["regions"] = mapping });
            }
            tags.Add((group.Name, from, originalCount + appended.Count - 1));
        }
        if (appended.Count == 0) return;
        using var tagStream = new MemoryStream(); using (var w = new BinaryWriter(tagStream, Encoding.UTF8, true)) {
            w.Write((ushort)tags.Count); w.Write(new byte[8]);
            foreach (var tag in tags) {
                w.Write((ushort)tag.From); w.Write((ushort)tag.To); w.Write((byte)0); w.Write((ushort)0); w.Write(new byte[6]);
                w.Write(new byte[] { 96, 112, 137, 0 }); byte[] name = Encoding.UTF8.GetBytes(tag.Name); w.Write((ushort)name.Length); w.Write(name);
            }
        }
        first.RemoveAll(c => c.Type == 0x2018); first.Add(new(0x2018, tagStream.ToArray()));
        using var output = new MemoryStream(); output.Write(original, 0, 128); output.Write(Frame(first, BitConverter.ToUInt16(original, 136)));
        int oldFirstLength = BitConverter.ToInt32(original, 128); output.Write(original, 128 + oldFirstLength, original.Length - 128 - oldFirstLength);
        foreach (var frame in appended) output.Write(frame);
        byte[] result = output.ToArray(); BitConverter.GetBytes(result.Length).CopyTo(result, 0); BitConverter.GetBytes((ushort)(originalCount + appended.Count)).CopyTo(result, 6);
        meta["poseFrames"] = poses; meta["poseOriginalFrameCount"] = originalCount;
        File.WriteAllBytes(project, result); File.WriteAllText(manifest, meta.ToJsonString(new() { WriteIndented = true }));
    }
}
