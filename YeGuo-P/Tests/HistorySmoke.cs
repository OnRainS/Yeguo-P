using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using SkiaSharp;
using YeGuo.UI.Prototype;
static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
static void VerifyBridgeTransientRead()
{
    string temp = Path.Combine(Path.GetTempPath(), "yeguo-bridge-read-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try
    {
        string state = Path.Combine(temp, "interface.json");
        string next = state + ".tmp";
        File.WriteAllText(next, "{\"documentId\":7}");
        var publish = System.Threading.Tasks.Task.Run(() =>
        {
            System.Threading.Thread.Sleep(30);
            File.Move(next, state);
        });
        Check(LibreSpriteBridge.ReadTextShared(state) == "{\"documentId\":7}", "bridge tolerates transient rename gap");
        publish.GetAwaiter().GetResult();
        Console.WriteLine("PASS: transient native bridge replacement is retried without stale data");
    }
    finally { Directory.Delete(temp, true); }
}
static void VerifyWhiteMaskCompositor()
{
    using var lower = new SKBitmap(4, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
    lower.Erase(SKColors.Blue);
    lower.SetPixel(1, 0, SKColors.White);
    using var layer = new SKBitmap(4, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
    layer.Erase(SKColors.Transparent);
    layer.SetPixel(0, 0, SKColors.White);
    var nearWhite = new SKColor(254, 254, 254);
    layer.SetPixel(2, 0, nearWhite);
    layer.SetPixel(3, 0, new SKColor(255, 255, 255, 128));
    using var output = new SKBitmap(8, 2, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(output);
    using var paint = new SKPaint { IsAntialias = false };
    var destination = new SKRect(0, 0, 8, 2);
    WhiteMaskCompositor.Draw(canvas, lower, destination, paint, false);
    WhiteMaskCompositor.Draw(canvas, layer, destination, paint, true);
    canvas.Flush();
    Check(output.GetPixel(0, 0).Alpha == 0 && output.GetPixel(1, 1).Alpha == 0, "explicit white cutout clears lower layer at scaled coordinates");
    Check(output.GetPixel(2, 0) == SKColors.White, "unrelated white clothing stays opaque");
    Check(output.GetPixel(4, 0) == nearWhite, "near-white clothing stays opaque");
    Check(output.GetPixel(6, 0).Alpha == 255, "semi-transparent white is not a cutout");
    WhiteMaskCompositor.Draw(canvas, layer, destination, paint, false);
    canvas.Flush();
    Check(output.GetPixel(0, 0) == SKColors.White, "unmarked white remains opaque and later layers can cover a cutout");
    WhiteMaskCompositor.Draw(canvas, layer, destination, paint, true);
    canvas.Flush();
    using var image = SKImage.FromBitmap(output);
    using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
    using var decoded = SKBitmap.Decode(encoded);
    Check(decoded.GetPixel(0, 0).Alpha == 0 && decoded.GetPixel(2, 0) == SKColors.White, "PNG preserves masked transparency and unrelated white");
    Console.WriteLine("PASS: explicit layer white cutout, scaling, white preservation and PNG alpha roundtrip");
}
static void VerifyCatalogWhiteMask()
{
    string path = Path.Combine(Path.GetTempPath(), "yeguo-mask-thumb-" + Guid.NewGuid().ToString("N") + ".png");
    try
    {
        using (var sprite = new SKBitmap(9, 9, SKColorType.Bgra8888, SKAlphaType.Premul))
        {
            sprite.Erase(SKColors.Blue);
            sprite.SetPixel(4, 4, SKColors.White);
            sprite.SetPixel(3, 4, new SKColor(254, 254, 254));
            using var image = SKImage.FromBitmap(sprite);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, encoded.ToArray());
        }
        foreach (string part in new[] { "clot", "coat", "cset" })
        {
            using var normal = CatalogThumbnailRenderer.Build(path, part, 2, "", 9, 9, useMask: false);
            using var masked = CatalogThumbnailRenderer.Build(path, part, 2, "", 9, 9, useMask: true);
            Check(normal.GetPixel(4, 4) == SKColors.White, "unmarked white thumbnail remains white");
            Check(masked.GetPixel(4, 4).Alpha == 0, "marked thumbnail cutout is transparent");
            Check(masked.GetPixel(3, 4) == new SKColor(254, 254, 254), "near-white detail stays opaque");
            Check(masked.GetPixel(0, 0) == SKColors.Blue, "body color remains opaque");
        }
        Console.WriteLine("PASS: catalog marked clothing thumbnails use white masks without changing unmarked white or near-white");
    }
    finally { File.Delete(path); }
}
static void VerifyExportWhiteMask()
{
    string root = Path.Combine(Path.GetTempPath(), "yeguo-export-mask-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        foreach (var name in new[] { "body.png", "dir3_body.png", "dir7_body.png", "dir3_arm.png", "dir7_arm.png", "dir3_leg.png", "dir7_leg.png" })
        {
            bool large = name == "body.png";
            using var bitmap = new SKBitmap(large ? 100 : 40, large ? 150 : 60, SKColorType.Bgra8888, SKAlphaType.Premul);
            bitmap.Erase(SKColors.Blue);
            bitmap.SetPixel(1, 1, SKColors.White);
            bitmap.SetPixel(2, 1, new SKColor(254, 254, 254));
            bitmap.SetPixel(3, 1, new SKColor(255, 255, 255, 128));
            using var img = SKImage.FromBitmap(bitmap);
            using var png = img.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(root, name), png.ToArray());
        }
        string? Find(string name) => File.Exists(Path.Combine(root, name)) ? Path.Combine(root, name) : null;
        foreach (string part in new[] { "clot", "coat", "cset" })
        {
            using var plain = SKBitmap.Decode(CatalogPngExporter.Create(part, Find).Png);
            using var masked = SKBitmap.Decode(CatalogPngExporter.Create(part, Find, useMask: true).Png);
            foreach (string id in DiyAtlasDraft.RequiredCells(part))
            {
                var cell = DiyAtlasDraft.Cell(id);
                Check(plain.GetPixel(cell.X + 1, cell.Y + 1) == SKColors.White, "unmarked export keeps white");
                Check(masked.GetPixel(cell.X + 1, cell.Y + 1).Alpha == 0, "marked export uses true transparent alpha in " + id);
                Check(masked.GetPixel(cell.X + 2, cell.Y + 1) == new SKColor(254, 254, 254), "export preserves near-white");
                Check(masked.GetPixel(cell.X + 3, cell.Y + 1).Alpha == 128, "export preserves semi-transparent white");
            }
        }
        Console.WriteLine("PASS: marked catalog PNG export converts only explicit opaque-white cutouts across required cells");
    }
    finally { Directory.Delete(root, true); }
}
static void VerifyIndependentActorSex()
{
    var history = new OutfitHistory();
    var current = history.Current.Clone();
    current.Sex = 1;
    current.Slots[5] = 33;
    current.CostumeSexes[5] = 1;
    history.Apply(current);
    var related = new RelatedOutfit
    {
        Name = "test female outfit", Slots = new[] { 2, 3 }, Serials = new[] { 11, 22 }, Sexes = new[] { 2, 2 }
    };
    var next = related.ApplyTo(history.Current, out int conflicts);
    Check(next.Sex == 1 && next.CostumeSexes[2] == 2 && next.CostumeSexes[3] == 2, "female garments do not switch male base model");
    Check(next.Slots[5] == 33 && next.CostumeSexes[5] == 1 && conflicts == 0, "unrelated opposite-sex garment remains equipped");
    Check(history.Apply(next) && history.Undo() && history.Current.Sex == 1 && history.Current.Slots[2] == 0, "outfit undo preserves base model");
    Check(history.Redo() && history.Current.Sex == 1 && history.Current.Slots[2] == 11, "outfit redo preserves base model");
    var female = history.Current.Clone(); female.Sex = 2; history.Apply(female);
    var male = new RelatedOutfit { Name = "test male outfit", Slots = new[] { 0, 1 }, Serials = new[] { 77, 88 }, Sexes = new[] { 1, 1 } };
    next = male.ApplyTo(history.Current, out conflicts);
    Check(next.Sex == 2 && next.CostumeSexes[0] == 1 && next.Slots[2] == 0 && next.Slots[3] == 0 && conflicts == 2, "male full set preserves female base and removes only slot conflicts");
    Console.WriteLine("PASS: related outfit and undo/redo preserve explicitly selected actor sex; opposite-sex items remain equipped");
}
if (args.Contains("--actor-sex")) { VerifyIndependentActorSex(); return; }
if (args.Contains("--white-mask")) { VerifyWhiteMaskCompositor(); VerifyCatalogWhiteMask(); VerifyExportWhiteMask(); return; }
if (args.Contains("--costume-pack")) { CostumePackStoreSmoke.Run(); return; }
if (args.Contains("--bridge-transient-read")) { VerifyBridgeTransientRead(); return; }
if (args.Contains("--partial-diy")) { VerifyPartialDiy(); return; }
// Startup migration fixtures are isolated from the user's real resource directories.
static void VerifyPortableStartup()
{
    string sandbox = Path.Combine(Path.GetTempPath(), "yeguo-startup-" + Guid.NewGuid().ToString("N"));
    try
    {
        string legacy = Path.Combine(sandbox, "old"), current = Path.Combine(sandbox, "new");
        string oldCostume = Path.Combine(legacy, "h5_costumes", "f_clot001");
        Directory.CreateDirectory(oldCostume);
        File.WriteAllText(Path.Combine(oldCostume, "catalog.png"), "local fixture");
        Directory.CreateDirectory(Path.Combine(legacy, "data"));
        File.WriteAllText(Path.Combine(legacy, "data", "h5_costume_index.json"), "old index");
        var reports = new List<(int Done, int Total)>();
        ResourcePaths.SeedPortableDirectory(current, legacy, (done, total) => reports.Add((done, total)));
        string copied = Path.Combine(current, "h5_costumes", "f_clot001", "catalog.png");
        Check(File.ReadAllText(copied) == "local fixture", "legacy cache migrated");
        Check(File.Exists(Path.Combine(oldCostume, "catalog.png")), "original cache retained");
        Check(reports.Count >= 2 && reports[^1].Done == reports[^1].Total, "copy progress completed");
        File.WriteAllText(copied, "new user edit");
        reports.Clear();
        ResourcePaths.SeedPortableDirectory(current, legacy, (done, total) => reports.Add((done, total)));
        Check(File.ReadAllText(copied) == "new user edit" && reports.Count == 0, "existing cache not overwritten or recopied");
        string empty = Path.Combine(sandbox, "empty");
        ResourcePaths.SeedPortableDirectory(empty, Path.Combine(sandbox, "missing"));
        Check(Directory.Exists(empty) && !Directory.EnumerateFileSystemEntries(empty).Any(), "missing both directories creates clean cache");
        string partial = Path.Combine(sandbox, "partial", "h5_costumes");
        Directory.CreateDirectory(partial);
        Check(ResourcePaths.TryRestoreCostumeDirectory(Path.Combine(legacy, "h5_costumes"), partial, "f_clot001"), "missing costume restored locally");
        Check(File.ReadAllText(Path.Combine(partial, "f_clot001", "catalog.png")) == "local fixture", "restored costume byte contents");
        Console.WriteLine("PASS: first-run local cache migration, real progress, existing cache preservation, no-cache startup");
    }
    finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true); }
}
static void VerifyShareBlueprint()
{
    var alphabets = new[] { BlueprintCodec.ShareAnimals, BlueprintCodec.ShareActions, BlueprintCodec.ShareObjects };
    Check(alphabets.Select(x => x.Length).SequenceEqual(new[] { 32, 32, 64 }) &&
        alphabets.All(x => x.Distinct().Count() == x.Length && x.All(c => c >= '\u4e00' && c <= '\u9fff')), "positional dictionaries fixed and unique");
    var original = new OutfitState { Slots = new[] { 1001, 2056, 0, 3012, 0, 6021, 0, 0, 0, 0 } };
    var first = BlueprintCodec.FormatShare(original, includeVariants: false);
    Check(first == "椰果：狐嚼星鸦舔锅鼠煮石虾啃书驴弹床兔喝壶" && first == BlueprintCodec.FormatShare(original, includeVariants: false), "deterministic reference vector");
    Check(BlueprintCodec.TryParse(first, out var decoded) && decoded.SequenceEqual(original.Slots), "short code round trip");
    Check(BlueprintCodec.TryParse("  " + first + "\r\n", out decoded) && decoded.SequenceEqual(original.Slots), "clipboard trim");
    Check(BlueprintCodec.TryParse(first.Replace('：', ':'), out decoded) && decoded.SequenceEqual(original.Slots), "ASCII colon");
    Check(BlueprintCodec.Format(original) == "1001,2056,0,3012,0,6021,0,0,0,0", "stable plain format");
    Check(BlueprintCodec.TryParse(BlueprintCodec.Format(original), out decoded) && decoded.SequenceEqual(original.Slots), "legacy plain import");
    var max = new OutfitState { Slots = Enumerable.Repeat(int.MaxValue, 10).ToArray() };
    var longest = BlueprintCodec.FormatShare(max, includeVariants: false);
    Check(longest == "椰果：驴砸云象扔鞋熊嚼姜虎扛雨马砸船鱼晃鞋蜂叼糕驴抱叶狗敲纸猴晃葱狼叼花马骑毯鱼挖床猪扔糖驴吞花象扛豆猴砸盆狐吹月龟嚼锣鱼扛伞蝶挖纸鸡弹桥象叼墙鹿骑杯狐挖橘猫弹糖鹿舔树" && longest.Length == 84 && BlueprintCodec.TryParse(longest, out decoded) && decoded.SequenceEqual(max.Slots), "max reference");
    var empty = new OutfitState();
    var shortest = BlueprintCodec.FormatShare(empty, includeVariants: false);
    Check(shortest == "椰果：蟹拍星兔挖葱" && shortest.Length == 9 && BlueprintCodec.TryParse(shortest, out decoded) && decoded.SequenceEqual(empty.Slots), "empty reference");
    var boundaries = new[] { 1, 127, 128, 16383, 16384, 2097151, 2097152, 268435455, 268435456, int.MaxValue };
    for (int mask = 0; mask < 1024; mask++)
    {
        var state = new OutfitState { Slots = Enumerable.Range(0, 10)
            .Select(i => (mask & (1 << i)) == 0 ? 0 : boundaries[i]).ToArray() };
        var encoded = BlueprintCodec.FormatShare(state, includeVariants: false);
        Check(BlueprintCodec.TryParse(encoded, out decoded) && decoded.SequenceEqual(state.Slots) &&
            encoded == BlueprintCodec.FormatShare(state, includeVariants: false), "all masks and varint boundaries");
    }
    for (int i = BlueprintCodec.SharePrefix.Length; i < first.Length; i++)
    {
        var changed = first.ToCharArray();
        var alphabet = alphabets[(i - BlueprintCodec.SharePrefix.Length) % 3];
        int ordinal = alphabet.IndexOf(changed[i]);
        changed[i] = alphabet[ordinal ^ 1];
        Check(!BlueprintCodec.TryParse(new string(changed), out decoded) && decoded.Length == 0, "single-symbol corruption rejected");
    }
    Check(!BlueprintCodec.TryParse(first[..^1], out _), "reject truncated");
    Check(!BlueprintCodec.TryParse(first + "猫吃月", out _), "reject appended");
    Check(!BlueprintCodec.TryParse(first + "A", out _), "reject foreign character");
    Check(!BlueprintCodec.TryParse(BlueprintCodec.SharePrefix + new string('椰', 1000), out _), "reject oversized");
    Check(!BlueprintCodec.TryParse(new string('椰', 672), out _) &&
        !BlueprintCodec.TryParse("椰果童话：蓝雀慢慢绘红灯。", out _), "removed previous protocols");
    Check(BlueprintCodec.TryParse("Dress 12345 1,2,3,4,5,6,7,8,9,10", out _), "legacy Dress import");
    var four = new OutfitState { Slots = new[] { 0, 1, 1, 1, 0, 1, 0, 0, 0, 0 } };
    Check(BlueprintCodec.FormatShare(four, includeVariants: false) == "椰果：狐丢星狗舔盆鸦弹书鱼敲豆" && BlueprintCodec.TryParse("椰果：狐丢星狗舔盆鸦弹书鱼敲豆", out decoded) && decoded.SequenceEqual(four.Slots), "four-slot reference");
    var odd = new OutfitState { Slots = new[] { 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 } };
    Check(BlueprintCodec.FormatShare(odd, includeVariants: false) == "椰果：蟹咬星狗嚼笔马抱月" && BlueprintCodec.TryParse("椰果：蟹咬星狗嚼笔马抱月", out decoded) && decoded.SequenceEqual(odd.Slots), "odd packet reference");
    Check(!BlueprintCodec.TryParse("椰果：蟹咬星狗嚼笔马抱月"[..^1] + "星", out _), "nonzero padding rejected");
    Check(!BlueprintCodec.TryParse("椰果：谴奔洁胁宪涎", out _), "previous short alphabet removed");
    Console.WriteLine("FOUR: " + BlueprintCodec.FormatShare(four, includeVariants: false));
    Console.WriteLine("PASS: YGS2 absurd phrases, all masks, boundary IDs, deterministic reference vectors, corruption rejection and plain import.");
    Console.WriteLine("SAMPLE: " + first + " LENGTH=" + first.Length);
    Console.WriteLine("EMPTY: " + shortest + " LENGTH=" + shortest.Length);
}

