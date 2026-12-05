using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using SkiaSharp;
using YeGuo.UI.Prototype;

internal static class RigGenerationSmoke
{
    private static void Check(bool value, string label) { if (!value) throw new Exception(label); }
    private static void Save(SKBitmap b, string path) { using var image = SKImage.FromBitmap(b); using var png = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, png.ToArray()); }
    internal static void Run()
    {
        var left = new RigChain(new(6.5f, 10.5f), new(6.5f, 15.5f), new(6.5f, 20.5f));
        var right = new RigChain(new(30.5f, 10.5f), new(30.5f, 15.5f), new(30.5f, 20.5f));
        using (var source = new SKBitmap(40, 60)) {
            source.Erase(SKColors.Transparent); source.SetPixel(6, 12, SKColors.Red); source.SetPixel(6, 19, SKColors.Blue);
            using var identity = ClothingRigGenerator.Warp(source, new[] { left, right }, new[] { left, right });
            Check(identity.GetPixel(6, 12) == SKColors.Red && identity.GetPixel(6, 19) == SKColors.Blue, "neutral binding remains exact");
            var bent = left with { Tip = new(11.5f, 15.5f) };
            using var warped = ClothingRigGenerator.Warp(source, new[] { left, right }, new[] { bent, right });
            Check(warped.GetPixel(6, 12) == SKColors.Red, "upper bone stays fixed while lower bone bends");
            Check(Enumerable.Range(9, 4).Any(x => Enumerable.Range(14, 3).Any(y => warped.GetPixel(x, y) == SKColors.Blue)), "wrist marker follows bent forearm instead of whole-image scaling");
            Check(warped.GetPixel(6, 19).Alpha == 0, "old wrist position has no ghost");
        }
        string folder = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "PyxelLab", "output", "rig-generation-20261025"); Directory.CreateDirectory(folder);
        foreach (string part in new[] { "clot", "pant" }) {
            using var atlas = new SKBitmap(700, 840); atlas.Erase(SKColors.Transparent);
            var palette = new HashSet<SKColor> { new(180, 50, 110), new(50, 100, 200) };
            foreach (int row in part == "clot" ? new[] { 60, 120, 480, 540 } : new[] { 300, 720 }) {
                for (int y = row == 60 || row == 480 ? 28 : part == "clot" ? 29 : 39; y < (part == "clot" ? 39 : 53); y++)
                    for (int x = 13; x < 26; x++) {
                        if (row % 420 == 120 && x > 15 && x < 23) continue;
                        if (part == "pant" && y > 43 && x > 18 && x < 21) continue;
                        atlas.SetPixel(x, row + y, x < 20 ? palette.First() : palette.Last());
                    }
            }
            string png = Path.Combine(folder, part + ".png"), project = Path.Combine(folder, part + ".ase"); Save(atlas, png);
            StudioTemplateImporter.Create(png, project, part, 2);
            byte[] original = File.ReadAllBytes(project), originalPng = File.ReadAllBytes(png);
            var draft = ClothingRigGenerator.Create(png, folder, Path.ChangeExtension(project, ".yeguo.json"), "测试基础衣裤");
            Check(File.ReadAllBytes(project).SequenceEqual(original) && File.ReadAllBytes(png).SequenceEqual(originalPng), "generation never changes source ASE or atlas");
            Check(draft.GeneratedFrames == (part == "clot" ? 24 : 12), "all required ordinary garment poses generated");
            Check(BitConverter.ToUInt16(File.ReadAllBytes(draft.Project), 6) == draft.GeneratedFrames + 1, "generated poses are independent editable timeline frames");
            using var metadata = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(draft.Project, ".yeguo.json")));
            Check(metadata.RootElement.GetProperty("generatedActions").GetProperty("needsManualReview").GetBoolean(), "generated source is honestly marked for manual review");
            using var generated = SKBitmap.Decode(Path.Combine(Path.GetDirectoryName(draft.Project)!, "生成动作图集.png"));
            foreach (var strip in ClothingRigGenerator.ReadRig().Strips.Where(s => part == "clot" ? s.Row is 120 or 180 or 540 or 600 : s.Row is 300 or 720)) {
                var hashes = new HashSet<string>();
                for (int frame = 0; frame < strip.Frames.Length; frame++) {
                    var raw = new List<byte>(); bool painted = false;
                    for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) {
                        var c = generated.GetPixel(frame * 40 + x, strip.Row + y); if (c.Alpha > 0) { painted = true; Check(palette.Contains(c), "pixel sampling never introduces blurred/interpolated colors"); }
                        raw.Add(c.Red); raw.Add(c.Green); raw.Add(c.Blue); raw.Add(c.Alpha);
                    }
                    Check(painted, "each generated frame has paint"); hashes.Add(Convert.ToHexString(SHA256.HashData(raw.ToArray())));
                }
                Check(hashes.Count > 3, "bone poses differ across timeline");
                for (int y = 0; y < 60; y++) for (int x = 0; x < 40; x++) Check(generated.GetPixel(x, strip.SourceRow + y) == atlas.GetPixel(x, strip.SourceRow + y), "neutral original pixels retained");
            }
            var repeated = ClothingRigGenerator.Create(png, folder, Path.ChangeExtension(project, ".yeguo.json"), "再次生成"); Check(repeated.Project != draft.Project, "repeat generation creates another independent draft");
            File.WriteAllText(Path.Combine(folder, part + ".project.txt"), draft.Project);
            Console.WriteLine("PASS: " + part + " two-bone drafts, independent " + draft.GeneratedFrames + " frames, palette/neutral pixels/source preserved");
        }
        using var blank = new SKBitmap(700, 840); blank.Erase(SKColors.Transparent); bool rejected = false;
        try { ClothingRigGenerator.Generate(blank, "clot"); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "missing front/back base painting rejected");
        Console.WriteLine("PASS: segment bending, no old-position ghost and missing-input validation");
    }
}
