using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using SkiaSharp;
using YeGuo.UI.Prototype;

internal static class AnimationImportSmoke
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Save(SKBitmap bitmap, string path) { using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); }
    private static int[] Durations(string path)
    {
        byte[] bytes = File.ReadAllBytes(path); int count = BitConverter.ToUInt16(bytes, 6), at = 128; var durations = new List<int>();
        for (int i = 0; i < count; i++) {
            Check(BitConverter.ToUInt16(bytes, at + 4) == 0xF1FA, "valid animation ASE frame");
            durations.Add(BitConverter.ToUInt16(bytes, at + 8)); at += BitConverter.ToInt32(bytes, at);
        }
        Check(at == bytes.Length && BitConverter.ToInt32(bytes, 0) == bytes.Length, "complete animation ASE length");
        return durations.ToArray();
    }
    internal static void Run()
    {
        string root = Directory.GetCurrentDirectory();
        string folder = Path.Combine(root, "Tools", "PyxelLab", "output", "animation-import-20261025"); Directory.CreateDirectory(folder);
        string exe = Path.Combine(root, "ThirdParty", "LibreSprite", "libresprite.exe");
        using var timing = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "data", "costume_motion_timing.json")));
        foreach (var item in new[] { (Code: "f_glas103", Part: "glas"), (Code: "u_cset4388", Part: "cset") }) {
            string source = Path.Combine(root, "Assets", "Dynamic", item.Code, "00.png");
            var asset = StudioAssetImporter.Prepare(source, folder, item.Code, item.Part, 2);
            using var metadata = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(asset.Path, ".yeguo.json")));
            var steps = timing.RootElement.GetProperty(metadata.RootElement.GetProperty("animationMotion").GetString()!).EnumerateArray().ToArray();
            Check(Durations(asset.Path).Take(steps.Length).SequenceEqual(steps.Select(x => x.GetProperty("duration").GetInt32())), "original variable frame durations preserved");
            for (int i = 0; i < steps.Length; i++) {
                string output = Path.Combine(Path.GetDirectoryName(asset.Path)!, $"export-{i}.png");
                LegacyPicaLayerExporter.Export(asset.Path, Path.ChangeExtension(asset.Path, ".yeguo.json"), output, exe, frameIndex: i);
                using var actual = SKBitmap.Decode(output);
                using var expected = SKBitmap.Decode(Path.Combine(root, "Assets", "Dynamic", item.Code, (steps[i].GetProperty("frame").GetInt32() - 1).ToString("00") + ".png"));
                string recovered = Path.Combine(Path.GetDirectoryName(asset.Path)!, "small-character-source.png");
                if (File.Exists(recovered)) {
                    using var smallSource = SKBitmap.Decode(recovered);
                    if (smallSource.Width == 700) {
                        for (int sy = 0; sy < 840; sy++) for (int sx = 0; sx < 600; sx++)
                            Check(actual.GetPixel(sx, sy) == smallSource.GetPixel(sx, sy), "all small-character directions and action cells survive every timeline step");
                    } else {
                        for (int sy = 0; sy < 60; sy++) for (int sx = 0; sx < 40; sx++) {
                            Check(actual.GetPixel(sx, sy) == smallSource.GetPixel(40 + sx, sy), "small-character front recovered");
                            Check(actual.GetPixel(sx, 420 + sy) == smallSource.GetPixel(120 + sx, sy), "small-character back recovered");
                        }
                    }
                }
                int y0 = item.Part == "glas" ? 0 : 300;
                for (int y = 0; y < 150; y++) for (int x = 0; x < 100; x++)
                    Check(actual.GetPixel(600 + x, y0 + y) == expected.GetPixel(x, y), "each imported/exported portrait frame matches original " + item.Code + ":" + i);
            }
            File.WriteAllText(Path.Combine(folder, item.Code + ".project.txt"), asset.Path);
            Console.WriteLine("PASS: real dynamic " + item.Code + " preserves all frames, pixels and original timings");
        }
        // A known H5 animated eye: native compact directional sheet + separate RGBA strip.
        string zip = Path.Combine(folder, "eye-strip.zip"); if (File.Exists(zip)) File.Delete(zip);
        string primary = Path.Combine(folder, "directions.png"), strip = Path.Combine(folder, "strip.png");
        using (var bitmap = new SKBitmap(160, 60)) { bitmap.Erase(SKColors.Transparent); bitmap.SetPixel(5, 10, SKColors.Red); bitmap.SetPixel(85, 10, SKColors.Blue); bitmap.SetPixel(45, 10, SKColors.Green); bitmap.SetPixel(125, 10, SKColors.Yellow); Save(bitmap, primary); }
        using (var bitmap = new SKBitmap(400, 150)) { bitmap.Erase(SKColors.Transparent); for (int i = 0; i < 4; i++) bitmap.SetPixel(i * 100 + 40, 35, new SKColor((byte)(50 + i * 50), 100, 150, 255)); Save(bitmap, strip); }
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
            using (var writer = new StreamWriter(archive.CreateEntry("data.json").Open())) writer.Write("""{"symbols":[{"type":5,"className":"f_glas231_fla.MainTimeline","frames":[{}]},{"type":0,"className":"f_glas231","path":"symbols/static.png"},{"type":0,"className":"f_glas231_Animate","path":"symbols/animated.png"}],"frameRate":24}""");
            using (var writer = new StreamWriter(archive.CreateEntry("library.json").Open())) writer.Write("{}");
            archive.CreateEntryFromFile(primary, "symbols/static.png"); archive.CreateEntryFromFile(strip, "symbols/animated.png");
        }
        byte[] untouched = File.ReadAllBytes(zip);
        var eye = StudioAssetImporter.Prepare(zip, folder);
        Check(Durations(eye.Path).SequenceEqual(new[] { 10000, 400, 600, 400 }), "H5 frameRate is not substituted for blink holds");
        for (int i = 0; i < 4; i++) {
            string output = Path.Combine(Path.GetDirectoryName(eye.Path)!, "eye-" + i + ".png");
            LegacyPicaLayerExporter.Export(eye.Path, Path.ChangeExtension(eye.Path, ".yeguo.json"), output, exe, frameIndex: i);
            using var actual = SKBitmap.Decode(output);
            Check(actual.GetPixel(640, 35) == new SKColor((byte)(50 + i * 50), 100, 150, 255), "H5 animation strip splits into correct timeline frame");
            string preview = Path.Combine(Path.GetDirectoryName(eye.Path)!, "preview-" + i);
            Check(CostumePackageProcessor.ProcessLooseImage(output, "test", "glas", preview).Success, "small-character preview generated");
            PicaLayerExporter.RestoreOriginalSmallDirections(Path.ChangeExtension(eye.Path, ".yeguo.json"), preview);
            foreach (var pair in new[] { (Direction: 1, Color: SKColors.Red), (Direction: 3, Color: SKColors.Green), (Direction: 5, Color: SKColors.Blue), (Direction: 7, Color: SKColors.Yellow) }) {
                using var direction = SKBitmap.Decode(Path.Combine(preview, "dir" + pair.Direction + "_head.png"));
                Check(direction.GetPixel(5, 10) == pair.Color, "four native small-character directions are not replaced by mirrored cells");
            }
            Check(actual.GetPixel(5, 10) == SKColors.Green && actual.GetPixel(5, 430) == SKColors.Yellow, "static front/back direction art remains on every animation frame");
        }
        Check(untouched.SequenceEqual(File.ReadAllBytes(zip)), "dynamic H5 original package is unchanged");
        Console.WriteLine("PASS: H5 separate animation symbol, compact directions and non-uniform blink holds");
        string fullZip = Path.Combine(folder, "small-animated-atlas.zip"); File.Copy(zip, fullZip, true);
        using (var archive = ZipFile.Open(fullZip, ZipArchiveMode.Update)) {
            archive.GetEntry("symbols/animated.png")!.Delete();
            using var full = new SKBitmap(2800, 840); full.Erase(SKColors.Transparent);
            for (int i = 0; i < 4; i++) { full.SetPixel(i * 700 + 5, 10, new SKColor((byte)(50 + i * 50), 100, 150)); full.SetPixel(i * 700 + 5, 430, new SKColor(20, (byte)(50 + i * 50), 150)); }
            using var bytes = full.Encode(SKEncodedImageFormat.Png, 100); using var stream = archive.CreateEntry("symbols/animated.png").Open(); bytes.SaveTo(stream);
        }
        var fullAsset = StudioAssetImporter.Prepare(fullZip, folder);
        for (int i = 0; i < 4; i++) {
            string output = Path.Combine(Path.GetDirectoryName(fullAsset.Path)!, "small-frame-" + i + ".png");
            LegacyPicaLayerExporter.Export(fullAsset.Path, Path.ChangeExtension(fullAsset.Path, ".yeguo.json"), output, exe, frameIndex: i);
            string preview = Path.Combine(Path.GetDirectoryName(fullAsset.Path)!, "preview-" + i);
            Check(CostumePackageProcessor.ProcessLooseImage(output, "test", "glas", preview).Success, "animated small-character preview generated");
            using var front = SKBitmap.Decode(Path.Combine(preview, "dir3_head.png")); using var back = SKBitmap.Decode(Path.Combine(preview, "dir7_head.png"));
            Check(front.GetPixel(5, 10) == new SKColor((byte)(50 + i * 50), 100, 150) && back.GetPixel(5, 10) == new SKColor(20, (byte)(50 + i * 50), 150), "true small-character animation is not frozen at frame one");
        }
        Console.WriteLine("PASS: small-character source recovery, native four directions, complete action cells and animated small-frame previews");
        string badZip = Path.Combine(folder, "missing-animation-frame.zip"); File.Copy(zip, badZip, true);
        using (var archive = ZipFile.Open(badZip, ZipArchiveMode.Update)) {
            archive.GetEntry("symbols/animated.png")!.Delete();
            using var shortStrip = new SKBitmap(300, 150); shortStrip.Erase(SKColors.Transparent);
            using var data = shortStrip.Encode(SKEncodedImageFormat.Png, 100); using var output = archive.CreateEntry("symbols/animated.png").Open(); data.SaveTo(output);
        }
        bool rejected = false;
        try { StudioAssetImporter.Prepare(badZip, folder); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "incomplete dynamic frame sequences are rejected instead of importing the first frame");
        int count = 0;
        foreach (string dynamic in Directory.EnumerateDirectories(Path.Combine(root, "Assets", "Dynamic"))) {
            string code = Path.GetFileName(dynamic); string category = new string(code[2..].TakeWhile(char.IsLetter).ToArray());
            var asset = StudioAssetImporter.Prepare(Path.Combine(dynamic, "00.png"), folder, code, category, code.StartsWith("m_") ? 1 : 2);
            using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(dynamic, "meta.json")));
            var steps = timing.RootElement.GetProperty(metadata.RootElement.GetProperty("motionName").GetString()!);
            Check(Durations(asset.Path).Take(steps.GetArrayLength()).SequenceEqual(steps.EnumerateArray().Select(x => x.GetProperty("duration").GetInt32())), "all bundled dynamic sequences preserve timeline: " + code);
            count++;
        }
        Check(count >= 65, "all bundled dynamic costumes were checked");
        Console.WriteLine("PASS: " + count + " bundled dynamic costumes import their complete timelines; missing source frames rejected");

    }
}
