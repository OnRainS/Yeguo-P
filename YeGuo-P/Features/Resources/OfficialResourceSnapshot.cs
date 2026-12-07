using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;

namespace YeGuo.UI.Prototype;

internal enum OfficialCacheStatus
{
    Complete, MissingArchive, OutdatedArchive, MissingPreview, NoOnlineResource, PlayerOverride
}

internal sealed record OfficialCostumeRecord(string Code, string Part, string Url, string Hash, bool UseMask)
{
    public bool Downloadable => !string.IsNullOrEmpty(Url) && Hash.Length == 32;
}

// Created from the official H5 manifest and configuration, or restored from
// this application's own previously verified snapshot (never the bundled index).
// The snapshot's age is independent of a complete local filesystem audit.
internal sealed class OfficialResourceSnapshot
{
    private readonly Dictionary<string, OfficialCostumeRecord> records;
    public string ManifestName { get; }
    public DateTime VerifiedUtc { get; }
    public IEnumerable<OfficialCostumeRecord> Records => records.Values;
    public int Count => records.Count;
    public bool IsFresh(DateTime utcNow) =>
        VerifiedUtc <= utcNow && utcNow - VerifiedUtc < TimeSpan.FromHours(24);

    private OfficialResourceSnapshot(string manifestName, Dictionary<string, OfficialCostumeRecord> records, DateTime verifiedUtc)
    { ManifestName = manifestName; this.records = records; VerifiedUtc = verifiedUtc; }

    // Only a successful request identifying the same current official
    // manifest may extend this timestamp. A local read never extends it.
    public OfficialResourceSnapshot Revalidated(DateTime utcNow) => new(ManifestName, records, utcNow);