VerifyShareBlueprint();
static void VerifyBlueprintVariants()
{
    var boundaries = new[] { 1, 127, 128, 16383, 16384, 2097151, 2097152, 268435455, 268435456, int.MaxValue };
    for (int mask = 0; mask < 1024; mask++)
    {
        var original = new OutfitState
        {
            Sex = 1,
            Slots = Enumerable.Range(0, 10).Select(i => (mask & (1 << i)) == 0 ? 0 : boundaries[i]).ToArray(),
            CostumeSexes = Enumerable.Range(0, 10).Select(i => (mask & (1 << i)) == 0 ? 0 : i % 3).ToArray()
        };
        var share = BlueprintCodec.FormatShare(original);
        Check(BlueprintCodec.TryParse(share, out var ids, out var variants) && variants != null &&
              ids.SequenceEqual(original.Slots) && variants.SequenceEqual(original.CostumeSexes), "v3 preserves exact slots and variants");
        var female = original.Clone();
        female.Sex = 2;
        Check(BlueprintCodec.FormatShare(female) == share, "share is independent of model sex");
        Check(BlueprintCodec.TryParse(BlueprintCodec.FormatShare(original, includeVariants: false), out ids, out variants) &&
              variants == null && ids.SequenceEqual(original.Slots), "legacy share remains readable and distinguished");
    }
    var sample = new OutfitState { Slots = new[] { 0, 1, 9, 9, 0, 0, 0, 0, 0, 0 }, CostumeSexes = new[] { 0, 0, 1, 2, 0, 0, 0, 0, 0, 0 } };
    var text = BlueprintCodec.FormatShare(sample);
    Check(BlueprintCodec.TryParse(text, out _, out var sexes) && sexes!.SequenceEqual(sample.CostumeSexes), "shared and different-sex same serial stay distinct");
    Check(!BlueprintCodec.TryParse(text[..^1], out _, out _), "new code truncation rejected");
    Check(BlueprintCodec.TryParse(BlueprintCodec.Format(sample), out _, out sexes) && sexes == null, "plain legacy code has no variants");
    Console.WriteLine("PASS: v3 blueprint preserves shared/male/female variants independently of model sex; legacy codes remain readable");
}
VerifyBlueprintVariants();
if (args.Contains("--blueprint-only")) return;

// Regression for arbitrarily sized garment-like PNG names and reference imports.
static void VerifyFreeImageImport()
{
    string dir = Path.Combine(Path.GetTempPath(), "yeguo-image-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try {
        string source = Path.Combine(dir, "f_clot123.png");
        using var bitmap = new SKBitmap(100, 500);
        bitmap.Erase(new SKColor(31, 65, 123, 255));
        bitmap.SetPixel(0, 0, SKColors.Transparent);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(source, png.ToArray());
        var ordinary = StudioAssetImporter.Prepare(source, dir);
        Check(!ordinary.IsTemplate && File.ReadAllBytes(ordinary.Path).SequenceEqual(png.ToArray()), "100x500 garment-named PNG remains a lossless ordinary image");
        var classified = StudioAssetImporter.Prepare(source, dir, "Upper", "clot", 2);
        Check(!classified.IsTemplate, "non-atlas catalog image stays editable without mapping");
        using var jpg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        string jpeg = Path.Combine(dir, "test.jpg"); File.WriteAllBytes(jpeg, jpg.ToArray());
        var converted = StudioAssetImporter.Prepare(jpeg, dir);
        using var decoded = SKBitmap.Decode(converted.Path);
        Check(!converted.IsTemplate && decoded.Width == 100 && decoded.Height == 500, "JPEG opens as original-size PNG");
        var reference = StudioAssetImporter.PrepareReference(source, dir, 2);
        byte[] bytes = File.ReadAllBytes(reference.Path);
        Check(BitConverter.ToUInt16(bytes, 4) == 0xA5E0 && BitConverter.ToUInt16(bytes, 8) == 100 &&
            BitConverter.ToUInt16(bytes, 10) == 500 && BitConverter.ToUInt16(bytes, 134) == 3, "reference uses exact canvas with 3 chunks");
        int layers = 0, cels = 0;
        for (int at = 144; at < bytes.Length;) {
            int len = BitConverter.ToInt32(bytes, at);
            ushort type = BitConverter.ToUInt16(bytes, at + 4);
            byte[] body = bytes.AsSpan(at + 6, len - 6).ToArray();
            if (type == 0x2004) {
                Check(BitConverter.ToUInt16(body, 0) == (layers == 0 ? 1 : 3), "locked reference and editable paint layer");
                layers++;
            } else if (type == 0x2005) {
                Check(BitConverter.ToUInt16(body, 0) == 0, "pixels on bottom reference");
                using var pixels = StudioActorPose.DecodeCel(body);
                Check(pixels.Pixels.SequenceEqual(bitmap.Pixels), "reference preserves exact pixels and transparency");
                cels++;
            }
            at += len;
        }
        Check(layers == 2 && cels == 1 && !reference.IsTemplate && !File.Exists(Path.ChangeExtension(reference.Path, ".yeguo.json")), "independent base image with ordinary drawing layer");
        Console.WriteLine("PASS: 100x500 garment PNG, classified fallback, JPEG and locked reference layers");
    } finally { Directory.Delete(dir, true); }
}
static void VerifyImportPerformance()
{
    string temp = Path.Combine(Path.GetTempPath(), "yeguo-import-perf-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try {
        using var bmp = new SKBitmap(240, 250);
        var random = new Random(46);
        for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++)
            bmp.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
        var old = new byte[bmp.Width * bmp.Height * 4];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int iteration = 0; iteration < 16; iteration++)
            for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) {
                var c = bmp.GetPixel(x, y); int i = (y * bmp.Width + x) * 4;
                old[i] = c.Red; old[i + 1] = c.Green; old[i + 2] = c.Blue; old[i + 3] = c.Alpha;
            }
        double oldMs = watch.Elapsed.TotalMilliseconds;
        byte[] bulk = Array.Empty<byte>(); watch.Restart();
        for (int i = 0; i < 16; i++) bulk = StudioActorPose.ReadRgba(bmp);
        double bulkMs = watch.Elapsed.TotalMilliseconds;
        Check(old.SequenceEqual(bulk), "bulk extraction preserves RGBA including translucent pixels");
        byte[] header = new byte[20]; BitConverter.GetBytes((ushort)2).CopyTo(header, 7);
        using var decoded = StudioActorPose.DecodeCel(StudioActorPose.EncodeCel(header, bmp));
        using var expectedDecode = new SKBitmap(bmp.Width, bmp.Height);
        for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) {
            int i = (y * bmp.Width + x) * 4; expectedDecode.SetPixel(x,y,new SKColor(old[i],old[i+1],old[i+2],old[i+3]));
        }
        Check(decoded.Pixels.SequenceEqual(expectedDecode.Pixels), "bulk cel decode matches old pixel conversion");
        Console.WriteLine($"PASS: exact pixel transfer; old {oldMs:F1} ms; bulk {bulkMs:F1} ms (16 canvases)");
        string root = Directory.GetCurrentDirectory();
        // Local packaged reference fixture; no live resources or user projects.
        foreach (string rel in new[] { "Assets/ActorBase", "Assets/ActorDirections", "Assets/ActionPoseReference", "Tools/PicaTemplate/output" }) {
            string dst = Path.Combine(temp, rel); Directory.CreateDirectory(dst);
            foreach (string file in Directory.GetFiles(Path.Combine(root, rel)))
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
        }
        Directory.CreateDirectory(Path.Combine(temp,"data"));
        File.WriteAllText(Path.Combine(temp,"data","h5_costume_index.json"), "{}");
        Environment.SetEnvironmentVariable("YEGUO_ASSET_ROOT",temp);
        using var atlas = new SKBitmap(700,840);
        atlas.Erase(SKColors.Transparent);
        for (int row = 0; row < 14; row++)
            for (int x = 10; x < 680; x += 40)
                for (int y = row * 60 + 20; y < row * 60 + 35; y++)
                    atlas.SetPixel(x,y, new SKColor(190,120,80,255));
        string png = Path.Combine(temp,"f_cset999.png");
        using (var image = SKImage.FromBitmap(atlas))
        using (var encoded = image.Encode(SKEncodedImageFormat.Png,100)) File.WriteAllBytes(png,encoded.ToArray());
        byte[] original = File.ReadAllBytes(png);
        watch.Restart();
        var imported = StudioAssetImporter.Prepare(png,temp,"Synthetic", "cset", 2);
        double importMs = watch.Elapsed.TotalMilliseconds;
        Check(imported.IsTemplate && original.SequenceEqual(File.ReadAllBytes(png)), "classified import keeps original");
        using var meta = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(imported.Path, ".yeguo.json")));
        Check(meta.RootElement.GetProperty("poseFrames").GetArrayLength() == 36 &&
            meta.RootElement.GetProperty("actorPoseReferenceVersion").GetInt32() == 1, "all 36 action frames and references generated");
        byte[] ase = File.ReadAllBytes(imported.Path);
        Check(BitConverter.ToUInt16(ase,6)==37, "37 editable frames");
        var layers = meta.RootElement.GetProperty("layers").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
        var portraitNames = meta.RootElement.GetProperty("regions").EnumerateArray()
            .Where(r => r.GetProperty("source")[2].GetInt32() == 100 && r.GetProperty("source")[3].GetInt32() == 150)
            .Select(r => r.GetProperty("name").GetString()).ToHashSet();
        var portraitIds = layers.Select((n,i) => (n,i)).Where(x => portraitNames.Contains(x.n)).Select(x => x.i).ToHashSet();
        Check(portraitIds.Count > 0, "mapped portrait layers exist");
        int offset = 128, linked = 0, independent = 0;
        for (int frame = 0; frame < 37; frame++) {
            int end = offset + BitConverter.ToInt32(ase,offset), layerIndex = 0;
            for (int c = offset + 16; c < end; c += BitConverter.ToInt32(ase,c)) {
                ushort type = BitConverter.ToUInt16(ase,c+4);
                if (type == 0x2004) {
                    if (portraitIds.Contains(layerIndex)) Check((BitConverter.ToUInt16(ase,c+6) & 16) != 0, "static portrait prefers linked new cels");
                    layerIndex++;
                }
                if (type != 0x2005) continue;
                int layer = BitConverter.ToUInt16(ase,c+6), celType = BitConverter.ToUInt16(ase,c+13);
                if (portraitIds.Contains(layer) && frame > 0) {
                    Check(celType == 1 && BitConverter.ToUInt16(ase,c+22) == 0, "every action portrait shares frame zero");
                    linked++;
                } else {
                    Check(celType == 2, "small actions and original portrait frame remain independently editable");
                    if (frame > 0) independent++;
                }
            }
            offset = end;
        }
        Check(linked == 36 * portraitIds.Count && independent > 0, "all linked portrait cels and independent poses present");
        StudioPoseImporter.SharePortraitCels(imported.Path);
        Check(ase.SequenceEqual(File.ReadAllBytes(imported.Path)), "reopening already shared project is idempotent");
        Console.WriteLine($"PASS: {linked} shared portrait cels, {independent} independent action/reference cels; 37 frames {importMs:F1} ms");
    } finally { Directory.Delete(temp,true); }
}
if (args.Contains("--import-performance")) { VerifyImportPerformance(); return; }
if (args.Contains("--free-image-import")) { VerifyFreeImageImport(); return; }
VerifyFreeImageImport();
VerifyPortableStartup();
CostumePackStoreSmoke.Run();
static void VerifyPortablePaths()
{
    string project = Path.Combine(PortableData.Projects, "sample.ase");
    Check(PortableData.StoreProjectPath(project) == "sample.ase", "internal project path stored relative");
    Check(PortableData.ResolveProjectPath("sample.ase") == project, "project path resolves under portable app");
    Check(StoragePreferences.Resolve("UserData/Resources", "") == PortableData.DefaultResources, "portable resource override");
    Check(StoragePreferences.FilePath == Path.Combine(PortableData.Settings, "storage.json"), "settings stored locally");
    Check(PortableData.Wardrobe.StartsWith(PortableData.Root + Path.DirectorySeparatorChar) &&
        PortableData.Favorites.StartsWith(PortableData.Root + Path.DirectorySeparatorChar), "wardrobe and favorites portable");
    Console.WriteLine("PASS: portable paths and relative recent-project references");
}
VerifyPortablePaths();
static void VerifyEmbeddedSessionLifecycle()
{
    string root = Path.Combine(Path.GetTempPath(), "yeguo-session-cleanup-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        string active = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(active);
        File.WriteAllText(Path.Combine(active, "layers.txt"), "active project");
        File.WriteAllText(Path.Combine(active, "owner.pid"), "101");
        File.WriteAllText(Path.Combine(active, "editor.pid"), "202");
        Directory.CreateDirectory(Path.Combine(active, "snapshot-1"));

        string stale = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "layers.txt"), "stale project");
        File.WriteAllText(Path.Combine(stale, "owner.pid"), "303");

        string legacy = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "layers.txt"), "legacy project");

        string unverifiable = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unverifiable);
        File.WriteAllText(Path.Combine(unverifiable, "layers.txt"), "unverifiable project");
        File.WriteAllText(Path.Combine(unverifiable, "owner.pid"), "not-a-pid");

        string recovery = Path.Combine(root, "20261022-234334-97312");
        Directory.CreateDirectory(recovery);
        File.WriteAllText(Path.Combine(recovery, "pid"), "97312");
        File.WriteAllText(Path.Combine(recovery, "ver"), "native recovery");

        string unrelated = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unrelated);
        File.WriteAllText(Path.Combine(unrelated, "notes.txt"), "not a bridge session");

        int removed = ResourcePaths.CleanupStaleEmbeddedSessions(root, pid => pid == 202);
        Check(removed == 1, "dead PID-owned bridge sessions are removed");
        Check(Directory.Exists(active), "live detached/native editor session is preserved");
        Check(!Directory.Exists(stale) && Directory.Exists(legacy), "markerless legacy sessions are preserved until explicitly verified");
        Check(Directory.Exists(unverifiable), "unreadable process markers fail closed");
        Check(Directory.Exists(recovery), "LibreSprite native recovery sessions are not touched by bridge cleanup");
        Check(Directory.Exists(unrelated), "unmarked non-session directories are preserved");
        Check(ResourcePaths.TryDeleteEmbeddedSession(active, root), "completed owned bridge session can be removed");
        Check(!ResourcePaths.TryDeleteEmbeddedSession(recovery, root), "native recovery directory cannot be removed as a bridge session");
        Check(!ResourcePaths.TryDeleteEmbeddedSession(legacy, root), "markerless legacy session is not auto-classified as safe to delete");
        Console.WriteLine("PASS: bridge session PID ownership, detached-process preservation, stale cleanup, native recovery isolation");
    }
    finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
