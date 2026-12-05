using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed class WardrobeBatchFile
{
    public string Format { get; set; } = "YeGuo.Wardrobe";
    public int Version { get; set; } = 1;
    public DateTime ExportedAtUtc { get; set; }
    public List<WardrobeEntry> Outfits { get; set; } = new();
}

internal sealed record WardrobeImportResult(int Imported, int Duplicates, int Invalid);

internal static class WardrobeBatch
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true
    };
    private const int MaxOutfits = 10000;
    private const long MaxInputBytes = 16 * 1024 * 1024;

    public static byte[] Export(WardrobeStore store)
    {
        var document = new WardrobeBatchFile
        {
            ExportedAtUtc = DateTime.UtcNow,
            Outfits = store.List()
        };
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(document, JsonOptions));
    }

    public static WardrobeImportResult Import(WardrobeStore store, Stream input)
    {
        if (!input.CanRead) throw new ArgumentException("文件不可读取。", nameof(input));
        using var buffer = new MemoryStream();
        var chunk = new byte[32768];
        int count;
        while ((count = input.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + count > MaxInputBytes)
                throw new InvalidDataException("衣柜合集超过 16MB 限制。");
            buffer.Write(chunk, 0, count);
        }
        WardrobeBatchFile file;
        try
        {
            file = JsonSerializer.Deserialize<WardrobeBatchFile>(buffer.ToArray(), JsonOptions)
                ?? throw new InvalidDataException("衣柜合集为空。");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("不是有效的衣柜合集 JSON。", ex);
        }
        if (file.Format != "YeGuo.Wardrobe" || file.Version != 1 || file.Outfits == null)
            throw new InvalidDataException("不支持的衣柜合集格式或版本。");
        if (file.Outfits.Count > MaxOutfits)
            throw new InvalidDataException("衣柜合集条目数量超过限制。");

        var names = new HashSet<string>(store.List().Select(x => x.Name), StringComparer.CurrentCultureIgnoreCase);
        int imported = 0, duplicates = 0, invalid = 0;
        foreach (var entry in file.Outfits)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Name) ||
                entry.Name.Trim().Length > 60)
            {
                invalid++;
                continue;
            }
            var name = entry.Name.Trim();
            OutfitState state;
            try { state = entry.ToState(); }
            catch (ArgumentException) { invalid++; continue; }
            if (!names.Add(name))
            {
                duplicates++;
                continue;
            }
            try { store.Save(name, state); imported++; }
            catch
            {
                names.Remove(name);
                throw;
            }
        }
        return new WardrobeImportResult(imported, duplicates, invalid);
    }
}