    public void SaveCache(string path)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonConvert.SerializeObject(new
            {
                schema = 1, manifest = ManifestName, verifiedUtc = VerifiedUtc,
                records = records.Values
            }, Formatting.None));
            File.Move(temp, path, true);
        }
        finally { try { File.Delete(temp); } catch { } }
    }

    private sealed record CacheEnvelope(int Schema, string Manifest, DateTime VerifiedUtc, List<OfficialCostumeRecord> Records);
    private static readonly System.Text.Json.JsonSerializerOptions CacheReadOptions = new()
    { PropertyNameCaseInsensitive = true };

    public static OfficialResourceSnapshot? TryLoadCache(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            // Deserialize once into the compact typed representation instead of
            // allocating a JToken tree and then converting every record again.
            var data = System.Text.Json.JsonSerializer.Deserialize<CacheEnvelope>(File.ReadAllBytes(path), CacheReadOptions);
            if (data == null || data.Schema != 1 || data.VerifiedUtc == default ||
                string.IsNullOrEmpty(data.Manifest) ||
                !Regex.IsMatch(data.Manifest, @"^resource_list_[0-9A-Za-z_\-]+\.txt$")) return null;
            var entries = data.Records;
            if (entries == null || entries.Count == 0) return null;
            var map = new Dictionary<string, OfficialCostumeRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in entries)
            {
                if (item == null || item.Code == null || item.Part == null || item.Hash == null || item.Url == null ||
                    item.Part.Length == 0 || !item.Part.All(char.IsAsciiLetter) ||
                    item.Code.Length <= 2 + item.Part.Length || item.Code[0] is not ('m' or 'f' or 'u') ||
                    item.Code[1] != '_' || !item.Code.AsSpan(2, item.Part.Length).SequenceEqual(item.Part) ||
                    !item.Code.AsSpan(2 + item.Part.Length).ToString().All(char.IsAsciiDigit)) return null;
                if (item.Url.Length > 0 || item.Hash.Length > 0)
                {
                    if (!item.Downloadable || !item.Hash.All(Uri.IsHexDigit) ||
                        !Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) ||
                        uri.Scheme != "https" || uri.Host != "web.picatown.com" || !uri.IsDefaultPort ||
                        !string.IsNullOrEmpty(uri.UserInfo + uri.Query + uri.Fragment) ||
                        !uri.AbsolutePath.StartsWith("/release/res/actorCostume/", StringComparison.OrdinalIgnoreCase) ||
                        !uri.AbsolutePath.EndsWith("/" + item.Hash + "_" + item.Code + ".zip", StringComparison.OrdinalIgnoreCase))
                        return null;
                }
                if (!map.TryAdd(item.Code, item)) return null;
            }
            if (!map.Values.Any(x => x.Downloadable)) return null;
            return new OfficialResourceSnapshot(data.Manifest, map, data.VerifiedUtc.ToUniversalTime());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
        { return null; }
    }

    public bool TryGet(string code, out OfficialCostumeRecord? record) => records.TryGetValue(code, out record);
    public bool CanDownload(string code) => TryGet(code, out var record) && record!.Downloadable;

    public static OfficialResourceSnapshot FromLiveManifest(string manifestName, JArray items,
        JObject renderMeta, IReadOnlyDictionary<string, string> manifest, DateTime? verifiedUtc = null)
    {
        var result = new Dictionary<string, OfficialCostumeRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.OfType<JObject>())
        {
            var part = item.Value<string>("part") ?? "";
            int serial = item.Value<int?>("serial") ?? 0, sex = item.Value<int?>("sex") ?? 0;
            if (string.IsNullOrWhiteSpace(part) || serial <= 0) continue;
            string code = (sex == 1 ? "m" : sex == 2 ? "f" : "u") + "_" + part + serial.ToString("000");
            string logical = item.Value<string>("logical") ?? "";
            if (logical.StartsWith("player:", StringComparison.OrdinalIgnoreCase)) continue;
            string hash = "", url = "";
            // Ignore any URL stored in an index record; the live manifest alone
            // supplies the logical resource and version digest.
            if (logical.StartsWith("actorCostume/", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileNameWithoutExtension(logical), code, StringComparison.OrdinalIgnoreCase) &&
                manifest.TryGetValue(logical, out string? digest) && digest.Length == 32 && digest.All(Uri.IsHexDigit))
            {
                hash = digest;
                int slash = logical.LastIndexOf('/');
                url = "https://web.picatown.com/release/res/" + logical[..(slash + 1)] + hash + "_" + logical[(slash + 1)..];
            }
            bool mask = (renderMeta[code] as JObject)?.Value<bool?>("useMask") ?? false;
            var record = new OfficialCostumeRecord(code, part, url, hash, mask);
            if (!result.TryGetValue(code, out var prior) || (!prior.Downloadable && record.Downloadable))
                result[code] = record;
        }
        return new OfficialResourceSnapshot(manifestName, result, verifiedUtc ?? DateTime.UtcNow);
    }

    internal const string PrunedArchiveMarker = "official_archive_pruned.flag";

    public static OfficialCacheStatus Inspect(OfficialCostumeRecord record, string portableFolder, string? archive, bool requireArchive = false)
    {
        if (File.Exists(Path.Combine(portableFolder, "player_override.flag"))) return OfficialCacheStatus.PlayerOverride;
        if (!record.Downloadable) return OfficialCacheStatus.NoOnlineResource;
        if (CostumePackStore.IsPacked(record.Code))
        {
            if (!CostumePackStore.ContainsEntry(record.Code, "asset.zip"))
            {
                if (!requireArchive && CostumePackStore.ContainsEntry(record.Code, "catalog.png"))
                {
                    using var marker = CostumePackStore.OpenEntry(record.Code, PrunedArchiveMarker);
                    if (marker != null)
                    {
                        using var reader = new StreamReader(marker);
                        return string.Equals(reader.ReadToEnd().Trim(), record.Hash, StringComparison.OrdinalIgnoreCase)
                            ? OfficialCacheStatus.Complete : OfficialCacheStatus.OutdatedArchive;
                    }
                }
                return OfficialCacheStatus.MissingArchive;
            }
            using var stampStream = CostumePackStore.OpenEntry(record.Code, "source_hash.txt");
            string? packedStamp = null;
            if (stampStream != null)
            {
                using var reader = new StreamReader(stampStream);
                packedStamp = reader.ReadToEnd().Trim();
            }
            bool packedSame = string.Equals(packedStamp, record.Hash, StringComparison.OrdinalIgnoreCase);
            if (!packedSame)
            {
                using var packedArchive = CostumePackStore.OpenEntry(record.Code, "asset.zip");
                if (packedArchive == null) return OfficialCacheStatus.MissingArchive;
                packedSame = string.Equals(Convert.ToHexString(MD5.HashData(packedArchive)), record.Hash, StringComparison.OrdinalIgnoreCase);
            }
            if (!packedSame) return OfficialCacheStatus.OutdatedArchive;
            return CostumePackStore.ContainsEntry(record.Code, "catalog.png")
                ? OfficialCacheStatus.Complete : OfficialCacheStatus.MissingPreview;
        }
        if (string.IsNullOrEmpty(archive) || !NonEmpty(archive))
        {
            string marker = Path.Combine(portableFolder, PrunedArchiveMarker);
            if (!requireArchive && NonEmpty(Path.Combine(portableFolder, "catalog.png")) && NonEmpty(marker))
                return string.Equals(File.ReadAllText(marker).Trim(), record.Hash, StringComparison.OrdinalIgnoreCase)
                    ? OfficialCacheStatus.Complete : OfficialCacheStatus.OutdatedArchive;
            return OfficialCacheStatus.MissingArchive;
        }
        string directory = Path.GetDirectoryName(archive)!;
        string stamp = Path.Combine(directory, "source_hash.txt");
        bool same = File.Exists(stamp) && string.Equals(File.ReadAllText(stamp).Trim(), record.Hash, StringComparison.OrdinalIgnoreCase);
        if (!same)
        {
            using var stream = File.OpenRead(archive);
            same = string.Equals(Convert.ToHexString(MD5.HashData(stream)), record.Hash, StringComparison.OrdinalIgnoreCase);
            if (same)
            {
                try { File.WriteAllText(stamp, record.Hash); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        if (!same) return OfficialCacheStatus.OutdatedArchive;
        return NonEmpty(Path.Combine(directory, "catalog.png"))
            ? OfficialCacheStatus.Complete : OfficialCacheStatus.MissingPreview;
    }

    private static bool NonEmpty(string path) => File.Exists(path) && new FileInfo(path).Length > 0;
}