VerifyEmbeddedSessionLifecycle();
static void VerifyManagedCache()
{
    string root = Path.Combine(Path.GetTempPath(), "yeguo-managed-cache-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        string active = Path.Combine(root, "101-" + Guid.NewGuid().ToString("N"));
        string stale = Path.Combine(root, "303-" + Guid.NewGuid().ToString("N"));
        string unknown = Path.Combine(root, "user-work");
        foreach (string path in new[] { active, stale, unknown })
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "sample.txt"), "123");
        }
        Check(ManagedCache.Size(root) == 9, "cache occupancy");
        Check(ManagedCache.ClearTemporary(root, pid => pid == 101) == 1, "only stale temporary directory cleared");
        Check(Directory.Exists(active) && Directory.Exists(unknown) && !Directory.Exists(stale), "active and unknown data protected");
        bool rejected = false;
        try { StoragePreferences.NewDestination(root, "user-work"); } catch (IOException) { rejected = true; }
        Check(rejected, "existing target rejected");
        Check(StoragePreferences.NewDestination(root, "fresh") == Path.Combine(root, "fresh"), "new target accepted");
        Console.WriteLine("PASS: managed cache occupancy, safe cleanup, destination validation");
    }
    finally { Directory.Delete(root, true); }
}
VerifyManagedCache();
// A stale/bundled URL must never establish live availability or a current MD5.
static void VerifyOfficialManifest()
{
    var items = Newtonsoft.Json.Linq.JArray.Parse("""
      [{"part":"clot","sex":2,"serial":1,"logical":"actorCostume/girl/f_clot001.zip","url":"https://old.invalid/stale.zip"},
       {"part":"clot","sex":2,"serial":2,"logical":"actorCostume/girl/f_clot002.zip","url":"https://old.invalid/stale2.zip"},
       {"part":"clot","sex":2,"serial":3,"logical":"player:local","url":"https://old.invalid/player.zip"}]
      """);
    string fixture = Path.Combine(Path.GetTempPath(), "yeguo-official-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(fixture);
    try
    {
        string zip = Path.Combine(fixture, "asset.zip");
        byte[] contents = System.Text.Encoding.UTF8.GetBytes("official mock ZIP");
        string hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(contents)).ToLowerInvariant();
        var manifest = new Dictionary<string,string> { ["actorCostume/girl/f_clot001.zip"] = hash };
        var snapshot = OfficialResourceSnapshot.FromLiveManifest("resource_list_test_live.txt", items, new Newtonsoft.Json.Linq.JObject(), manifest, new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc));
        Check(snapshot.CanDownload("f_clot001") && !snapshot.CanDownload("f_clot002") && !snapshot.CanDownload("f_clot003"), "only live official manifest determines downloadability");
        Check(snapshot.TryGet("f_clot001", out var record) && record!.Url.EndsWith(hash + "_f_clot001.zip") && !record.Url.Contains("old.invalid"), "URL built from verified manifest digest");
        Check(OfficialResourceSnapshot.Inspect(record!, fixture, zip) == OfficialCacheStatus.MissingArchive, "missing ZIP");
        File.WriteAllText(zip, "outdated ZIP");
        Check(OfficialResourceSnapshot.Inspect(record!, fixture, zip) == OfficialCacheStatus.OutdatedArchive, "hash mismatch is outdated, not missing");
        File.WriteAllBytes(zip, contents);
        Check(OfficialResourceSnapshot.Inspect(record!, fixture, zip) == OfficialCacheStatus.MissingPreview, "matching ZIP can be repaired without download");
        Check(File.ReadAllText(Path.Combine(fixture, "source_hash.txt")) == hash,
            "a successfully rehashed archive receives a persistent verification stamp");
        File.WriteAllText(Path.Combine(fixture, "catalog.png"), "preview");
        Check(OfficialResourceSnapshot.Inspect(record!, fixture, zip) == OfficialCacheStatus.Complete, "verified cache complete");
        File.WriteAllText(Path.Combine(fixture, "player_override.flag"), "custom");
        Check(OfficialResourceSnapshot.Inspect(record!, fixture, zip) == OfficialCacheStatus.PlayerOverride, "player override preserved");
        string cache = Path.Combine(fixture, "costumes");
        string official = Path.Combine(cache, "f_clot001");
        Directory.CreateDirectory(official);
        string archive = Path.Combine(official, "asset.zip");
        File.WriteAllBytes(archive, contents);
        File.WriteAllText(Path.Combine(official, "catalog.png"), "preview");
        string playerFlag = Path.Combine(official, "player_override.flag");
        File.WriteAllText(playerFlag, "custom");
        Check(ManagedCache.ClearOfficialZipArchives(cache, snapshot) == 0 && File.Exists(archive), "player archive protected");
        File.Delete(playerFlag);
        File.WriteAllText(archive, "modified local archive");
        Check(ManagedCache.ClearOfficialZipArchives(cache, snapshot) == 0 && File.Exists(archive), "unverified archive protected");
        File.WriteAllBytes(archive, contents);
        Check(ManagedCache.ClearOfficialZipArchives(cache, snapshot) == 1 && !File.Exists(archive) &&
            File.Exists(Path.Combine(official, "catalog.png")), "only verified official ZIP removed; preview preserved");
        Check(OfficialResourceSnapshot.Inspect(record!, official, archive) == OfficialCacheStatus.Complete,
            "deliberately pruned archive remains valid for ordinary audit");
        Check(OfficialResourceSnapshot.Inspect(record!, official, archive, requireArchive: true) == OfficialCacheStatus.MissingArchive,
            "full import needs original archive");
        Check(OfficialResourceSnapshot.Inspect(record! with { Hash = new string('0', 32) }, official, archive) == OfficialCacheStatus.OutdatedArchive,
            "pruned preview invalidated by newer official hash");
        string cachedPath = Path.Combine(fixture, "snapshot.json"), statePath = Path.Combine(fixture, "state.json"),
            errorPath = Path.Combine(fixture, "error.txt");
        var now = snapshot.VerifiedUtc;
        snapshot.SaveCache(cachedPath);
        var restored = OfficialResourceSnapshot.TryLoadCache(cachedPath);
        Check(restored != null && restored.CanDownload("f_clot001") && !restored.CanDownload("f_clot002"), "official cache round trip without bundled index");
        Check(restored!.VerifiedUtc == now && restored.IsFresh(now.AddHours(23)) && !restored.IsFresh(now.AddHours(24)), "snapshot expiry does not extend on read");
        Check(ResourceStartupChecker.ShouldCheck(true, false, restored, statePath, errorPath, now), "first successful full audit still required");
        void StateText(int missing = 0, int failed = 0, bool fullAudit = true) => File.WriteAllText(statePath,
            Newtonsoft.Json.JsonConvert.SerializeObject(new { manifest = snapshot.ManifestName, checkedAt = now, uniqueCostumes = snapshot.Count,
                checkOnly = true, fullAudit, failed, missing, outdated = 0, preview = 0 }));
        StateText(fullAudit: false);
        Check(!ResourceStartupChecker.CanReuseFullAudit(restored, false, statePath, now.AddMinutes(1)),
            "version-only check does not count as a full local audit");
        StateText();
        Check(!ResourceStartupChecker.ShouldCheck(true, false, restored, statePath, errorPath, now.AddHours(23)), "fresh official snapshot skips startup entirely");
        Check(ResourceStartupChecker.ShouldCheck(true, false, restored, statePath, errorPath, now.AddHours(24)), "daily lightweight version check due");
        Check(ResourceStartupChecker.CanReuseFullAudit(restored, false, statePath, now.AddDays(6)), "unchanged version reuses recent full audit");
        Check(!ResourceStartupChecker.CanReuseFullAudit(restored, false, statePath, now.AddDays(7)), "weekly full audit due");
        Check(!ResourceStartupChecker.ShouldCheck(false, true, null, statePath, errorPath, now.AddDays(7)), "disabled automatic checks stay disabled");
        StateText(missing: 1);
        Check(ResourceStartupChecker.ShouldCheck(true, true, restored, statePath, errorPath, now.AddMinutes(1)), "enable auto download triggers known repair");
        StateText(failed: 1);
        Check(!ResourceStartupChecker.ShouldCheck(true, false, restored, statePath, errorPath, now.AddMinutes(10)), "partial failure retry cooldown");
        Check(ResourceStartupChecker.ShouldCheck(true, false, restored, statePath, errorPath, now.AddHours(2)), "partial failure retry after cooldown");
        File.WriteAllText(errorPath, "network failed");
        File.SetLastWriteTimeUtc(errorPath, now);
        Check(!ResourceStartupChecker.ShouldCheck(true, false, null, statePath, errorPath, now.AddMinutes(30)), "network failure retry cooldown");
        Check(ResourceStartupChecker.ShouldCheck(true, false, null, statePath, errorPath, now.AddHours(2)), "network retry after cooldown");
        File.WriteAllText(cachedPath, File.ReadAllText(cachedPath).Replace("web.picatown.com", "old.invalid"));
        Check(OfficialResourceSnapshot.TryLoadCache(cachedPath) == null, "cached arbitrary URL rejected");
        Console.WriteLine("PASS: live manifest authority, ZIP/hash/preview classification, user override, verified snapshot persistence, daily version probe/weekly audit, failure cooldown");
    }
    finally { Directory.Delete(fixture, true); }
}
VerifyOfficialManifest();
if (args.Contains("--resource-startup-only")) return;
CatalogPngRoundtripVerification.Run();

// Every migrated tool must use precisely the original skin pixels, including alpha.
string skinDirectory=Path.Combine(Directory.GetCurrentDirectory(),"ThirdParty","LibreSprite","data","skins","default");
using (var atlas=new LibreSpriteSkinAtlas(skinDirectory))
using (var sheet=SKBitmap.Decode(Path.Combine(skinDirectory,"sheet.png"))) {
    var skin=System.Xml.Linq.XDocument.Load(Path.Combine(skinDirectory,"skin.xml"));
    foreach (var tool in skin.Root!.Element("tools")!.Elements("tool")) {
        string id=(string)tool.Attribute("id")!;
        using var icon=atlas.Read("tool:"+id);
        int x=(int)tool.Attribute("x")!,y=(int)tool.Attribute("y")!;
        Check(icon.Width==(int)tool.Attribute("w")! && icon.Height==(int)tool.Attribute("h")!,"native icon dimensions preserved: "+id);
        for (int iy=0;iy<icon.Height;iy++) for (int ix=0;ix<icon.Width;ix++) Check(icon.GetPixel(ix,iy)==sheet.GetPixel(x+ix,y+iy),"native icon RGBA preserved: "+id);
    }
    foreach (string id in new[] {"ani_first","ani_previous","ani_play","ani_stop","ani_next","ani_last","timeline_open_eye_normal","timeline_closed_eye_normal","timeline_open_padlock_normal","timeline_closed_padlock_normal","timeline_keyframe_normal","timeline_empty_frame_normal"}) {
        using var icon=atlas.Read("part:"+id); Check(icon.Pixels.Any(x=>x.Alpha>0),"native control icon is not empty: "+id);
    }
    bool rejected=false; try {using var missing=atlas.Read("tool:not-an-icon");} catch (InvalidDataException) {rejected=true;}
    Check(rejected,"unknown icon does not silently substitute another tool");
}
Console.WriteLine("PASS: original LibreSprite tool/control icons, exact RGBA and dimensions");
var bundledPresets=StudioPalettePresets.Load(Path.Combine(ResourceLocator.SourceRoot,"ThirdParty","LibreSprite","data","palettes"));
Check(bundledPresets.Length==38,"all bundled palette presets remain available");
Check(bundledPresets.Select(x=>x.Id).Distinct().Count()==38,"unique palette preset identities");
var db16Preset=bundledPresets.Single(x=>x.Id=="db16");
Check(db16Preset.Colors.Length==16 && db16Preset.Colors[0]=="#140C1C","DB16 preview matches native GPL source");
Console.WriteLine("PASS: all 38 bundled GPL presets and DB16 exact color preview");
// Renaming or swapping paint-layer names must preserve all atlas region associations.
string mappingTest = Path.Combine(Path.GetTempPath(), "yeguo-layer-map-" + Guid.NewGuid().ToString("N") + ".json");
try {
    const string original = """{"layers":[{"name":"参考","export":false},{"name":"前面","export":true},{"name":"后面","export":true}],"regions":[{"name":"前面","source":[1,2,3,4]},{"name":"后面","source":[5,6,7,8]}]}""";
    File.WriteAllText(mappingTest, original);
    Check(StudioLayerManifest.Update(mappingTest, new[] { (0,"后面"), (1,"前面") }), "simultaneous rename swap updates once");
    using var updated = System.Text.Json.JsonDocument.Parse(File.ReadAllText(mappingTest));
    var regions = updated.RootElement.GetProperty("regions");
    Check(regions[0].GetProperty("name").GetString()=="后面" && regions[1].GetProperty("name").GetString()=="前面", "rename does not cascade or swap region geometry");
    Check(regions[0].GetProperty("source")[0].GetInt32()==1, "layer rename preserves source coordinates");
    Check(!StudioLayerManifest.Update(mappingTest,new[] {(0,"后面"),(1,"前面")}), "unchanged layer bindings never rewrite metadata");
    string before = File.ReadAllText(mappingTest);
    bool rejected = false;
    try { StudioLayerManifest.Update(mappingTest,new[] {(0,"重复"),(1,"重复")}); } catch (InvalidDataException) { rejected=true; }
    Check(rejected && File.ReadAllText(mappingTest)==before, "duplicate names rejected without damaging export metadata");
    rejected = false;
    try { StudioLayerManifest.Update(mappingTest,new[] {(0,"前面")}); } catch (InvalidDataException) { rejected=true; }
    Check(rejected && File.ReadAllText(mappingTest)==before, "missing paint layer rejected without rewriting metadata");
    Console.WriteLine("PASS: live layer rename, region preservation, duplicate/missing-layer protection");
} finally { File.Delete(mappingTest); }
// Cached manifest validation must avoid repeated JSON reads, but still observe external changes.
string cacheTest = Path.Combine(Path.GetTempPath(), "yeguo-layer-cache-" + Guid.NewGuid().ToString("N") + ".json");
try {
    const string source = """{"layers":[{"name":"Front","export":true},{"name":"Back","export":true}],"regions":[{"name":"Front"},{"name":"Back"}]}""";
    var unchanged = new[] { (0, "Front"), (1, "Back") };
    File.WriteAllText(cacheTest, source);
    Check(!StudioLayerManifest.Update(cacheTest, unchanged), "initial unchanged manifest validation");
    using (var held = new FileStream(cacheTest, FileMode.Open, FileAccess.Read, FileShare.None))
        Check(!StudioLayerManifest.Update(cacheTest, unchanged), "unchanged bindings use cache without reopening JSON");
    File.WriteAllText(cacheTest, source.Replace("Front", "Changed") + " ");
    Check(StudioLayerManifest.Update(cacheTest, unchanged), "external manifest change invalidates cached names");
    using var restored = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cacheTest));
    Check(restored.RootElement.GetProperty("regions")[0].GetProperty("name").GetString() == "Front", "external mapping rename repaired with original geometry association");
    bool rejected = false;
    try { StudioLayerManifest.Update(cacheTest, new[] { (0, "Duplicate"), (1, "Duplicate") }); }
    catch (InvalidDataException) { rejected = true; }
    Check(rejected, "cached success never bypasses changed invalid binding validation");
} finally { File.Delete(cacheTest); }
Console.WriteLine("PASS: bounded layer manifest cache skips unchanged JSON and observes external changes");
// Beginner course must explain every official ten-slot material and every step.
foreach (string part in DiyGarmentLibrary.Parts)
{
    for (int stage = 0; stage < BeginnerStudyGuide.StageCount; stage++)
    {
        var lesson = BeginnerStudyGuide.Get(part, stage);
        Check(lesson.Index == stage && !string.IsNullOrWhiteSpace(lesson.Body) &&
            !string.IsNullOrWhiteSpace(lesson.Task) && !string.IsNullOrWhiteSpace(lesson.Tip),
            "beginner course has specific instructions for " + part + " stage " + stage);
    }
    Check(BeginnerStudyGuide.PartName(part) != "服装",
        "course names each supported costume type");
}
Check(BeginnerStudyGuide.RecommendedCharacterOrder.SequenceEqual(
    new[] { "hair", "clot", "pant", "coat", "hats", "glas", "mask", "wing" }),
    "full character learning sequence emphasizes individual garment parts");
