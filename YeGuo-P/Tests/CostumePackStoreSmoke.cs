using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using SkiaSharp;
using YeGuo.UI.Prototype;

internal static class CostumePackStoreSmoke
{
    public static void Run()
    {
        const string code = "u_cset999999999";
        string root = Path.Combine(Path.GetTempPath(), "yeguo-costume-pack-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "source");
        string materialized = Path.Combine(CostumePackStore.MaterializedRoot, code);
        string pack = CostumePackStore.PackPath(code);
        string overrideDirectory = Path.Combine(ResourcePaths.CostumeCache, code);
        try
        {
            Directory.CreateDirectory(source);
            using (var bitmap = new SKBitmap(100, 150, SKColorType.Bgra8888, SKAlphaType.Premul))
            {
                bitmap.Erase(new SKColor(90, 130, 180, 255));
                using var image = SKImage.FromBitmap(bitmap);
                using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(Path.Combine(source, "catalog.png"), encoded.ToArray());
            }
            File.WriteAllText(Path.Combine(source, "body.png"), "body-fixture");
            using (var zip = ZipFile.Open(Path.Combine(source, "asset.zip"), ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("data.json").Open()))
                writer.Write("{\"symbols\":[]}");

            Check(CostumePackStore.PackDirectory(code, source, removeSource: true), "costume folder packed");
            Check(!Directory.Exists(source), "source folder removed only after verified pack commit");
            Check(CostumePackStore.IsPacked(code), "pack discoverable by costume code");
            Check(CostumePackStore.ContainsEntry(code, "catalog.png"), "catalog entry indexed");
            using (var thumbnail = CatalogThumbnailRenderer.Build(
                ResourcePaths.CostumeAssetUri(code, "catalog.png"), "clot", 2, root))
                Check(thumbnail.Width == 80 && thumbnail.Height == 80, "catalog thumbnail decodes directly from pack");
            Check(!Directory.Exists(Path.Combine(CostumePackStore.MaterializedRoot, code)),
                "catalog thumbnail read does not unpack preview files to disk");
            using (var stream = CostumePackStore.OpenEntry(code, "body.png"))
            using (var reader = new StreamReader(stream!))
                Check(reader.ReadToEnd() == "body-fixture", "direct packed entry read");
            string archiveHash;
            using (var stream = CostumePackStore.OpenEntry(code, "asset.zip"))
                archiveHash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream!));
            var record = new OfficialCostumeRecord(code, "cset", "https://example.invalid/asset.zip", archiveHash, false);
            Check(OfficialResourceSnapshot.Inspect(record, Path.Combine(ResourcePaths.CostumeCache, code), null) ==
                OfficialCacheStatus.Complete, "packed official archive and preview pass manifest audit");
            string? cached = CostumePackStore.MaterializeFile(code, "asset.zip");
            Check(cached != null && File.Exists(cached), "path-based source archive materialized");
            string directory = CostumePackStore.MaterializeDirectory(code);
            Check(File.Exists(Path.Combine(directory, "catalog.png")) &&
                new FileInfo(Path.Combine(directory, "catalog.png")).Length > 0,
                "whole costume directory materialized for legacy path consumers");
            Check(CostumePackStore.RemoveEntry(code, "asset.zip"), "single packed entry can be removed");
            Check(!CostumePackStore.ContainsEntry(code, "asset.zip") &&
                CostumePackStore.ContainsEntry(code, "catalog.png"), "entry removal preserves other previews");
            Directory.CreateDirectory(overrideDirectory);
            File.WriteAllText(Path.Combine(overrideDirectory, "player_override.flag"), "test");
            Check(!CostumePackStore.ContainsEntry(code, "body.png"),
                "player override never silently falls back to official packed files");
            Console.WriteLine("PASS: official costume pack create/read/materialize/remove, override isolation and safe source cleanup");
        }
        finally
        {
            try { if (File.Exists(pack)) File.Delete(pack); } catch { }
            try { if (Directory.Exists(overrideDirectory)) Directory.Delete(overrideDirectory, true); } catch { }
            try { if (Directory.Exists(materialized)) Directory.Delete(materialized, true); } catch { }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
}