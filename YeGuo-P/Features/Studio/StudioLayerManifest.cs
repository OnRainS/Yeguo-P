using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace YeGuo.UI.Prototype;
// Keep export regions attached to the same document layers when the artist renames them.
internal static class StudioLayerManifest
{
    private sealed record CachedBindings(long Length, long WriteTicks, (int Index, string Name)[] Bindings);
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, CachedBindings> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static (long Length, long WriteTicks) Stamp(string path)
    {
        var info = new FileInfo(path);
        return (info.Length, info.LastWriteTimeUtc.Ticks);
    }
    private static void Remember(string path, (long Length, long WriteTicks) stamp, IReadOnlyList<(int Index, string Name)> bindings)
    {
        lock (CacheLock) {
            if (Cache.Count >= 32 && !Cache.ContainsKey(path)) Cache.Remove(Cache.Keys.First());
            Cache[path] = new CachedBindings(stamp.Length, stamp.WriteTicks, bindings.ToArray());
        }
    }
    public static bool Update(string path, IReadOnlyList<(int Index, string Name)> bindings)
    {
        path = Path.GetFullPath(path);
        var stamp = Stamp(path);
        lock (CacheLock) {
            if (Cache.TryGetValue(path, out var cached) && cached.Length == stamp.Length &&
                cached.WriteTicks == stamp.WriteTicks && cached.Bindings.SequenceEqual(bindings)) return false;
        }
        var root = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException("模板配置为空。");
        var layers = root["layers"]!.AsArray().Where(x => x!["export"]!.GetValue<bool>()).ToArray();
        if (bindings.Count != layers.Length) throw new InvalidDataException("必要绘制层已被删除，请撤销删除后继续试穿。");
        if (bindings.Select(x => x.Index).Distinct().Count() != layers.Length || bindings.Any(x => x.Index < 0 || x.Index >= layers.Length))
            throw new InvalidDataException("绘制层关联不完整。");
        if (bindings.Any(x => string.IsNullOrWhiteSpace(x.Name)) || bindings.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != layers.Length)
            throw new InvalidDataException("每个绘制层需要不同的名称。");
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in bindings) {
            string previous = layers[binding.Index]!["name"]!.GetValue<string>();
            renamed[previous] = binding.Name;
        }
        if (renamed.All(x => x.Key == x.Value)) {
            if (Stamp(path) == stamp) Remember(path, stamp, bindings);
            return false;
        }
        foreach (var binding in bindings) layers[binding.Index]!["name"] = binding.Name;
        if (root["regions"] is JsonArray regions) foreach (var region in regions) {
            string name = region!["name"]!.GetValue<string>();
            if (renamed.TryGetValue(name, out string? current)) region["name"] = current;
        }
        string temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        File.Move(temp, path, true);
        Remember(path, Stamp(path), bindings);
        return true;
    }
}