Console.WriteLine("PASS: 8-step full-character beginner curriculum across all 10 material types");
var h = new OutfitHistory();
Check(h.Current.Slots.Length == 10 && h.Current.Sex == 2 && h.Current.FaceType == 1, "defaults");
var one = h.Current.Clone();
one.Slots[0] = 120; one.CostumeSexes[0] = 1;
Check(h.Apply(one), "apply outfit");
one.Slots[0] = 999;
Check(h.Current.Slots[0] == 120 && h.Current.CostumeSexes[0] == 1, "deep clone");
var two = h.Current.Clone();
two.Slots[0] = 0; two.Slots[2] = 23; two.Sex = 1; two.FaceType = 22;
Check(h.Apply(two), "second apply");
Check(h.Undo() && h.Current.Slots[0] == 120 && h.Current.Sex == 2, "undo");
Check(h.Redo() && h.Current.Slots[2] == 23 && h.Current.FaceType == 22, "redo");
Check(h.Undo(), "second undo");
var branch = h.Current.Clone(); branch.FaceType = 3;
Check(h.Apply(branch) && !h.CanRedo, "redo invalidation");
var invalid = h.Current.Clone(); invalid.Sex = 3;
try { h.Apply(invalid); throw new Exception("validation did not reject sex"); }
catch (ArgumentException) { }
invalid = h.Current.Clone(); invalid.Slots = new int[9];
try { h.Apply(invalid); throw new Exception("validation did not reject slot count"); }
catch (ArgumentException) { }
Console.WriteLine("PASS: ten slots, sex, face, costume sex, cloning, undo, redo, branch, validation");
var temp = Path.Combine(Path.GetTempPath(), "yeguo-wardrobe-smoke-" + Guid.NewGuid().ToString("N"));
try
{
    var store = new WardrobeStore(temp);
    var savedState = new OutfitState { Slots = new int[10], CostumeSexes = new[] { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, Sex = 1, FaceType = 7 };
    savedState.Slots[0] = 123;
    savedState.CostumeSexes[0] = 1;
    var saved = store.Save("Test outfit", savedState);
    Check(store.List().Count == 1, "wardrobe save/list");
    var restored = store.List()[0].ToState();
    Check(restored.Slots[0] == 123 && restored.Sex == 1 && restored.FaceType == 7 && restored.CostumeSexes[0] == 1, "wardrobe state roundtrip");
    var changed = restored.Clone(); changed.Slots[0] = 124;
    var overwritten = store.Save("Test outfit", changed);
    Check(overwritten.Id == saved.Id && store.List().Count == 1 && store.List()[0].Slots[0] == 124, "wardrobe overwrite by name");
    store.Delete(overwritten);
    Check(store.List().Count == 0, "wardrobe delete");
}
finally
{
    if (Directory.Exists(temp)) Directory.Delete(temp, true);
}
var testRename = new WardrobeStore(Path.Combine(Path.GetTempPath(), "yeguo-rename-" + Guid.NewGuid().ToString("N")));
{
    var testState = new OutfitState();
    testState.Slots[0] = 1234;
    testState.CostumeSexes[0] = 2;
    testState.FaceType = 3;
    var first = testRename.Save("original", testState);
    var second = testRename.Save("occupied", testState);
    try
    {
        testRename.Rename(first, "renamed");
        var renamed = testRename.List().Single(x => x.Id == first.Id);
        Check(renamed.Name == "renamed" && renamed.Slots[0] == 1234 &&
              renamed.CostumeSexes[0] == 2 && renamed.FaceType == 3 &&
              renamed.SavedAtUtc == first.SavedAtUtc, "rename preserves id and outfit code");
        bool rejected = false;
        try { testRename.Rename(renamed, "occupied"); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "rename rejects name collision without overwriting");
    }
    finally { Directory.Delete(testRename.Folder, true); }
}
Console.WriteLine("PASS: wardrobe rename preserves ten-slot code and rejects duplicates");Console.WriteLine("PASS: wardrobe JSON roundtrip, overwrite and delete");
var batchTemp = Path.Combine(Path.GetTempPath(), "yeguo-batch-" + Guid.NewGuid().ToString("N"));
try
{
    var source = new WardrobeStore(Path.Combine(batchTemp, "source"));
    var destination = new WardrobeStore(Path.Combine(batchTemp, "destination"));
    var state1 = new OutfitState { Sex = 1, FaceType = 8 };
    state1.Slots[0] = 8800;
    state1.CostumeSexes[0] = 1;
    var state2 = new OutfitState { Sex = 2, FaceType = 2 };
    state2.Slots[4] = 4455;
    source.Save("样例搭配一", state1);
    source.Save("样例搭配二", state2);
    var exported = WardrobeBatch.Export(source);
    using (var stream = new MemoryStream(exported))
    {
        var result = WardrobeBatch.Import(destination, stream);
        Check(result.Imported == 2 && result.Duplicates == 0 && result.Invalid == 0, "batch imported both outfits");
    }
    var copied = destination.List();
    Check(copied.Count == 2 && copied.Single(x => x.Name == "样例搭配一").Slots[0] == 8800 &&
          copied.Single(x => x.Name == "样例搭配一").FaceType == 8 &&
          copied.Single(x => x.Name == "样例搭配一").CostumeSexes[0] == 1 &&
          copied.Single(x => x.Name == "样例搭配二").Slots[4] == 4455, "batch outfit codes roundtrip");
    using (var stream = new MemoryStream(exported))
    {
        var result = WardrobeBatch.Import(destination, stream);
        Check(result.Imported == 0 && result.Duplicates == 2 && destination.List().Count == 2,
              "duplicate batch import must not overwrite");
    }
    bool badRejected = false;
    try { using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"Format\":\"other\",\"Version\":1,\"Outfits\":[]}")); WardrobeBatch.Import(destination, stream); }
    catch (InvalidDataException) { badRejected = true; }
    Check(badRejected, "reject invalid wardrobe archive");
}
finally
{
    if (Directory.Exists(batchTemp)) Directory.Delete(batchTemp, true);
}
Console.WriteLine("PASS: batch wardrobe export/import, codes, duplicate protection, invalid file");
Check(BlueprintCodec.TryParse("1,2,0,4,5,6,7,8,9,10", out var blueprint) && blueprint.Length == 10 && blueprint[9] == 10, "blueprint parse");
Check(BlueprintCodec.TryParse("Dress 12345 1,2,3,4,5,6,7,8,9,10", out blueprint) && blueprint[0] == 1, "Dress blueprint prefix");
Check(!BlueprintCodec.TryParse("1,2,3", out _), "reject short blueprint");
Check(!BlueprintCodec.TryParse("1,2,3,4,5,6,7,8,9,-1", out _), "reject negative blueprint");
Check(BlueprintCodec.Format(new OutfitState { Slots = blueprint, CostumeSexes = new[] { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0 } }) == "1,2,3,4,5,6,7,8,9,10", "blueprint format");
Console.WriteLine("PASS: blueprint parsing and formatting");
var blink = new[]
{
    new MotionFrameStep { frame = 1, duration = 10000 },
    new MotionFrameStep { frame = 2, duration = 400 },
    new MotionFrameStep { frame = 3, duration = 600 }
};
Check(MotionFrameSelector.SelectFrame(blink, 0) == 1, "animation initial frame");
Check(MotionFrameSelector.SelectFrame(blink, 9999) == 1, "animation long hold boundary");
Check(MotionFrameSelector.SelectFrame(blink, 10000) == 2, "animation second frame boundary");
Check(MotionFrameSelector.SelectFrame(blink, 10400) == 3, "animation third frame boundary");
Check(MotionFrameSelector.SelectFrame(blink, 11000) == 1, "animation loop boundary");
Check(MotionFrameSelector.SelectFrame(blink, -1) == 3, "animation negative modulo normalization");
Check(MotionFrameSelector.SelectFrame(Array.Empty<MotionFrameStep>(), 10) == 1, "animation empty timing fallback");
Check(MotionFrameSelector.SelectFrame(new[] { new MotionFrameStep { frame = 2, duration = 0 } }, 99) == 2, "animation minimum duration");
Check(MotionFrameSelector.GetFrameFileName(1) == "00.png" && MotionFrameSelector.GetFrameFileName(4) == "03.png", "animation frame filename");
Console.WriteLine("PASS: dynamic frame timing and filename selection");
var catalog = new[]
{
    (Id: 30, Sex: 2, Name: "Coat", Part: "coat"),
    (Id: 10, Sex: 1, Name: "Shirt", Part: "clot"),
    (Id: 20, Sex: 0, Name: "Glasses", Part: "glas"),
    (Id: 40, Sex: 2, Name: "Hair", Part: "hair")
};
var favoriteIds = new HashSet<int> { 30, 20 };
List<(int Id, int Sex, string Name, string Part)> Query(
    bool favoritesOnly = false, string? part = null, string? search = null,
    CatalogSexFilter sex = CatalogSexFilter.All, CatalogSortOrder sort = CatalogSortOrder.IdAscending) =>
    CatalogFilterLogic.Apply(catalog, favoriteIds, favoritesOnly, part, search, sex, sort,
        item => item.Id, item => item.Sex, item => item.Name, item => item.Part);
Check(Query(sex: CatalogSexFilter.Female).Select(x => x.Id).SequenceEqual(new[] { 30, 40 }), "female catalog filter");
Check(Query(sex: CatalogSexFilter.Male).Select(x => x.Id).SequenceEqual(new[] { 10 }), "male catalog filter");
Check(Query(sex: CatalogSexFilter.Universal).Select(x => x.Id).SequenceEqual(new[] { 20 }), "universal catalog filter");
Check(Query(favoritesOnly: true).Select(x => x.Id).SequenceEqual(new[] { 20, 30 }), "favorites filter");
Check(Query(part: "coat", search: "Coat").Select(x => x.Id).SequenceEqual(new[] { 30 }), "combined category and search");
Check(Query(sort: CatalogSortOrder.IdDescending).Select(x => x.Id).SequenceEqual(new[] { 40, 30, 20, 10 }), "ID descending sort");
Check(Query(sort: CatalogSortOrder.NameAscending).Select(x => x.Name).SequenceEqual(new[] { "Coat", "Glasses", "Hair", "Shirt" }), "name ascending sort");
Check(Query(search: "20").Select(x => x.Id).SequenceEqual(new[] { 20 }), "numeric ID search");
Console.WriteLine("PASS: catalog filters and sorting");
const string relatedJson = """
[
  {"Name":"Summer set","SetType":101,"Slots":[0,1],"Serials":[21,31],"Sexes":[1,1],"Ids":[501,502]},
  {"Name":"Glasses set","SetType":102,"Slots":[7,1],"Serials":[103,31],"Sexes":[2,2],"Ids":[503,504]},
  {"Name":"Invalid row","SetType":103,"Slots":[12,1],"Serials":[1,2],"Sexes":[1,1]}
]
""";
var relatedCatalog = RelatedOutfitCatalog.ParseJson(relatedJson);
Check(relatedCatalog.Count == 2, "related catalog rejects invalid slots");
var relatedState = new OutfitState { Sex = 1, Slots = new[] { 21, 31, 0, 0, 0, 0, 0, 0, 0, 0 }, CostumeSexes = new[] { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0 } };
Check(relatedCatalog[0].Matches(relatedState) == 2, "related outfit match count");
Check(RelatedOutfitCatalog.Recommend(relatedCatalog, relatedState, false).Count == 1, "related outfit matching recommendations");
Check(RelatedOutfitCatalog.Recommend(relatedCatalog, relatedState, true).Count == 2, "related outfit show all");

var inferred = RelatedOutfitCatalog.BuildFromCostumes(new[]
{
    new RelatedOutfitCatalog.Costume(100, 1, 0, "cset", "星河女装", ""),
    new RelatedOutfitCatalog.Costume(101, 2, 0, "hair", "星河女发", ""),
    new RelatedOutfitCatalog.Costume(102, 3, 0, "glas", "星河女瞳", ""),
    new RelatedOutfitCatalog.Costume(103, 4, 0, "hair", "星河男发", ""),
    new RelatedOutfitCatalog.Costume(104, 5, 0, "clot", "星河女上衣", ""),
    new RelatedOutfitCatalog.Costume(200, 6, 1, "clot", "月光男上衣", ""),
    new RelatedOutfitCatalog.Costume(201, 7, 1, "hair", "月光男发", ""),
    new RelatedOutfitCatalog.Costume(202, 8, 1, "pant", "月光男裤子", "")
}, _ => true);
Check(inferred.Count == 2 && inferred[0].Ids.SequenceEqual(new[] { 100, 101, 102 }) &&
    inferred[1].Ids.SequenceEqual(new[] { 201, 200, 202 }), "current catalog rebuild uses gender, series and exclusive clothing slots");
