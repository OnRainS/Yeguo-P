using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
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
            Check(CostumePackStore.HasPackedCatalog(code) &&
                ResourcePaths.AssetExists(ResourcePaths.CostumeAssetUri(code, "catalog.png")),
                "validated packed catalog uses the fast existence path");
            var layers = CostumePackStore.PreviewLayers(code);
            Check(layers.Contains(ResourcePaths.CostumeAssetUri(code, "body.png")) &&
                !layers.Contains(ResourcePaths.CostumeAssetUri(code, "asset.zip")),
                "preview layer enumeration returns virtual PNGs without extracting the pack");
            string packedBodyUri = ResourcePaths.CostumeAssetUri(code, "body.png");
            Check(!File.Exists(packedBodyUri) && ResourcePaths.AssetExists(packedBodyUri),
                "packed costume URI is detected by the resource abstraction, not File.Exists");
            using (var packedBody = ResourcePaths.OpenAssetRead(packedBodyUri))
            using (var reader = new StreamReader(packedBody))
                Check(reader.ReadToEnd() == "body-fixture", "packed costume body sprite can be read through its virtual URI");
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
            Check(!CostumePackStore.RemoveEntry(code, "asset.zip", new string('0', 32)) &&
                CostumePackStore.ContainsEntry(code, "asset.zip"), "wrong digest cannot prune packed archive");
            Check(CostumePackStore.RemoveEntry(code, "asset.zip", archiveHash), "verified packed archive can be pruned");
            Check(!CostumePackStore.ContainsEntry(code, "asset.zip") &&
                CostumePackStore.ContainsEntry(code, "catalog.png"), "entry removal preserves other previews");
            Check(OfficialResourceSnapshot.Inspect(record, overrideDirectory, null) == OfficialCacheStatus.Complete &&
                OfficialResourceSnapshot.Inspect(record, overrideDirectory, null, requireArchive: true) == OfficialCacheStatus.MissingArchive,
                "pruned packed preview passes audit but full import requires ZIP");
            Check(OfficialResourceSnapshot.Inspect(record with { Hash = new string('0', 32) }, overrideDirectory, null) ==
                OfficialCacheStatus.OutdatedArchive, "new official version invalidates pruned pack");
            Check(CostumePackStore.MaterializeFile(code, "asset.zip") == null, "pruned archive is not returned from stale materialization");
            Directory.CreateDirectory(overrideDirectory);
            File.WriteAllText(Path.Combine(overrideDirectory, "player_override.flag"), "test");
            Check(!CostumePackStore.HasPackedCatalog(code) &&
                !ResourcePaths.AssetExists(ResourcePaths.CostumeAssetUri(code, "catalog.png")),
                "player override disables the packed catalog fast path");
            Check(!CostumePackStore.ContainsEntry(code, "body.png"),
                "player override never silently falls back to official packed files");
            Console.WriteLine("PASS: official costume pack create/read/materialize/remove, override isolation and safe source cleanup");
            VerifyParallelPacking(root);
            VerifyDirectPacking(root);
            VerifyYingPacking(root);
            VerifyLargeStreamPacking();
        }
        finally
        {
            try { if (File.Exists(pack)) File.Delete(pack); } catch { }
            try { if (Directory.Exists(overrideDirectory)) Directory.Delete(overrideDirectory, true); } catch { }
            try { if (Directory.Exists(materialized)) Directory.Delete(materialized, true); } catch { }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    private static void VerifyParallelPacking(string root)
    {
        string[] codes = Enumerable.Range(0, 24).Select(i => "u_cset999999" + i.ToString("000")).ToArray();
        string[] folders = codes.Select(code => Path.Combine(root, code)).ToArray();
        try
        {
            Parallel.For(0, codes.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
            {
                Directory.CreateDirectory(folders[i]);
                File.WriteAllText(Path.Combine(folders[i], "catalog.png"), codes[i]);
                File.WriteAllText(Path.Combine(folders[i], "asset.zip"), "fixture");
                Check(CostumePackStore.PackDirectory(codes[i], folders[i], true), "parallel pack committed");
                Check(!Directory.Exists(folders[i]), "parallel pack source removed");
                using var input = CostumePackStore.OpenEntry(codes[i], "catalog.png");
                using var reader = new StreamReader(input!);
                Check(reader.ReadToEnd() == codes[i], "parallel pack isolated");
            });
            Console.WriteLine("PASS: 24 independent costumes packed concurrently without cross-contamination");
        }
        finally
        {
            foreach (string code in codes) File.Delete(CostumePackStore.PackPath(code));
        }
    }

    private static void VerifyDirectPacking(string root)
    {
        const string code = "u_cset999999998";
        string zip = Path.Combine(root, "synthetic-source.zip");
        string disk = Path.Combine(root, "old-output");
        string absent = Path.Combine(root, "never-created");
        string pack = CostumePackStore.PackPath(code);
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("data.json").Open()))
                    writer.Write("{\"symbols\":[{\"className\":\"" + code + "\",\"path\":\"atlas.png\"}]}");
                using var atlas = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul);
                atlas.Erase(new SKColor(120, 85, 65, 255));
                using var image = SKImage.FromBitmap(atlas);
                using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = archive.CreateEntry("atlas.png").Open();
                encoded.SaveTo(stream);
            }
            var clock = Stopwatch.StartNew();
            Check(CostumePackageProcessor.ProcessOfficialZip(zip, code, "cset", disk).Success, "legacy preview generation");
            string hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(File.ReadAllBytes(zip)));
            File.WriteAllText(Path.Combine(disk, "source_hash.txt"), hash);
            double oldPreviewMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            Check(CostumePackageProcessor.GeneratePackedPreviews(zip, code, "cset", absent, false, entries).Success, "memory preview generation");
            Check(!Directory.Exists(absent), "no loose directory created");
            double memoryMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            using var memoryZip = new MemoryStream(File.ReadAllBytes(zip));
            var streamEntries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            Check(CostumePackageProcessor.GeneratePackedPreviews(memoryZip, code, "cset", absent, false, streamEntries).Success,
                "stream preview generation");
            Check(entries.Count == streamEntries.Count && entries.All(item => streamEntries.TryGetValue(item.Key, out var value) && item.Value.SequenceEqual(value)),
                "stream and path preview bytes identical");
            clock.Restart();
            CostumePackStore.CommitGeneratedPack(code, memoryZip, hash, streamEntries);
            Check(memoryZip.CanRead, "caller owns source stream");
            double packMs = clock.Elapsed.TotalMilliseconds;
            using var archiveRead = ZipFile.OpenRead(pack);
            var diskFiles = Directory.GetFiles(disk);
            Check(archiveRead.Entries.Count == diskFiles.Length, "identical packed entry count");
            foreach (string path in diskFiles)
            {
                using var input = archiveRead.GetEntry(Path.GetFileName(path))!.Open();
                using var content = new MemoryStream();
                input.CopyTo(content);
                Check(File.ReadAllBytes(path).SequenceEqual(content.ToArray()), "byte identical: " + Path.GetFileName(path));
            }
            Console.WriteLine($"PASS: direct pack has {diskFiles.Length} byte-identical entries; disk preview {oldPreviewMs:F1}ms, memory preview {memoryMs:F1}ms, direct pack {packMs:F1}ms");
        }
        finally { File.Delete(pack); }
    }

    private static void VerifyYingPacking(string root)
    {
        const string code = "u_ying999999996";
        string zipPath = Path.Combine(root, "ying-source.zip");
        string previewPath = Path.Combine(root, "ying-previews");
        string pack = CostumePackStore.PackPath(code);
        try
        {
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("data.json").Open()))
                    writer.Write("{\"symbols\":[{\"className\":\"" + code + "\",\"path\":\"atlas.png\"}]}");
                using var atlas = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul);
                atlas.Erase(new SKColor(120, 85, 65, 255));
                using var image = SKImage.FromBitmap(atlas);
                using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = archive.CreateEntry("atlas.png").Open();
                encoded.SaveTo(stream);
            }
            Check(CostumePackStore.IsValidCode(code), "ying official code accepted");
            Check(!CostumePackStore.IsValidCode("u_unknown999999996"), "unknown official code still rejected");
            var previews = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var processed = CostumePackageProcessor.GeneratePackedPreviews(zipPath, code, "ying", previewPath, true, previews);
            Check(processed.Success && previews.TryGetValue("catalog.png", out var catalog) && catalog.Length > 0,
                "ying preview generation");
            string hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(File.ReadAllBytes(zipPath)));
            using var source = new MemoryStream(File.ReadAllBytes(zipPath));
            CostumePackStore.CommitGeneratedPack(code, source, hash, previews);
            Check(CostumePackStore.IsPacked(code) && CostumePackStore.ContainsEntry(code, "catalog.png"),
                "ying official asset committed to pack store");
            using var packedZip = CostumePackStore.OpenEntry(code, "asset.zip");
            Check(Convert.ToHexString(System.Security.Cryptography.MD5.HashData(packedZip!)) == hash,
                "ying source archive preserved byte-for-byte");
            Console.WriteLine("PASS: ying official resource preview and packed-cache commit");
        }
        finally
        {
            try { File.Delete(pack); } catch { }
            try { if (Directory.Exists(previewPath)) Directory.Delete(previewPath, true); } catch { }
        }
    }

    private static void VerifyLargeStreamPacking()
    {
        const string code = "u_cset999999997";
        string pack = CostumePackStore.PackPath(code);
        try
        {
            using var input = new MemoryStream();
            using (var zip = new ZipArchive(input, ZipArchiveMode.Create, leaveOpen: true))
            using (var entry = zip.CreateEntry("fixture.bin", CompressionLevel.NoCompression).Open())
                entry.Write(new byte[5 * 1024 * 1024]);
            string hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(input.ToArray()));
            var entries = new Dictionary<string, byte[]> { ["catalog.png"] = new byte[] { 1, 2, 3 } };
            CostumePackStore.CommitGeneratedPack(code, input, hash, entries);
            using var packed = CostumePackStore.OpenEntry(code, "asset.zip");
            Check(Convert.ToHexString(System.Security.Cryptography.MD5.HashData(packed!)) == hash,
                "large stream disk fallback preserves archive bytes");
            Console.WriteLine("PASS: large stream pack fallback");
        }
        finally { File.Delete(pack); }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
}