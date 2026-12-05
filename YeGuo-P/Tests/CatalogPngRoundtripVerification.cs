using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal static class CatalogPngRoundtripVerification
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "yeguo-catalog-roundtrip-" + Guid.NewGuid().ToString("N"));
        string sourceRoot = Path.Combine(root, "layers");
        string scanRoot = Path.Combine(root, "scan");
        string dataFolder = Path.Combine(root, "data");
        string costumeFolder = Path.Combine(root, "costumes");
        Directory.CreateDirectory(sourceRoot);

        try
        {
            foreach (string part in DiyGarmentLibrary.Parts)
            {
                string partFolder = Path.Combine(sourceRoot, part);
                Directory.CreateDirectory(partFolder);
                foreach (var layer in RequiredLayers(part))
                    Paint(Path.Combine(partFolder, layer.Name), layer.Width, layer.Height, layer.Color);

                if (part == "hair")
                    Paint(Path.Combine(partFolder, "head_back.png"), 100, 150, new SKColor(190, 110, 80));

                var export = CatalogPngExporter.Create(part,
                    name => File.Exists(Path.Combine(partFolder, name)) ? Path.Combine(partFolder, name) : null);
                string pngPath = Path.Combine(root, "f_" + part + "000_roundtrip.png");
                File.WriteAllBytes(pngPath, export.Png);
                using (var atlas = SKBitmap.Decode(pngPath))
                {
                    Check(atlas is { Width: 700, Height: 840 }, part + " exports a standard 700×840 atlas");
                    Check(atlas.GetPixel(699, 839).Alpha == 0, part + " leaves unrelated atlas cells transparent");
                    if (part is "clot" or "coat" or "cset")
                        Check(EmptyRect(atlas, 40, 120, 560, 60) && EmptyRect(atlas, 0, 180, 600, 60) &&
                              EmptyRect(atlas, 40, 540, 560, 60) && EmptyRect(atlas, 0, 600, 600, 60),
                            part + " exports only the neutral front/back arm cells, not action strips");
                    if (part is "pant" or "cset")
                        Check(EmptyRect(atlas, 40, 300, 440, 60) && EmptyRect(atlas, 40, 720, 440, 60),
                            part + " exports only the neutral front/back leg cells, not action strips");
                }

                var inspection = DiyAtlasDraft.Inspect(pngPath, part);
                Check(inspection.CanWearInSimulator, part + " exported atlas passes the real DIY import gate");

                var candidates = DiyBatchImport.Scan(new[] { pngPath }, Path.Combine(scanRoot, part));
                Check(candidates.Count == 1 && candidates[0].Part == part && candidates[0].Sex == 2 &&
                      candidates[0].Name == "roundtrip",
                    part + " filename auto-recognizes part/sex and strips the export code from the display name");

                var imported = DiyBatchImport.Import(candidates, null, null, dataFolder, costumeFolder,
                    Array.Empty<(int Id, int Serial, string Part, int Sex)>());
                Check(imported.Imported == 1 && imported.Skipped == 0,
                    part + " exported PNG reimports through DiyBatchImport");

                var item = DiyGarmentLibrary.Load(dataFolder).Single(x => x.Part == part);
                string itemFolder = Path.Combine(costumeFolder, DiyGarmentLibrary.Code(item));
                Check(File.Exists(Path.Combine(itemFolder, "source.png")) &&
                      File.Exists(Path.Combine(itemFolder, "asset.zip")) &&
                      File.Exists(Path.Combine(itemFolder, "catalog.png")),
                    part + " creates the normal DIY source, preview and H5 package");

                using (var package = ZipFile.OpenRead(Path.Combine(itemFolder, "asset.zip")))
                    Check(package.GetEntry("data.json") != null && package.GetEntry("library.json") != null &&
                          package.GetEntry("symbols/1.png") != null,
                        part + " creates a re-importable H5 asset package");

                if (part is "clot" or "coat" or "cset")
                    Check(File.Exists(Path.Combine(itemFolder, "pose_front_arm_primary.png")) && HasPaint(Path.Combine(itemFolder, "pose_front_arm_primary.png")),
                        part + " retains the neutral arm frame in the standard pose strip");
                if (part is "pant" or "cset")
                    Check(File.Exists(Path.Combine(itemFolder, "pose_front_leg.png")) && HasPaint(Path.Combine(itemFolder, "pose_front_leg.png")),
                        part + " retains the neutral leg frame in the standard pose strip");

                Console.WriteLine("PASS: " + part + " 700×840 export -> normal DIY import -> H5 package");
            }

            // Exercise one real downloaded H5 cache, not only synthetic fixtures.
            string realCache = Path.Combine(Directory.GetCurrentDirectory(), "bin", "Release", "net10.0",
                "resources", "h5_costumes", "f_clot001");
            if (Directory.Exists(realCache))
            {
                var realExport = CatalogPngExporter.Create("clot",
                    name => File.Exists(Path.Combine(realCache, name)) ? Path.Combine(realCache, name) : null);
                string realPng = Path.Combine(root, "f_clot000_real-cache.png");
                File.WriteAllBytes(realPng, realExport.Png);
                Check(DiyAtlasDraft.Inspect(realPng, "clot").CanWearInSimulator,
                    "real official cache produces an importable DIY atlas");
                var realCandidates = DiyBatchImport.Scan(new[] { realPng }, Path.Combine(scanRoot, "real"));
                var realImport = DiyBatchImport.Import(realCandidates, null, null,
                    Path.Combine(root, "real-data"), Path.Combine(root, "real-costumes"),
                    Array.Empty<(int Id, int Serial, string Part, int Sex)>());
                Check(realImport.Imported == 1, "real official cache export reimports through DIY workflow");
                Console.WriteLine("PASS: real f_clot001 cache export -> normal DIY import");
            }
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static (string Name, int Width, int Height, SKColor Color)[] RequiredLayers(string part)
    {
        SKColor preview = new(120, 160, 210);
        SKColor front = new(80, 180, 120);
        SKColor back = new(210, 120, 90);
        SKColor armFront = new(120, 190, 220);
        SKColor armBack = new(180, 130, 210);
        SKColor legFront = new(220, 180, 80);
        SKColor legBack = new(180, 100, 120);
        return part switch
        {
            "hair" or "hats" or "bear" or "glas" or "mask" => new[]
            {
                ("head_front.png",100,150,preview), ("dir3_head.png",40,60,front), ("dir7_head.png",40,60,back)
            },
            "clot" or "coat" => new[]
            {
                ("body.png",100,150,preview), ("dir3_body.png",40,60,front), ("dir7_body.png",40,60,back),
                ("dir3_arm.png",40,60,armFront), ("dir7_arm.png",40,60,armBack)
            },
            "pant" => new[]
            {
                ("body.png",100,150,preview), ("dir3_leg.png",40,60,legFront), ("dir7_leg.png",40,60,legBack)
            },
            "cset" => new[]
            {
                ("body.png",100,150,preview), ("dir3_body.png",40,60,front), ("dir7_body.png",40,60,back),
                ("dir3_arm.png",40,60,armFront), ("dir7_arm.png",40,60,armBack),
                ("dir3_leg.png",40,60,legFront), ("dir7_leg.png",40,60,legBack)
            },
            "wing" => new[]
            {
                ("wing_mask.png",100,150,preview), ("dir3_wing.png",40,60,front), ("dir7_wing.png",40,60,back)
            },
            _ => throw new InvalidOperationException(part)
        };
    }

    private static bool EmptyRect(SKBitmap image, int x, int y, int width, int height)
    {
        for (int py = y; py < y + height; py++)
            for (int px = x; px < x + width; px++)
                if (image.GetPixel(px, py).Alpha > 0) return false;
        return true;
    }
    private static bool HasPaint(string path)
    {
        using var image = SKBitmap.Decode(path);
        if (image == null) return false;
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                if (image.GetPixel(x, y).Alpha > 0) return true;
        return false;
    }
    private static void Paint(string path, int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        for (int y = height / 5; y < height * 4 / 5; y++)
            for (int x = width / 5; x < width * 4 / 5; x++)
                bitmap.SetPixel(x, y, color);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, png.ToArray());
    }
}