Console.WriteLine("PASS: related outfit catalog and recommendations");
var customFaceRoot = Path.Combine(Path.GetTempPath(), "yeguo-face-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(customFaceRoot);
try
{
    string file = Path.Combine(customFaceRoot, "own.png");
    using (var b = new SKBitmap(100,150))
    {
        b.Erase(SKColors.Transparent); b.SetPixel(48,40,SKColors.Red);
        using var img = SKImage.FromBitmap(b); using var png=img.Encode(SKEncodedImageFormat.Png,100);
        using var f=File.Create(file); png.SaveTo(f);
    }
    var imported = CustomFaceStore.Import(file,Path.Combine(customFaceRoot,"faces"),customFaceRoot);
    Check(CustomFaceStore.IsCustom(imported.Id) && CustomFaceStore.List(Path.Combine(customFaceRoot,"faces")).Single().Id == imported.Id, "custom face import persisted");
    using var large = SKBitmap.Decode(CustomFaceStore.FileFor(Path.Combine(customFaceRoot,"faces"),imported.Id,"large.png"));
    using var small = SKBitmap.Decode(CustomFaceStore.FileFor(Path.Combine(customFaceRoot,"faces"),imported.Id,"small3.png"));
    Check(large.Width==100 && large.Height==150 && large.GetPixel(48,40).Red==255 && small.Width==40 && small.Height==60, "custom face preview geometry");
    var faceHistory = new OutfitHistory();
    var next=faceHistory.Current.Clone();next.FaceType=imported.Id;
    Check(faceHistory.Apply(next) && faceHistory.Undo() && faceHistory.Redo() && faceHistory.Current.FaceType == imported.Id, "custom face history");
}
finally { Directory.Delete(customFaceRoot,true); }

var processorRoot = Path.Combine(Path.GetTempPath(), "YeGuoProcessorSmoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(processorRoot);
string officialNameIndex = Path.Combine(processorRoot, "official_names.json");
File.WriteAllText(officialNameIndex, """
{"items":[
{"type":301669,"part":"hair","serial":3824,"name":"邂逅亚特兰女发","logical":"actorCostume/all/f_hair3824.zip"},
{"type":301670,"part":"hair","serial":3824,"name":"邂逅亚特兰女发(租)","logical":"actorCostume/all/f_hair3824.zip"},
{"type":302125,"part":"glas","serial":231,"sex":2,"name":"酸奶不郁郁女眸","logical":"actorCostume/all/f_glas231.zip"},
{"type":390001,"part":"mask","serial":54321,"sex":2,"name":"无路径面饰","logical":""},
{"type":390002,"part":"mask","serial":54322,"sex":2,"name":"未知路径面饰"},
{"type":5,"part":"hair","serial":99,"name":"冲突名称甲","logical":"actorCostume/girl/f_hair99.zip"},
{"type":6,"part":"hair","serial":99,"name":"冲突名称乙","logical":"actorCostume/girl/f_hair99.zip"}
]}
""");
Check(OfficialCostumeNameResolver.Resolve("f_hair3824", officialNameIndex) == "邂逅亚特兰女发" &&
      OfficialCostumeNameResolver.Resolve("f_glas231", officialNameIndex) == "酸奶不郁郁女眸",
      "original H5 costume codes resolve via official type/name index");
Check(OfficialCostumeNameResolver.Resolve("f_mask54321", officialNameIndex) == "无路径面饰" &&
      OfficialCostumeNameResolver.Resolve("f_mask54322", officialNameIndex) == "未知路径面饰",
      "official costume names resolve from verified sex, part and serial without a ZIP path");
Check(OfficialCostumeNameResolver.Resolve("f_hair99", officialNameIndex) == null &&
      OfficialCostumeNameResolver.Resolve("f_hair55555", officialNameIndex) == null,
      "ambiguous and unknown official costume codes are not assigned guessed names");
try
{
    string atlasPath = Path.Combine(processorRoot, "atlas.png");
    using (var atlas = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul))
    {
        atlas.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(atlas);
        using var paint = new SKPaint { Color = SKColors.Cyan };
        canvas.DrawRect(new SKRect(0, 0, 700, 840), paint);
        using var image = SKImage.FromBitmap(atlas);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(atlasPath);
        encoded.SaveTo(output);
    }

    // DIY import works in isolated test storage, never writes into a player's resource cache.
    string diyData = Path.Combine(processorRoot, "diydata");
    string diyCache = Path.Combine(processorRoot, "diycache");
    var firstDiy = DiyGarmentLibrary.Import(atlasPath, "玩家上衣", "clot", 2,
        diyData, diyCache, new[] { (1800000000, 800000, "clot", 2) });
    Check(firstDiy.Serial == 800001 && firstDiy.Id == 1800000001, "diy allocation avoids reserved official codes");
    Check(File.Exists(Path.Combine(diyCache, DiyGarmentLibrary.Code(firstDiy), "dir5_body.png")),
        "diy atlas produces wearable directional body layer");
    var secondDiy = DiyGarmentLibrary.Import(atlasPath, "玩家外套", "coat", 1,
        diyData, diyCache, Array.Empty<(int Id,int Serial,string Part,int Sex)>());
    Check(secondDiy.Id != firstDiy.Id &&
          DiyGarmentLibrary.Load(diyData).Count == 2, "diy metadata persists and ids are unique");
    var workshopManifest = WorkshopResourceIndex.Build(diyData, diyCache);
    Check(workshopManifest.Namespace == "yg/v1" && workshopManifest.Assets.Length == 2 &&
          workshopManifest.Assets.Any(x => x.YgCode == WorkshopResourceIndex.YgCode(firstDiy) &&
              x.YgCode.StartsWith("yg_clot_", StringComparison.Ordinal) && x.LocalDressSlot == 800001 &&
              x.RuntimeCode == DiyGarmentLibrary.Code(firstDiy) && x.Sha256.Length == 64) &&
          WorkshopResourceIndex.Find("f_clot800001", diyData, diyCache) == null,
          "yg namespace maps to local numeric slots without claiming official Dress compatibility");
    string workshopManifestPath = Path.Combine(processorRoot, "yg-resources.json");
    WorkshopResourceIndex.Export(workshopManifestPath, diyData, diyCache);
    Check(File.ReadAllText(workshopManifestPath).Contains(WorkshopResourceIndex.YgCode(firstDiy), StringComparison.Ordinal),
          "yg workshop manifest exported for future optional runtime loader adapter");
    string singleImage = Path.Combine(processorRoot, "single-preview.png");
    using (var single = new SKBitmap(20, 30, SKColorType.Bgra8888, SKAlphaType.Premul))
    {
        single.Erase(SKColors.Magenta);
        using var png = SKImage.FromBitmap(single);
        using var data = png.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(singleImage);
        data.SaveTo(output);
    }
    string incompleteDraft = Path.Combine(processorRoot, "unfinished-draft.png");
    DiyAtlasDraft.Place(singleImage, null, incompleteDraft, "preview-head", false);
    var incomplete = DiyAtlasDraft.Inspect(incompleteDraft, "hair");
    Check(incomplete.CanImportLocally && !incomplete.CanWearInSimulator && incomplete.Missing.Contains(DiyAtlasDraft.Cell("dir-head-front").Label) &&
          incomplete.Missing.Contains(DiyAtlasDraft.Cell("dir-head-back").Label) && DiyBatchImport.ValidAtlas(incompleteDraft, "hair"),
          "single PNG can be staged as 700x840 preview but cannot pass wearable frame checks");
    string filled = Path.Combine(processorRoot, "filled-draft.png");
    DiyAtlasDraft.Place(singleImage, incompleteDraft, filled, "dir-head-front", false);
    DiyAtlasDraft.Place(singleImage, filled, incompleteDraft, "dir-head-back", false);
    Check(DiyAtlasDraft.Inspect(incompleteDraft, "hair").CanWearInSimulator,
          "explicit placement of missing head direction cells makes draft locally reviewable");
    var incompleteImport = DiyBatchImport.Import(new[] { new DiyBatchCandidate(filled, "未完成发型", "hair", 2, singleImage) },
        null, null, Path.Combine(processorRoot, "incomplete-data"), Path.Combine(processorRoot, "incomplete-cache"),
        Array.Empty<(int Id,int Serial,string Part,int Sex)>());
    Check(incompleteImport.Imported == 1 && incompleteImport.Skipped == 0 &&
          incompleteImport.Messages.Any(x => x.Contains("缺少", StringComparison.Ordinal)),
          "incomplete drafts enter the local library with a missing-direction warning");
    Console.WriteLine("PASS: Piskel-ready atlas drafts, required layers, and yg namespace registry");
    bool invalidDiyRejected = false;
    try { DiyGarmentLibrary.Import(atlasPath, "", "hair", 2, diyData, diyCache,
        Array.Empty<(int Id,int Serial,string Part,int Sex)>()); }
    catch (ArgumentException) { invalidDiyRejected = true; }
    Check(invalidDiyRejected, "diy invalid name rejected");
    bool collisionRejected = false;
    string badAtlas = Path.Combine(processorRoot, "invalid-diy.png");
    using (var tiny = new SKBitmap(10, 10))
    {
        using var image = SKImage.FromBitmap(tiny);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(badAtlas);
        encoded.SaveTo(output);
    }
    try { DiyGarmentLibrary.Import(badAtlas, "错误图集", "clot", 2, diyData, diyCache,
        Array.Empty<(int Id,int Serial,string Part,int Sex)>()); }
    catch (InvalidDataException) { collisionRejected = true; }
    Check(collisionRejected && DiyGarmentLibrary.Load(diyData).Count == 2,
        "invalid DIY image cannot register a catalog part");
    // A corrupted local index must not be silently replaced with an empty list.
    string diyIndex = Path.Combine(diyData, "diy_garments.json");
    File.WriteAllText(diyIndex, "{bad json");
    bool damagedIndexRejected = false;
    try { DiyGarmentLibrary.Load(diyData); }
    catch (InvalidDataException) { damagedIndexRejected = true; }
    Check(damagedIndexRejected, "corrupt DIY registry is protected from silent overwrite");    // Native actor8 motion atlas supplies actual target pose bounding silhouettes.
    string poseReference = Path.Combine(Directory.GetCurrentDirectory(),
        "Assets", "ActionPoseReference", "actor8_atlas.png");
    using (var neutral = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul))
    {
        neutral.Erase(SKColors.Transparent);
        foreach (int row in new[] { 2, 5, 9, 12 })
        for (int py = 0; py < 60; py++)
        for (int px = 0; px < 40; px++)
            neutral.SetPixel(px, row * 60 + py, SKColors.Magenta);
        // User-authored poses always win over an auto-generated frame.
        neutral.SetPixel(41, 120 + 30, SKColors.Green);
        int expanded = ActionPoseExpander.Expand(neutral, "cset", poseReference);
        Check(expanded == 67 && neutral.GetPixel(41, 150) == SKColors.Green &&
            neutral.GetPixel(41, 300 + 30).Alpha > 0 &&
            neutral.GetPixel(60, 540 + 38).Alpha > 0,
            "auto pose generator fills arm/leg action strips and preserves manually drawn frames");
        Check(ActionPoseExpander.Expand(neutral, "hair", poseReference) == 0,
            "hair templates never get synthetic limb action strips");
        Check(ActionPoseExpander.Expand(neutral, "cset", poseReference) == 0,
            "repeating pose expansion never overwrites generated artwork");
    }
    Console.WriteLine("PASS: H5 actor8 reference-guided limb pose expansion");
    string fixtureRoot = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "PicaTemplate");
    string libExe = Path.Combine(Directory.GetCurrentDirectory(),
        "ThirdParty", "LibreSprite", "libresprite.exe");
    string templateManifest = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_compact.yeguo.json");
    string projectFixture = Path.Combine(fixtureRoot, "fixtures", "clot_pose_test.ase");
    if (File.Exists(libExe) && File.Exists(projectFixture) && File.Exists(templateManifest))
    {
        string finishedSheet = Path.Combine(processorRoot, "clot-with-poses.png");
        LegacyPicaLayerExporter.Export(projectFixture, templateManifest, finishedSheet, libExe);
        Check(DiyAtlasDraft.Inspect(finishedSheet, "clot").CanWearInSimulator,
            "Libresprite v20 clothing template exports a wearable transparent 700x840 H5 atlas");
        using var sheet = SKBitmap.Decode(finishedSheet);
        foreach (var strip in new[] { (row: 2, frames: 15), (row: 3, frames: 9),
            (row: 9, frames: 15), (row: 10, frames: 9),
            (row: 5, frames: 12), (row: 12, frames: 12) })
        {
            int occupied = 0;
            for (int frame = 0; frame < strip.frames; frame++)
            {
                bool painted = false;
                for (int y = 0; y < 60 && !painted; y++)
                for (int x = 0; x < 40; x++)
                    if (sheet.GetPixel(frame * 40 + x, strip.row * 60 + y).Alpha > 0)
                    { painted = true; break; }
                if (painted) occupied++;
            }
            Check(occupied == strip.frames,
                "LibreSprite to official atlas expands the complete native H5 arm pose strip row " + strip.row);
        }
        string baseTemplate = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_compact.ase");
        string baseManifest = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_compact.yeguo.json");
        string tutorialTemplate = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.ase");
        string tutorialManifest = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.yeguo.json");
        string basePng = Path.Combine(processorRoot, "base-without-guide.png");
        string tutorialPng = Path.Combine(processorRoot, "tutorial-guide-not-exported.png");
        LegacyPicaLayerExporter.Export(baseTemplate, baseManifest, basePng, libExe);
        LegacyPicaLayerExporter.Export(tutorialTemplate, tutorialManifest, tutorialPng, libExe);
        using var baseAtlas = SKBitmap.Decode(basePng);
        using var tutorialAtlas = SKBitmap.Decode(tutorialPng);
        bool samePixels = baseAtlas.Width == tutorialAtlas.Width && baseAtlas.Height == tutorialAtlas.Height;
        for (int py = 0; py < baseAtlas.Height && samePixels; py++)
        for (int px = 0; px < baseAtlas.Width; px++)
            if (baseAtlas.GetPixel(px, py) != tutorialAtlas.GetPixel(px, py))
            { samePixels = false; break; }
        Check(samePixels, "tutorial guide layer is excluded from final H5 PNG");
        Console.WriteLine("PASS: actual LibreSprite ASE layers -> complete arm action strips");
        Check(File.Exists(Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.ase")) &&
            File.Exists(Path.Combine(fixtureRoot, "output", "yeguo_coat_f_tutorial.ase")),
            "upper garment and coat templates include optional long-hem layers");
        Console.WriteLine("PASS: tutorial template layer never leaks into exported atlas");
        // A finished drawing practice uses the same multi-layer pipeline as a
        // normal player project and has no baked base body pixels.
        foreach (var exercisePart in new[] { "hair", "clot", "pant", "cset" })
        {
            string project = Path.Combine(fixtureRoot, "output",
                $"yeguo_{exercisePart}_f_practice.ase");
            string descriptor = Path.ChangeExtension(project, ".yeguo.json");
            string imageFile = Path.Combine(processorRoot,
                $"practice-{exercisePart}.png");
            Check(File.Exists(project) && File.Exists(descriptor),
                "beginner practice files are shipped: " + exercisePart);
            LegacyPicaLayerExporter.Export(project, descriptor, imageFile, libExe);
            Check(DiyAtlasDraft.Inspect(imageFile, exercisePart).CanWearInSimulator,
                "practice drawing converts to wearable H5 atlas: " + exercisePart);
        }
        Console.WriteLine("PASS: beginner hair, shirt, pants, suit exercises export as valid local costume atlas");
        if (Environment.GetEnvironmentVariable("YEGUO_TEST_ALL_PRACTICES") == "1")
        {
            foreach (string practicePart in DiyGarmentLibrary.Parts)
            foreach (string practiceSex in new[] { "m", "f" })
            {
                string editable = Path.Combine(fixtureRoot, "output",
                    $"yeguo_{practicePart}_{practiceSex}_practice.ase");
                string instruction = Path.ChangeExtension(editable, ".yeguo.json");
                string output = Path.Combine(processorRoot,
                    $"practice-all-{practicePart}-{practiceSex}.png");
                Check(File.Exists(editable) && File.Exists(instruction),
                    "beginner authored example is packaged: " + practicePart + " " + practiceSex);
                LegacyPicaLayerExporter.Export(editable, instruction, output, libExe);
                var validation = DiyAtlasDraft.Inspect(output, practicePart);
                Check(validation.CanWearInSimulator,
                    "complete beginner authored example covers required H5 atlas cells: " +
                    practicePart + " " + practiceSex + "; " + validation.Summary);
            }
            Console.WriteLine("PASS: all 20 beginner drawn exercise projects export and cover required H5 regions");
        }
    }
    var inferredBatch = DiyBatchImport.Infer("漂亮_f_hair123.png");
    Check(inferredBatch.Part == "hair" && inferredBatch.Sex == 2, "batch name inference from H5 filename");
    var unrecognized = DiyBatchImport.Infer("random-picture.png");
    Check(unrecognized.Part == null, "unknown files do not get assigned a guessed part");
    string batchDir = Path.Combine(processorRoot, "batch");
    Directory.CreateDirectory(batchDir);
    string batchPng = Path.Combine(batchDir, "f_clot001.png");
    File.Copy(atlasPath, batchPng);
    string batchZip = Path.Combine(batchDir, "assets.zip");
    using (var archive = System.IO.Compression.ZipFile.Open(batchZip, System.IO.Compression.ZipArchiveMode.Create))
        archive.CreateEntryFromFile(atlasPath, "folder/m_coat002.png");
    var scanned = DiyBatchImport.Scan(new[] { batchPng, batchZip }, Path.Combine(batchDir, "temp"));
    Check(scanned.Count == 2 && scanned.Any(x => x.Part == "clot" && x.Sex == 2) &&
        scanned.Any(x => x.Part == "coat" && x.Sex == 1), "batch scanner handles PNG and ZIP");
    var batchResults = DiyBatchImport.Import(scanned, null, null, Path.Combine(batchDir, "data"),
        Path.Combine(batchDir, "cache"), Array.Empty<(int Id,int Serial,string Part,int Sex)>());
    Check(batchResults.Imported == 2 && batchResults.Skipped == 0, "batch import registers two distinct outfits");

    string bundlePath = Path.Combine(batchDir, "diy-bundle.zip");
    // Official-origin ZIP imports inherit the H5 CostumeConfig snapshot rather
    // than applying the same DIY render defaults to every official part.
    string officialMetaDir = Path.Combine(batchDir, "official-meta");
    Directory.CreateDirectory(officialMetaDir);
    File.WriteAllText(Path.Combine(officialMetaDir, "costume_render_meta.json"),
        "{\"f_clot001\":{\"coverHead\":true,\"displaytemplate\":false,\"useMask\":true,\"motionName\":\"official-motion\"}}");
    var inherited = DiyGarmentLibrary.ReadOfficialRenderSettings(officialMetaDir, "f_clot001");
    Check(inherited is { CoverHead: true, DisplayTemplate: false, UseMask: true, MotionName: "official-motion" } &&
        DiyGarmentLibrary.ReadOfficialRenderSettings(officialMetaDir, "f_clot999") == null,
        "official-origin DIY import can inherit the exact registered H5 CostumeConfig settings");
    var bundleItems = DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"));
    bundleItems[0].CoverHead = true;
    bundleItems[0].DisplayTemplate = false;
    bundleItems[0].UseMask = true;
    bundleItems[0].MotionName = "test-motion";
    bundleItems[0].AutoGeneratedActionPoses = true;
    H5CostumePackageCodec.ExportBundle(bundleItems,
        Path.Combine(batchDir, "cache"), bundlePath);
    using (var bundleArchive = System.IO.Compression.ZipFile.OpenRead(bundlePath))
    {
        Check(bundleArchive.GetEntry("yeguo_bundle.json") != null &&
            bundleArchive.GetEntry("data/costume_render_meta.json") != null &&
            bundleArchive.Entries.Count == 7,
            "DIY export writes portable bundle manifest and two H5 packages");
        var packageEntry = bundleArchive.Entries.First(x => x.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        string packageCheck = Path.Combine(batchDir, "package-check.zip");
        using (var input = packageEntry.Open()) using (var output = File.Create(packageCheck)) input.CopyTo(output);
        string studioFolder = Path.Combine(batchDir, "studio-imports");
        byte[] originalPackage = File.ReadAllBytes(packageCheck);
        var importedAsset = StudioAssetImporter.Prepare(packageCheck, studioFolder);
        string roundTrip = Path.Combine(studioFolder, "mapped-roundtrip.png");
        LegacyPicaLayerExporter.Export(importedAsset.Path, Path.ChangeExtension(importedAsset.Path, ".yeguo.json"), roundTrip, Path.Combine(Directory.GetCurrentDirectory(), "ThirdParty", "LibreSprite", "libresprite.exe"));
        using (var importedPixels = SKBitmap.Decode(roundTrip))
        using (var expectedPixels = SKBitmap.Decode(atlasPath)) {
            Check(importedPixels.Width == expectedPixels.Width && importedPixels.Height == expectedPixels.Height &&
                importedPixels.Pixels.SequenceEqual(expectedPixels.Pixels), "workbench ZIP import preserves exact atlas pixels and dimensions");
        }
        Check(File.ReadAllBytes(packageCheck).SequenceEqual(originalPackage) && importedAsset.IsTemplate,
            "workbench import keeps source package unchanged and uses category template mappings");
        var copyA = StudioAssetImporter.Prepare(atlasPath, studioFolder);
        var copyB = StudioAssetImporter.Prepare(atlasPath, studioFolder);
        var plainBridge = new LibreSpriteBridge(Path.Combine(studioFolder, "libresprite.exe"), copyB.Path, false);
        Check(File.ReadAllLines(Path.Combine(plainBridge.DirectoryPath, "layers.txt")).SequenceEqual(new[] { copyB.Path }),
            "ordinary image bridge starts without requiring or fabricating template metadata");
        Check(copyA.Path != copyB.Path && File.ReadAllBytes(copyA.Path).SequenceEqual(File.ReadAllBytes(atlasPath)),
            "repeated PNG imports create separate lossless editing copies");
        File.WriteAllText(copyA.Path, "edited copy");
        Check(File.ReadAllBytes(copyB.Path).SequenceEqual(File.ReadAllBytes(atlasPath)),
            "editing imported asset does not modify original or other imported document");
        string templateSource = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "PicaTemplate", "output", "yeguo_clot_f_compact.ase");
        var templateCopy = StudioAssetImporter.Prepare(templateSource, studioFolder);
        Check(templateCopy.IsTemplate && templateCopy.Part == "clot" && templateCopy.Sex == 2 &&
            File.Exists(Path.ChangeExtension(templateCopy.Path, ".yeguo.json")) &&
            File.ReadAllBytes(templateCopy.Path).SequenceEqual(File.ReadAllBytes(templateSource)),
            "mapped templates retain exact ASE and matching renamed manifest");
        string allPartsAtlas = Path.Combine(studioFolder, "all-parts-source.png");
        using (var fixture = new SKBitmap(700, 840)) {
            fixture.Erase(SKColors.Transparent);
            for (int y = 0; y < 840; y += 5) for (int x = 0; x < 700; x += 7)
                fixture.SetPixel(x, y, new SKColor((byte)x, (byte)y, (byte)(x + y), 255));
            fixture.SetPixel(605, 310, new SKColor(102, 204, 51, 128));
            using var image = SKImage.FromBitmap(fixture); using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(allPartsAtlas); encoded.SaveTo(file);
        }
        foreach (string category in DiyGarmentLibrary.Parts) foreach (int gender in new[] { 1, 2 }) {
            var mapped = StudioAssetImporter.Prepare(allPartsAtlas, studioFolder, "分类像素检查", category, gender);
            string exported = Path.ChangeExtension(mapped.Path, ".roundtrip.png");
            LegacyPicaLayerExporter.Export(mapped.Path, Path.ChangeExtension(mapped.Path, ".yeguo.json"), exported,
                Path.Combine(Directory.GetCurrentDirectory(), "ThirdParty", "LibreSprite", "libresprite.exe"));
            using var beforeAtlas = SKBitmap.Decode(allPartsAtlas); using var afterAtlas = SKBitmap.Decode(exported);
            Check(beforeAtlas.Pixels.SequenceEqual(afterAtlas.Pixels), "classified template pixel roundtrip: " + category + gender);
            using var importedMapping = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(mapped.Path, ".yeguo.json")));
            Check(!importedMapping.RootElement.TryGetProperty("motionExpansion", out _), "import must not regenerate original action poses");
            if (category is "clot" or "coat") Check(importedMapping.RootElement.GetProperty("layers").EnumerateArray()
                .Count(x => x.GetProperty("name").GetString()!.EndsWith("_手臂")) == 2, "front and back sleeves import to independent paint layers");
            Console.WriteLine("PASS: classified template " + category + " / " + gender + " preserves atlas pixels and actions");
        }
        Console.WriteLine("PASS: workbench asset imports preserve pixels, source packages and independent copies");

        using var packageArchive = System.IO.Compression.ZipFile.OpenRead(packageCheck);
        Check(packageArchive.GetEntry("data.json") != null && packageArchive.GetEntry("library.json") != null &&
            packageArchive.Entries.Any(x => x.FullName.StartsWith("symbols/", StringComparison.OrdinalIgnoreCase)) &&
            packageArchive.GetEntry("yeguo_resource.json") == null &&
            packageArchive.Entries.Count == 3,
            "exported H5 item matches official minimal ZIP layout without injecting YeGuo metadata");
        var h5meta = Newtonsoft.Json.Linq.JObject.Parse(new StreamReader(packageArchive.GetEntry("data.json")!.Open()).ReadToEnd());
        var symbols = (Newtonsoft.Json.Linq.JArray)h5meta["symbols"]!;
        Check(symbols.Count == 2 && (int)symbols[0]!["type"]! == 5 &&
            symbols[0]!["className"] == null &&
            symbols[1]!["className"] != null,
            "minimal export matches official timeline and image symbol schema");
    }
    var singleAsset = Path.Combine(batchDir, "cache",
        DiyGarmentLibrary.Code(DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"))[0]), "asset.zip");
    Check(File.Exists(singleAsset), "individual DIY import generates its own official-structure asset.zip");
    var independentCandidates = DiyBatchImport.Scan(new[] { singleAsset },
        Path.Combine(batchDir, "individual-asset-scan"));
    Check(independentCandidates.Count == 1 &&
        independentCandidates[0].Name.Length > 0 &&
        independentCandidates[0].PackagePath != null,
        "standalone H5 asset.zip can be imported without a YeGuo-specific manifest");
    var roundtripCandidates = DiyBatchImport.Scan(new[] { bundlePath }, Path.Combine(batchDir, "roundtrip-temp"));
    Check(roundtripCandidates.Count == 2 && roundtripCandidates.All(x => x.PackagePath != null) &&
        roundtripCandidates.All(x => x.RenderSettings != null) &&
        roundtripCandidates.Any(x => x.AutoGeneratedActionPoses &&
            x.RenderSettings is
            { CoverHead: true, DisplayTemplate: false, UseMask: true, MotionName: "test-motion" }),
        "H5 v2 bundle roundtrips both original packages and render settings");
    var roundtrip = DiyBatchImport.Import(roundtripCandidates, null, null,
        Path.Combine(batchDir, "roundtrip-data"), Path.Combine(batchDir, "roundtrip-cache"),
        Array.Empty<(int Id,int Serial,string Part,int Sex)>());
    var originalDiy = DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"));
    var reimportedDiy = DiyGarmentLibrary.Load(Path.Combine(batchDir, "roundtrip-data"));
    Check(roundtrip.Imported == 2 && reimportedDiy.Count == 2 &&
        reimportedDiy.All(x => originalDiy.Any(y => WorkshopResourceIndex.YgCode(x) == WorkshopResourceIndex.YgCode(y))),
        "DIY H5 package export/import roundtrip preserves portable yg identifiers");
    Check(reimportedDiy.Any(x => x.AutoGeneratedActionPoses &&
        x.CoverHead && !x.DisplayTemplate && x.UseMask &&
        x.MotionName == "test-motion"),
        "H5 bundle roundtrip preserves non-default CostumeConfig-like render parameters");
    Check(File.Exists(Path.Combine(batchDir, "roundtrip-data", "yg_workshop_resources.json")),
        "batch import publishes a local-only yg to numeric Dress mapping manifest");
    using (var tiny = new SKBitmap(8, 8))
    {
        using var pic = SKImage.FromBitmap(tiny);
        using var encoded = pic.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(Path.Combine(batchDir, "bad.png"));
        encoded.SaveTo(stream);
    }
    var invalidScan = DiyBatchImport.Scan(new[] { Path.Combine(batchDir, "bad.png") }, Path.Combine(batchDir, "unused"));
    var invalidResult = DiyBatchImport.Import(invalidScan, "hair", 2, Path.Combine(batchDir, "data"),
        Path.Combine(batchDir, "cache"), Array.Empty<(int Id,int Serial,string Part,int Sex)>());
    Check(invalidResult.Imported == 0 && invalidResult.Skipped == 1, "batch safely skips invalid image");
    // H5 packages with seller-local IDs are not official game resources and must be rejected.
    string nonOfficialZip = Path.Combine(batchDir, "non-official-symbol.zip");
    using (var nonOfficial = ZipFile.Open(nonOfficialZip, ZipArchiveMode.Create))
    {
        var manifest = nonOfficial.CreateEntry("data.json");
        using (var writer = new StreamWriter(manifest.Open()))
            writer.Write("""{"root":0,"version":0.1,"symbols":[{"className":"u444","path":"symbols/1.png","type":0}]}""");
        nonOfficial.CreateEntryFromFile(atlasPath, "symbols/1.png");
        var library = nonOfficial.CreateEntry("library.json");
        using var writer2 = new StreamWriter(library.Open());
        writer2.Write("""{"assets":[{"path":"symbols/1.png","type":"IMAGE"}],"version":3}""");
    }
    bool nonOfficialRejected = false;
    try { DiyBatchImport.Scan(new[] { nonOfficialZip }, Path.Combine(batchDir, "non-official-temp")); }
    catch (InvalidDataException ex) { nonOfficialRejected = ex.Message.Contains("官方命名规则", StringComparison.Ordinal); }
    Check(nonOfficialRejected, "H5 ZIP with seller-local symbol ID is rejected with official-format guidance");
    string unsupportedPsc = Path.Combine(batchDir, "unsupported.psc");
    File.WriteAllText(unsupportedPsc, "not an official resource");
    bool unsupportedPscRejected = false;
    try { DiyBatchImport.Scan(new[] { unsupportedPsc }, Path.Combine(batchDir, "unsupported-temp")); }
    catch (InvalidDataException ex) { unsupportedPscRejected = ex.Message.Contains("不支持 .psc", StringComparison.Ordinal); }
    Check(unsupportedPscRejected, "PSC proprietary containers are explicitly rejected with supported-format guidance");
    string missingLibraryZip = Path.Combine(batchDir, "missing-library.zip");
    using (var missingLibrary = ZipFile.Open(missingLibraryZip, ZipArchiveMode.Create))
    {
        var manifest = missingLibrary.CreateEntry("data.json");
        using (var writer = new StreamWriter(manifest.Open()))
            writer.Write("""{"root":0,"version":0.1,"symbols":[{"className":"f_hair3824","path":"symbols/1.png","type":0}]}""");
        missingLibrary.CreateEntryFromFile(atlasPath, "symbols/1.png");
    }
    bool missingLibraryRejected = false;
    try { DiyBatchImport.Scan(new[] { missingLibraryZip }, Path.Combine(batchDir, "missing-library-temp")); }
    catch (InvalidDataException ex) { missingLibraryRejected = ex.Message.Contains("library.json", StringComparison.Ordinal); }
    Check(missingLibraryRejected, "official H5 ZIP missing library.json is rejected with exact requirements");
    Console.WriteLine("PASS: batch DIY PNG/ZIP import, automatic labels and invalid-image isolation");
    Console.WriteLine("PASS: non-official H5 symbol IDs are rejected");
    Console.WriteLine("PASS: DIY garment atlas import, private identifiers, directional frames and persisted registry");
    string looseOutput = Path.Combine(processorRoot, "loose");
    var looseResult = CostumePackageProcessor.ProcessLooseImage(atlasPath, "f_clot999", "clot", looseOutput);
    Check(looseResult.Success, "loose image processor succeeds");
    Check(File.Exists(Path.Combine(looseOutput, "catalog.png")) &&
          File.Exists(Path.Combine(looseOutput, "head_front.png")) &&
          File.Exists(Path.Combine(looseOutput, "body.png")) &&
          File.Exists(Path.Combine(looseOutput, "dir3_body.png")) &&
          File.Exists(Path.Combine(looseOutput, "dir7_arm.png")), "loose image generates preview layers");
    using (var catalogImage = SKBitmap.Decode(Path.Combine(looseOutput, "catalog.png")))
        Check(catalogImage != null && catalogImage.Width == 100 && catalogImage.Height == 150, "loose catalog crop dimensions");

    string zipPath = Path.Combine(processorRoot, "official.zip");
    using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    {
        var manifest = archive.CreateEntry("data.json");
        using (var writer = new StreamWriter(manifest.Open()))
            writer.Write("""{"symbols":[{"className":"f_clot999","path":"atlas.png","alpha":""}]}""");
        var entry = archive.CreateEntry("atlas.png");
        using var input = File.OpenRead(atlasPath);
        using var output = entry.Open();
        input.CopyTo(output);
    }
    string zipOutput = Path.Combine(processorRoot, "zip");
    var zipResult = CostumePackageProcessor.ProcessOfficialZip(zipPath, "f_clot999", "clot", zipOutput);
    Check(zipResult.Success && File.Exists(Path.Combine(zipOutput, "asset.zip")), "official zip processor succeeds");
    Check(File.Exists(Path.Combine(zipOutput, "dir3_body.png")), "official zip generates directional layers");
    // Compact H5 symbols contain four horizontal 40x60 direction cells.
    string compactPng = Path.Combine(processorRoot, "compact-160x60.png");
    using (var compact = new SKBitmap(160, 60, SKColorType.Bgra8888, SKAlphaType.Premul))
    {
        using var canvas = new SKCanvas(compact);
        SKColor[] colors = { SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow };
        for (int i = 0; i < 4; i++)
        {
            using var paint = new SKPaint { Color = colors[i] };
            canvas.DrawRect(new SKRect(i * 40, 0, (i + 1) * 40, 60), paint);
        }
        using var image = SKImage.FromBitmap(compact);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(compactPng); encoded.SaveTo(output);
    }
    string compactZip = Path.Combine(processorRoot, "compact-h5.zip");
    using (var archive = ZipFile.Open(compactZip, ZipArchiveMode.Create))
    {
        var data = archive.CreateEntry("data.json");
        using (var writer = new StreamWriter(data.Open()))
            writer.Write("""{"symbols":[{"className":"f_glas231_fla.MainTimeline","frames":[{}]},{"className":"f_glas231","path":"symbols/2.png","type":0}]}""");
        archive.CreateEntryFromFile(compactPng, "symbols/2.png");
    }
    string compactOutput = Path.Combine(processorRoot, "compact-output");
    var compactResult = CostumePackageProcessor.ProcessOfficialZip(compactZip, "u_glas800100", "glas",
        compactOutput, false, "f_glas231");
    Check(compactResult.Success, "H5 compact symbol resolves by original symbol code");
    foreach (var staticLayer in new[] { "catalog.png", "head_front.png", "head_back.png" })
    {
        using var staticImage = SKBitmap.Decode(Path.Combine(compactOutput, staticLayer));
        Check(staticImage is { Width: 100, Height: 150 },
            "compact H5 symbol creates full-coordinate static layer: " + staticLayer);
    }
    using (var frontStatic = SKBitmap.Decode(Path.Combine(compactOutput, "head_front.png")))
    using (var backStatic = SKBitmap.Decode(Path.Combine(compactOutput, "head_back.png")))
    {
        Check(frontStatic.GetPixel(50, 75) == SKColors.Green &&
            backStatic.GetPixel(50, 75) == SKColors.Yellow,
            "compact static front/back use directions 3 and 7 rather than direction 1");
    }
    SKColor[] observed = new SKColor[4];
    int[] directionIds = { 1, 3, 5, 7 };
    for (int i = 0; i < directionIds.Length; i++)
    {
        using var cell = SKBitmap.Decode(Path.Combine(compactOutput, "dir" + directionIds[i] + "_head.png"));
        observed[i] = cell.GetPixel(20, 30);
    }
    Check(observed.Distinct().Count() == 4, "160x60 H5 sprite preserves all four direction cells without mirroring");
    string? realH5Package = Environment.GetEnvironmentVariable("YEGUO_REAL_H5_TEST_PACKAGE");
    if (!string.IsNullOrWhiteSpace(realH5Package) && File.Exists(realH5Package))
    {
        string realProbePng = Path.Combine(processorRoot, "real-h5-probe.png");
        var realInfo = H5CostumePackageCodec.ExtractPrimaryImage(realH5Package, realProbePng);
        string portraitPreview = Path.Combine(processorRoot, "real-h5-eye-portrait.png");
        Check(H5CostumePackageCodec.TryExtractEyePortrait(realH5Package, "f_glas231", portraitPreview),
            "native H5 eye animation can provide a full-size import preview");
        using (var portraitImage = SKBitmap.Decode(portraitPreview))
        {
            Check(portraitImage is { Width: 100, Height: 150 },
                "native eye import preview uses 100x150 pixels");
            int facePixels = 0, misplacedPixels = 0;
            for (int y = 0; y < portraitImage.Height; y++)
            for (int x = 0; x < portraitImage.Width; x++)
            {
                if (portraitImage.GetPixel(x,y).Alpha <= 8) continue;
                if (y >= 30 && y <= 53) facePixels++;
                if (y > 59) misplacedPixels++;
            }
            Check(facePixels > 150 && misplacedPixels == 0,
                "eye preview pixels align with the native head, without lower-face artifacts");
        }
        using var realImage = SKBitmap.Decode(realProbePng);
        Check(realInfo.Code == "f_glas231" && realImage is { Width: 160, Height: 60 },
            "real local PicaTown H5 f_glas231 package parses to its 160x60 primary symbol");

        Console.WriteLine("PASS: real local f_glas231 H5 ZIP parsed without modifying source");
    }
    string? realRoot = Environment.GetEnvironmentVariable("YEGUO_REAL_H5_TEST_ROOT");
    if (!string.IsNullOrWhiteSpace(realRoot) && Directory.Exists(realRoot))
    {
        var cases = new[] {
            (Code: "f_cset3589", Part: "cset", Expected: "dir3_body.png"),
            (Code: "f_hair3824", Part: "hair", Expected: "dir3_head.png"),
            (Code: "f_glas231", Part: "glas", Expected: "dir3_head.png"),
            (Code: "f_mask1187", Part: "mask", Expected: "dir3_head.png")
        };
        string realTemp = Path.Combine(processorRoot, "real-h5-matrix");
        var realPackages = cases.Select(x => Path.Combine(realRoot, x.Code, "asset.zip")).ToArray();
        Check(realPackages.All(File.Exists), "test fixtures contain actual suit, hair, glasses and mask H5 ZIPs");
        // Existing user imports can retain raw symbol codes as labels.
        // Only placeholder names whose saved ZIP confirms that same official code get upgraded.
        string legacyNamesData = Path.Combine(realTemp, "legacy-names", "data");
        string legacyNamesAssets = Path.Combine(realTemp, "legacy-names", "assets");
        Directory.CreateDirectory(legacyNamesData);
        Directory.CreateDirectory(legacyNamesAssets);
        var oldNames = new[] {
            new DiyGarment { Id = 1800000000, Serial = 800000, Sex = 2, Part = "hair", Name = "f_hair3824" },
            new DiyGarment { Id = 1800000001, Serial = 800000, Sex = 2, Part = "glas", Name = "f_glas231" },
            new DiyGarment { Id = 1800000002, Serial = 800001, Sex = 2, Part = "hair", Name = "玩家自己命名" }
        };
        File.WriteAllText(Path.Combine(legacyNamesData, "diy_garments.json"),
            System.Text.Json.JsonSerializer.Serialize(oldNames));
        foreach (var item in oldNames)
        {
            string folder = Path.Combine(legacyNamesAssets, DiyGarmentLibrary.Code(item));
            Directory.CreateDirectory(folder);
            string srcCode = item.Part == "glas" ? "f_glas231" : "f_hair3824";
            File.Copy(Path.Combine(realRoot, srcCode, "asset.zip"), Path.Combine(folder, "asset.zip"));
        }
        Check(DiyGarmentLibrary.FillMissingOfficialNames(legacyNamesData, legacyNamesAssets, officialNameIndex) == 2,
            "existing original H5 code placeholders get upgraded through official name index");
        var renamed = DiyGarmentLibrary.Load(legacyNamesData);
        Check(renamed.Single(x => x.Id == 1800000000).Name == "邂逅亚特兰女发" &&
              renamed.Single(x => x.Id == 1800000001).Name == "酸奶不郁郁女眸" &&
              renamed.Single(x => x.Id == 1800000002).Name == "玩家自己命名" &&
              File.Exists(Path.Combine(legacyNamesData, "diy_garments.json.before-official-names.bak")),
              "legacy H5 name repair preserves user labels and creates original index backup");
        Check(DiyGarmentLibrary.FillMissingOfficialNames(legacyNamesData, legacyNamesAssets, officialNameIndex) == 0,
            "official name backfill is idempotent");
        var realCandidates = DiyBatchImport.Scan(realPackages, Path.Combine(realTemp, "scan"));
        Check(realCandidates.Single(x => x.PackageCode == "f_glas231").Name == "酸奶不郁郁女眸" &&
              realCandidates.Single(x => x.PackageCode == "f_hair3824").Name == "邂逅亚特兰女发",
              "real ZIP batch scanner displays official names by H5 code");
        Check(realCandidates.Count == cases.Length, "all four real H5 ZIPs are scanned");
        foreach (var realCase in cases)
        {
            var candidate = realCandidates.Single(x => x.PackageCode == realCase.Code);
            Check(candidate.Part == realCase.Part && candidate.Sex == 2 && candidate.PackagePath != null &&
                H5CostumePackageCodec.IsSupportedImage(candidate.Path, realCase.Part),
                "real H5 candidate preserves type, sex, package reference and image structure: " + realCase.Code);
        }
        var result = DiyBatchImport.Import(realCandidates, null, null,
            Path.Combine(realTemp, "data"), Path.Combine(realTemp, "costumes"),
            Array.Empty<(int Id,int Serial,string Part,int Sex)>());
        Check(result.Imported == cases.Length && result.Skipped == 0,
            "real H5 package import succeeds for suit, hair, glasses, mask: " + string.Join("; ", result.Messages));
        var registered = DiyGarmentLibrary.Load(Path.Combine(realTemp, "data"));
        foreach (var realCase in cases)
        {
            var candidate = realCandidates.Single(x => x.PackageCode == realCase.Code);
            var added = registered.Single(x => x.Name == candidate.Name && x.Part == realCase.Part);
            string folder = Path.Combine(realTemp, "costumes", DiyGarmentLibrary.Code(added));
            Check(File.Exists(Path.Combine(folder, "asset.zip")) &&
                File.Exists(Path.Combine(folder, realCase.Expected)) &&
                File.Exists(Path.Combine(folder, "catalog.png")),
                "real H5 package preserves source ZIP and wearable direction frames: " + realCase.Code);
            using var frame = SKBitmap.Decode(Path.Combine(folder, realCase.Expected));
            Check(frame is { Width: 40, Height: 60 }, "direction layer uses native 40x60 pixel resolution");
            if (realCase.Code == "f_cset3589")
            {
                using var originalZip = ZipFile.OpenRead(Path.Combine(realRoot, realCase.Code, "asset.zip"));
                using var stream = originalZip.GetEntry("symbols/1.png")!.Open();
                using var originalSheet = SKBitmap.Decode(stream);
                foreach (var pose in new[]
                {
                    (File: "pose_front_arm_primary.png", Y: 120, Frames: 15),
                    (File: "pose_front_arm_secondary.png", Y: 180, Frames: 9),
                    (File: "pose_back_arm_primary.png", Y: 540, Frames: 15),
                    (File: "pose_back_arm_secondary.png", Y: 600, Frames: 9),
                    (File: "pose_front_leg.png", Y: 300, Frames: 12),
                    (File: "pose_back_leg.png", Y: 720, Frames: 12)
                })
                {
                    using var strip = SKBitmap.Decode(Path.Combine(folder, pose.File));
                    Check(strip is { Height: 60 } && strip.Width == pose.Frames * 40,
                        "native H5 pose strip keeps its exact frame dimensions: " + pose.File);
                    bool identical = true;
                    for (int py = 0; py < 60 && identical; py++)
                    for (int px = 0; px < pose.Frames * 40; px++)
                        if (strip.GetPixel(px, py) != originalSheet.GetPixel(px, pose.Y + py))
                        {
                            identical = false;
                            break;
                        }
                    Check(identical, "native H5 pose strip is pixel-identical to official ZIP: " + pose.File);
                }
            }
            if (realCase.Code == "f_glas231")
            {
                foreach (var staticLayer in new[] { "catalog.png", "head_front.png", "head_back.png" })
                {
                    using var staticImage = SKBitmap.Decode(Path.Combine(folder, staticLayer));
                    Check(staticImage is { Width: 100, Height: 150 },
                        "real compact glasses expose main-preview layer " + staticLayer);
                }
                // Native animation portrait positions the eyes at face level.
                // Upscaling a 40x60 direction cell incorrectly places them below the chin.
                using var fullEye = SKBitmap.Decode(Path.Combine(folder, "head_front.png"));
                int eyeAtFace = 0, eyeBelowFace = 0;
                for (int py = 0; py < fullEye.Height; py++)
                for (int px = 0; px < fullEye.Width; px++)
                {
                    if (fullEye.GetPixel(px, py).Alpha <= 8) continue;
                    if (py >= 30 && py < 53) eyeAtFace++;
                    if (py >= 59) eyeBelowFace++;
                }
                Check(eyeAtFace > 150 && eyeBelowFace == 0,
                    "real H5 eye portrait uses native 100x150 animation art rather than stretching small direction sprites");
                using var backEye = SKBitmap.Decode(Path.Combine(folder, "head_back.png"));
                Check(backEye.GetPixel(45, 34).Alpha == 0,
                    "back side excludes front-facing eyes");
                string assetRootForRealPreview = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
                using var realThumbnail = CatalogThumbnailRenderer.Build(
                    Path.Combine(folder, "catalog.png"), "glas", 2,
                    Path.Combine(assetRootForRealPreview, "Assets", "ActorBase"));
                int visiblePixels = 0;
                for (int y = 0; y < realThumbnail.Height; y++)
                for (int x = 0; x < realThumbnail.Width; x++)
                    if (realThumbnail.GetPixel(x, y).Alpha > 8) visiblePixels++;
                Check(visiblePixels > 500,
                    "real compact H5 glasses catalog thumbnail composites on the character head");
            }
        }
        string realBundle = Path.Combine(realTemp, "real-fixtures-export.zip");
        H5CostumePackageCodec.ExportBundle(registered,
            Path.Combine(realTemp, "costumes"), realBundle);
        var bundleCandidates = DiyBatchImport.Scan(new[] { realBundle },
            Path.Combine(realTemp, "bundle-scan"));
        Check(bundleCandidates.Count == cases.Length, "real H5 source packages export as a four-item portable bundle");
        var restored = DiyBatchImport.Import(bundleCandidates, null, null,
            Path.Combine(realTemp, "restored-data"), Path.Combine(realTemp, "restored-costumes"),
            Array.Empty<(int Id,int Serial,string Part,int Sex)>());
        Check(restored.Imported == cases.Length && restored.Skipped == 0,
            "real H5 four-item bundle roundtrip succeeded: " + string.Join("; ", restored.Messages));
        var restoredItems = DiyGarmentLibrary.Load(Path.Combine(realTemp, "restored-data"));
        Check(restoredItems.Select(x => x.Part).OrderBy(x => x).SequenceEqual(
            cases.Select(x => x.Part).OrderBy(x => x)),
            "real H5 bundle restored original clothing categories");
        foreach (var restoredItem in restoredItems)
        {
            var restoredFolder = Path.Combine(realTemp, "restored-costumes", DiyGarmentLibrary.Code(restoredItem));
            Check(File.Exists(Path.Combine(restoredFolder, "asset.zip")) &&
                Directory.GetFiles(restoredFolder, "dir*_*.png").Length >= 4,
                "real H5 bundle preserves raw ZIP and directional wearable sprites");
        }
        Console.WriteLine("PASS: real H5 four-type export/reimport preserved raw packages and wearing layers");
        Console.WriteLine("PASS: real H5 suit/hair/glasses/mask scan, import and directional layers in isolated temp storage");
    }
    Console.WriteLine("PASS: H5 native package parsing, compact four-direction frames and export/import roundtrip");
    Console.WriteLine("PASS: Skia resource package processing");
}
finally
{
    try { Directory.Delete(processorRoot, true); } catch { }
}

var assetRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
var actorModelPath = Path.Combine(assetRoot, "Assets", "ActorBase");
var headFixture = Path.Combine(Path.GetTempPath(), "yeguo-head-thumbnail-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(headFixture);
    var catalogPath = Path.Combine(headFixture, "catalog.png");
    using (var sprite = new SKBitmap(100, 150))
    {
        sprite.Erase(SKColors.Transparent);
        sprite.SetPixel(48, 30, SKColors.Magenta);
        using var encoded = sprite.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(catalogPath, encoded.ToArray());
    }

    // Full-coordinate hair, face and hat sprites must use the common head model,
    // not only the old small-sprite heuristic. A body item must remain raw.
    foreach (var part in new[] { "hair", "hats", "mask", "glas", "bear" })
    {
        using var thumbnail = CatalogThumbnailRenderer.Build(catalogPath, part, 2, actorModelPath);
        Check(thumbnail.Width == 80 && thumbnail.Height == 80, "head thumbnail dimensions " + part);
        int colored = 0;
        for (int y = 0; y < thumbnail.Height; y++)
        for (int x = 0; x < thumbnail.Width; x++)
            if (thumbnail.GetPixel(x, y).Alpha > 8) colored++;
        Check(colored > 500, "head model present under " + part);
    }

    // Older H5 caches have a 160x160 catalog and only directional head layers.
    // They must still render on the character head without forcing a cache rebuild.
    var legacyHeadFolder = Path.Combine(headFixture, "legacy-compact");
    Directory.CreateDirectory(legacyHeadFolder);
    using (var legacyCatalog = new SKBitmap(160, 160, SKColorType.Bgra8888, SKAlphaType.Premul))
    {
        legacyCatalog.Erase(SKColors.Transparent);
        legacyCatalog.SetPixel(80, 80, SKColors.Magenta);
        using var encoded = legacyCatalog.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(legacyHeadFolder, "catalog.png"), encoded.ToArray());
    }
    foreach (var pair in new[] { ("dir3_head.png", SKColors.Cyan), ("dir7_head.png", SKColors.Yellow) })
    {
        using var direction = new SKBitmap(40, 60, SKColorType.Bgra8888, SKAlphaType.Premul);
        direction.Erase(SKColors.Transparent);
        direction.SetPixel(20, 10, pair.Item2);
        using var encoded = direction.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(legacyHeadFolder, pair.Item1), encoded.ToArray());
    }
    using (var legacyThumbnail = CatalogThumbnailRenderer.Build(
        Path.Combine(legacyHeadFolder, "catalog.png"), "glas", 2, actorModelPath))
    {
        int visiblePixels = 0;
        for (int y = 0; y < legacyThumbnail.Height; y++)
        for (int x = 0; x < legacyThumbnail.Width; x++)
            if (legacyThumbnail.GetPixel(x, y).Alpha > 8) visiblePixels++;
        Check(visiblePixels > 500,
            "legacy compact H5 glasses use direction 3 and compose with a head model");
    }

    using var rawBody = CatalogThumbnailRenderer.Build(catalogPath, "clot", 2, actorModelPath);
    int rawColored = 0;
    for (int y = 0; y < rawBody.Height; y++)
    for (int x = 0; x < rawBody.Width; x++)
        if (rawBody.GetPixel(x, y).Alpha > 8) rawColored++;
    Check(rawColored < 200, "non-head item does not receive a head model");
}
finally
{
    try { Directory.Delete(headFixture, true); } catch { }
}
Console.WriteLine("PASS: thumbnail head model composition and non-head fallback");
var dynamicFolder = Path.Combine(assetRoot, "Assets", "Dynamic", "f_glas103");
var motionJson = Path.Combine(assetRoot, "data", "costume_motion_timing.json");
Check(Directory.Exists(dynamicFolder) && File.Exists(motionJson), "dynamic test resources are present");
using (var motionDocument = System.Text.Json.JsonDocument.Parse(File.ReadAllText(motionJson)))
{
    var steps = System.Text.Json.JsonSerializer.Deserialize<List<MotionFrameStep>>(
        motionDocument.RootElement.GetProperty("blink4").GetRawText())!;
    Check(steps.Count == 4, "real blink4 motion metadata");
    Check(MotionFrameSelector.SelectFrame(steps, 0) == 1, "real blink initial frame");
    Check(MotionFrameSelector.SelectFrame(steps, 10000) == 2, "real blink transition");
    Check(MotionFrameSelector.SelectFrame(steps, 10400) == 3, "real blink third frame");
    Check(MotionFrameSelector.SelectFrame(steps, 11000) == 4, "real blink fourth frame");
    Check(MotionFrameSelector.SelectFrame(steps, 11400) == 1, "real blink loop");
    var frameContents = new HashSet<string>();
    foreach (int frame in new[] { 1, 2, 3, 4 })
    {
        string path = Path.Combine(dynamicFolder, MotionFrameSelector.GetFrameFileName(frame));
        Check(File.Exists(path), "real blink frame path: " + frame);
        using var decoded = SKBitmap.Decode(path);
        Check(decoded != null && decoded.Width == 100 && decoded.Height == 150,
            "real blink sprite format: " + frame);
        frameContents.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))));
    }
    Check(frameContents.Count >= 2, "real blink frames differ");
}
Console.WriteLine("PASS: real dynamic costume frames and timing");
var slowBlink = MotionFrameSelector.PreviewSteps("blink8", Enumerable.Range(1, 8).ToArray(), null, false);
Check(slowBlink.Count == 8 && slowBlink.All(x => x.duration == 750), "all eight eye frames play at a slower cadence");
var blinkDwell = MotionFrameSelector.PreviewSteps("blink4", Enumerable.Range(1, 4).ToArray(), null, false);
Check(blinkDwell[0].duration == 12500, "blink holds its neutral pose rather than looping rapidly");
var sparseMotion = MotionFrameSelector.PreviewSteps(null, new[] { 1, 3, 5 }, null, false);
Check(sparseMotion.Count == 3 && MotionFrameSelector.SelectFrame(sparseMotion, 800) == 5, "motion works even with missing metadata or frame numbers");
var authoredMotion = MotionFrameSelector.PreviewSteps("authored", new[] { 1, 2 },
    new[] { new MotionFrameStep { frame = 1, duration = 200 }, new MotionFrameStep { frame = 2, duration = 500 } }, true);
