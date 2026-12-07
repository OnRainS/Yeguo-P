using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using YeGuo.UI.Prototype;

internal static class PoseImportSmoke
{
    private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    private static Dictionary<int, (int X, int Y, int Width, byte[] Pixels)> Cels(byte[] bytes, int frame)
    {
        int at = 128; for (int i = 0; i < frame; i++) at += BitConverter.ToInt32(bytes, at);
        int end = at + BitConverter.ToInt32(bytes, at); var result = new Dictionary<int, (int, int, int, byte[])>();
        for (at += 16; at < end;) {
            int length = BitConverter.ToInt32(bytes, at); int b = at + 6;
            if (BitConverter.ToUInt16(bytes, at + 4) == 0x2005) {
                int type = BitConverter.ToUInt16(bytes, b + 7);
                int layer = BitConverter.ToUInt16(bytes, b);
                if (type == 1) {
                    int target = BitConverter.ToUInt16(bytes, b + 16);
                    Check(target < frame, "linked cel references an earlier frame");
                    result[layer] = Cels(bytes, target)[layer];
                    at += length;
                    continue;
                }
                Check(type == 2, "pose has editable compressed or linked cels");
                using var packed = new MemoryStream(bytes, b + 20, length - 26); using var zip = new ZLibStream(packed, CompressionMode.Decompress); using var raw = new MemoryStream(); zip.CopyTo(raw);
                result[BitConverter.ToUInt16(bytes, b)] = (BitConverter.ToInt16(bytes, b + 2), BitConverter.ToInt16(bytes, b + 4), BitConverter.ToUInt16(bytes, b + 16), raw.ToArray());
            }
            at += length;
        }
        return result;
    }
    internal static void Run()
    {
        string root = Directory.GetCurrentDirectory(), folder = Path.Combine(root, "Tools", "PyxelLab", "output", "pose-import-20261025"); Directory.CreateDirectory(folder);
        string? legacy = ResourceLocator.LegacyRoot;
        if (legacy == null || !File.Exists(Path.Combine(legacy, "cache", "h5_costumes", "f_clot001", "asset.zip")) ||
            !File.Exists(Path.Combine(legacy, "cache", "h5_costumes", "f_pant001", "asset.zip")) ||
            !File.Exists(Path.Combine(legacy, "cache", "h5_costumes", "f_cset3589", "asset.zip")))
        {
            Console.WriteLine("SKIP: real pose regression requires optional installed official sample ZIPs; synthetic pose and importer tests still ran.");
            return;
        }
        foreach (var sample in new[] { (Code: "f_clot001", Part: "clot"), (Code: "f_pant001", Part: "pant"), (Code: "f_cset3589", Part: "cset") }) {
            string package = Path.Combine(legacy, "cache", "h5_costumes", sample.Code, "asset.zip");
            var asset = StudioAssetImporter.Prepare(package, folder);
            byte[] bytes = File.ReadAllBytes(asset.Path); using var doc = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(asset.Path, ".yeguo.json"))); var meta = doc.RootElement;
            var poses = meta.GetProperty("poseFrames").EnumerateArray().ToArray();
            Check(poses.Length >= (sample.Part == "pant" ? 12 : 24), "ordinary garment imports native limb pose frames: " + sample.Code);
            var names = meta.GetProperty("layers").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
            using var atlas = SKBitmap.Decode(Convert.FromBase64String(meta.GetProperty("baseAtlasPng").GetString()!));
            using var actorAtlas = SKBitmap.Decode(StudioActorPose.Asset(Path.Combine("ActionPoseReference", "actor8_atlas.png")));
            foreach (var pose in poses) {
                var cels = Cels(bytes, pose.GetProperty("frame").GetInt32());
                int frame = pose.GetProperty("frame").GetInt32();
                var selection = StudioActorPose.Read(meta, frame)!;
                foreach (int direction in new[] { 3, 7 }) {
                    int ox = 181, oy = direction == 3 ? 86 : 172;
                    using var expected = new SKBitmap(40, 60); using var expectedCanvas = new SKCanvas(expected); expectedCanvas.Clear(SKColors.Transparent);
                    foreach (string component in new[] { "leg", "body", "head", "arm" }) {
                        if (component == "head" && sample.Part != "clot") continue;
                        if (component == selection.Component) {
                            using var limb = new SKBitmap(40, 60); int row = direction == 3 ? selection.FrontRow : selection.BackRow;
                            for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) limb.SetPixel(x, y, actorAtlas.GetPixel(selection.X + x, row + y));
                            expectedCanvas.DrawBitmap(limb, 0, 0);
                        } else {
                            using var neutral = SKBitmap.Decode(StudioActorPose.Asset(Path.Combine("ActorDirections", $"dir{direction}_{component}.png")));
                            expectedCanvas.DrawBitmap(neutral, 0, 0);
                        }
                    }
                    using var actual = new SKBitmap(40, 60); using var actualCanvas = new SKCanvas(actual); actualCanvas.Clear(SKColors.Transparent);
                    foreach (var layer in meta.GetProperty("layers").EnumerateArray().Select((x, i) => (Data: x, Index: i)).Where(x => !x.Data.GetProperty("export").GetBoolean())) {
                        var cel = cels[layer.Index]; using var pixels = new SKBitmap(40, 60);
                        for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) {
                            int i = ((oy + y - cel.Y) * cel.Width + ox + x - cel.X) * 4;
                            pixels.SetPixel(x, y, new SKColor(cel.Pixels[i], cel.Pixels[i + 1], cel.Pixels[i + 2], cel.Pixels[i + 3]));
                        }
                        actualCanvas.DrawBitmap(pixels, 0, 0);
                    }
                    for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++)
                        Check(actual.GetPixel(x, y) == expected.GetPixel(x, y), "reference actor follows exact source pose without standing limb ghosts: " + sample.Code + ":" + frame);
                }
                string preview = Path.Combine(Path.GetDirectoryName(asset.Path)!, "actor-" + frame); Directory.CreateDirectory(preview);
                StudioActorPose.WritePreview(Path.ChangeExtension(asset.Path, ".yeguo.json"), frame, preview);
                foreach (int direction in new[] { 1, 3, 5, 7 }) {
                    using var limb = SKBitmap.Decode(Path.Combine(preview, $"actor_dir{direction}_{selection.Component}.png")); int row = direction is 3 or 5 ? selection.FrontRow : selection.BackRow;
                    for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++)
                        Check(limb.GetPixel(x, y) == actorAtlas.GetPixel(selection.X + (direction is 1 or 5 ? 39 - x : x), row + y), "preview actor uses same exact mirrored/nonmirrored pose");
                }
                foreach (var region in pose.GetProperty("regions").EnumerateArray()) {
                    int[] src = region.GetProperty("source").EnumerateArray().Select(x => x.GetInt32()).ToArray(), dst = region.GetProperty("target").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    var cel = cels[Array.IndexOf(names, region.GetProperty("name").GetString())];
                    for (int y = 0; y < src[3]; y++) for (int x = 0; x < src[2]; x++) {
                        int i = ((src[1] + y - cel.Y) * cel.Width + src[0] + x - cel.X) * 4; var color = atlas.GetPixel(dst[0] + x, dst[1] + y);
                        Check(cel.Pixels[i] == color.Red && cel.Pixels[i + 1] == color.Green && cel.Pixels[i + 2] == color.Blue && cel.Pixels[i + 3] == color.Alpha, "every editable pose cel matches its real source cell");
                    }
                }
            }
            foreach (var pose in new[] { poses[0], poses[^1] }) {
                int frame = pose.GetProperty("frame").GetInt32(); string output = Path.Combine(Path.GetDirectoryName(asset.Path)!, "roundtrip-" + frame + ".png");
                LegacyPicaLayerExporter.Export(asset.Path, Path.ChangeExtension(asset.Path, ".yeguo.json"), output, Path.Combine(root, "ThirdParty", "LibreSprite", "libresprite.exe"), frameIndex: frame);
                using var exported = SKBitmap.Decode(output);
                for (int y = 0; y < 840; y++) for (int x = 0; x < 700; x++) Check(exported.GetPixel(x, y) == atlas.GetPixel(x, y), "pose selection preserves original atlas coordinates and other actions");
            }
            var upgradeMeta = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(asset.Path, ".yeguo.json")))!.AsObject();
            upgradeMeta.Remove("actorPoseReferenceVersion"); File.WriteAllText(Path.ChangeExtension(asset.Path, ".yeguo.json"), upgradeMeta.ToJsonString());
            byte[] beforeUpgrade = File.ReadAllBytes(asset.Path);
            var upgraded = StudioAssetImporter.Prepare(asset.Path, folder);
            Check(File.ReadAllBytes(asset.Path).SequenceEqual(beforeUpgrade), "upgrading an existing ASE never changes original");
            byte[] afterUpgrade = File.ReadAllBytes(upgraded.Path);
            for (int i = 0; i < BitConverter.ToUInt16(bytes, 6); i++) {
                var oldCels = Cels(beforeUpgrade, i); var newCels = Cels(afterUpgrade, i);
                foreach (var layer in meta.GetProperty("layers").EnumerateArray().Select((x, n) => (Data: x, Index: n)).Where(x => x.Data.GetProperty("export").GetBoolean()))
                    Check(oldCels[layer.Index].Pixels.SequenceEqual(newCels[layer.Index].Pixels), "existing ASE upgrade preserves every painted cel");
            }
            File.WriteAllText(Path.Combine(folder, sample.Code + ".project.txt"), asset.Path);
            Console.WriteLine("PASS: " + sample.Code + " imports " + poses.Length + " editable native poses; actor references/preview synchronized, old ASE paint preserved, atlas roundtrip exact");
        }
    }
}
