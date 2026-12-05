using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

// H5 costumeConfig identifies wearable parts by type/sex/part/serial.
// The game's item-name table identifies the display name by type.
// The existing h5_costume_index.json combines these fields and original ZIP logical paths.
internal static class OfficialCostumeNameResolver
{
    private static readonly object Sync = new();
    private static string? _cachedPath;
    private static DateTime _cachedWriteTime;
    private static Dictionary<string, string> _cachedNames = new(StringComparer.OrdinalIgnoreCase);

    internal static string? Resolve(string? code, string? indexPath = null)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        string key = code.Trim();
        if (!IsCostumeCode(key)) return null;
        indexPath ??= FindIndexPath();
        if (indexPath == null || !File.Exists(indexPath)) return null;
        string fullPath = Path.GetFullPath(indexPath);
        lock (Sync)
        {
            var writeTime = File.GetLastWriteTimeUtc(fullPath);
            if (_cachedPath != fullPath || _cachedWriteTime != writeTime)
            {
                _cachedNames = ReadNames(fullPath);
                _cachedPath = fullPath;
                _cachedWriteTime = writeTime;
            }
            return _cachedNames.TryGetValue(key, out var name) ? name : null;
        }
    }

    private static string? FindIndexPath()
    {
        string local = Path.Combine(ResourcePaths.Data, "h5_costume_index.json");
        if (File.Exists(local)) return local;
        foreach (var root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            string path = Path.Combine(root, "data", "h5_costume_index.json");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static bool IsCostumeCode(string code)
    {
        int underscore = code.IndexOf('_');
        if (underscore != 1 || code.Length < 7 || "mfu".IndexOf(char.ToLowerInvariant(code[0])) < 0)
            return false;
        string stem = code[(underscore + 1)..].ToLowerInvariant();
        var parts = new[] { "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing" };
        return parts.Any(part => stem.StartsWith(part, StringComparison.Ordinal) &&
            stem.Length > part.Length && stem[part.Length..].All(char.IsDigit));
    }

    private static Dictionary<string, string> ReadNames(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!document.RootElement.TryGetProperty("items", out var items) ||
            items.ValueKind != JsonValueKind.Array) return result;

        // The same original asset may have both a regular and a (租) item ID.
        // Never guess between unrelated display names sharing one code.
        var candidates = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in items.EnumerateArray())
        {
            if (!row.TryGetProperty("name", out var nameNode) ||
                nameNode.ValueKind != JsonValueKind.String) continue;
            string logical = row.TryGetProperty("logical", out var logicalNode) &&
                logicalNode.ValueKind == JsonValueKind.String
                ? (logicalNode.GetString() ?? "").Replace('\\', '/') : "";
            string key = Path.GetFileNameWithoutExtension(logical);
            if (!IsCostumeCode(key) && string.IsNullOrWhiteSpace(logical) &&
                row.TryGetProperty("part", out var partNode) && partNode.ValueKind == JsonValueKind.String &&
                row.TryGetProperty("serial", out var serialNode) && serialNode.TryGetInt32(out int serial) && serial > 0 &&
                row.TryGetProperty("sex", out var sexNode) && sexNode.TryGetInt32(out int sex) && sex is >= 0 and <= 2)
            {
                key = (sex == 1 ? "m" : sex == 2 ? "f" : "u") + "_" +
                      partNode.GetString() + serial.ToString("000");
            }
            if (!IsCostumeCode(key)) continue;
            string name = (nameNode.GetString() ?? "").Trim();
            if (name.Length == 0 || name.Length > 60) continue;
            if (!candidates.TryGetValue(key, out var options))
                candidates[key] = options = new HashSet<string>(StringComparer.Ordinal);
            options.Add(name);
        }
        foreach (var (code, options) in candidates)
        {
            var normalNames = options.Where(name => !name.EndsWith("(租)", StringComparison.Ordinal) &&
                !name.EndsWith("（租）", StringComparison.Ordinal)).ToArray();
            if (normalNames.Length == 1) result[code] = normalNames[0];
            else if (normalNames.Length == 0 && options.Count == 1) result[code] = options.First();
        }
        return result;
    }
}