Check(authoredMotion[0].duration == 200 && authoredMotion[1].duration == 500, "DIY animation durations are not slowed");
var localMotionRoot = Environment.GetEnvironmentVariable("YEGUO_MOTION_TEST_ROOT");
if (Directory.Exists(localMotionRoot))
{
    foreach (var (code, part, bigFrames, smallFrames) in new[]
    {
        ("u_glas163", "glas", 8, 8), ("u_glas164", "glas", 8, 8), ("f_glas119", "glas", 6, 6),
        ("u_hats1617", "hats", 8, 8), ("u_mask1342", "mask", 4, 4),
        ("u_cset4740", "cset", 0, 4), ("u_cset3833", "cset", 0, 10), ("u_cset4389", "cset", 4, 4)
    })
    {
        var zip = Path.Combine(localMotionRoot!, code, "asset.zip");
        if (!File.Exists(zip)) continue;
        var target = Path.Combine(Path.GetTempPath(), "yg-motion-" + Guid.NewGuid().ToString("N"));
        try
        {
            Check(CostumePackageProcessor.ProcessOfficialZip(zip, code, part, target).Success, code + " parses");
            Check(Directory.EnumerateFiles(target, "*.png").Count(x => int.TryParse(Path.GetFileNameWithoutExtension(x), out _)) == bigFrames, code + " large animation count");
            Check(Directory.EnumerateFiles(target, "small_dir3_*.png").Count() == smallFrames, code + " small animation count");
        }
        finally { if (Directory.Exists(target)) Directory.Delete(target, true); }
    }
}
var suitFrameFolder = Path.Combine(assetRoot, "Assets", "Dynamic", "u_cset4388");
using (var suitMeta = System.Text.Json.JsonDocument.Parse(
    File.ReadAllText(Path.Combine(suitFrameFolder, "meta.json"))))
{
    string motionName = suitMeta.RootElement.GetProperty("motionName").GetString()!;
    using var timingDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(motionJson));
    Check(timingDoc.RootElement.TryGetProperty(motionName, out var timings), "real suit motion schedule");
    var suitSteps = System.Text.Json.JsonSerializer.Deserialize<List<MotionFrameStep>>(timings.GetRawText())!;
    Check(suitSteps.Count > 1, "real suit has multiple steps");
    foreach (var frameFile in Directory.EnumerateFiles(suitFrameFolder, "*.png"))
    {
        using var sprite = SKBitmap.Decode(frameFile);
        Check(sprite != null && sprite.Width == 100 && sprite.Height == 150,
            "real suit dynamic sprite: " + Path.GetFileName(frameFile));
    }
}
Console.WriteLine("PASS: real dynamic full-suit frames");

// YeGuo real 4-frame eye atlas regression
var realEyeZip = Environment.GetEnvironmentVariable("YEGUO_EYE_TEST_ZIP") ?? "";
if (File.Exists(realEyeZip))
{
    var tmpEye = Path.Combine(Path.GetTempPath(), "yeguo-eye-real-" + Guid.NewGuid().ToString("N"));
    var eyeProcessed = CostumePackageProcessor.ProcessOfficialZip(realEyeZip, "f_glas800000", "glas", tmpEye, false, "f_glas231");
    Check(eyeProcessed.Success, "real eye zip processes");
    for (int i = 0; i < 4; i++)
    {
        var path = Path.Combine(tmpEye, $"head_front_eye_{i}.png");
        using var frame = SKBitmap.Decode(path);
        Check(frame is { Width: 100, Height: 150 }, "real H5 eye animation frame " + i);
    }
    Console.WriteLine("PASS: real H5 eye four-frame extraction -> " + tmpEye);
}
AnimationImportSmoke.Run();
SnapshotExportSmoke.Run();
PoseImportSmoke.Run();
RigGenerationSmoke.Run();

static void VerifyPartialDiy()
{
    string root = Path.Combine(Path.GetTempPath(), "yg-partial-diy-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        string input = Path.Combine(root, "one.png"), atlas = Path.Combine(root, "draft.png");
        using (var image = new SKBitmap(20, 30))
        {
            image.Erase(SKColors.Magenta);
            using var png = SKImage.FromBitmap(image);
            using var encoded = png.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(input, encoded.ToArray());
        }
        DiyAtlasDraft.Place(input, null, atlas, "preview-head", false);
        var check = DiyAtlasDraft.Inspect(atlas, "hair");
        Check(check.CanImportLocally && !check.CanWearInSimulator, "portrait-only hair can enter local wardrobe");
        string empty = Path.Combine(root, "empty.png");
        DiyAtlasDraft.CreateEmpty(empty);
        Check(!DiyAtlasDraft.Inspect(empty, "hair").CanImportLocally, "fully empty static material rejected");
        Check(!DiyAtlasDraft.Inspect(input, "hair").ValidFormat, "invalid format still rejected");
        var result = DiyBatchImport.Import(new[] {
            new DiyBatchCandidate(atlas, "半成品发型", "hair", 2, input),
            new DiyBatchCandidate(empty, "空白发型", "hair", 2, input)
        }, null, null, Path.Combine(root, "data"), Path.Combine(root, "cache"),
            Array.Empty<(int Id,int Serial,string Part,int Sex)>());
        Check(result.Imported == 1 && result.Skipped == 1, "real local partial import succeeds; empty rejected");
        var entry = DiyGarmentLibrary.Load(Path.Combine(root, "data")).Single();
        Check(entry.Name == "半成品发型", "explicit garment name persisted");
        string folder = Path.Combine(root, "cache", DiyGarmentLibrary.Code(entry));
        Check(File.Exists(Path.Combine(folder, "asset.zip")), "partial package generated");
        using var blankDirection = SKBitmap.Decode(Path.Combine(folder, "dir3_head.png"));
        Check(blankDirection.Pixels.All(pixel => pixel.Alpha == 0), "missing direction stays transparent");
        Console.WriteLine("PASS: partial DIY import, explicit name, unchanged empty directions, invalid/empty guards");
    }
    finally { Directory.Delete(root, true); }
}
