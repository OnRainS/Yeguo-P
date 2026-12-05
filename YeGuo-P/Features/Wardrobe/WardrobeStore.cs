using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed class WardrobeEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int[] Slots { get; set; } = new int[10];
    public int Sex { get; set; } = 2;
    public int FaceType { get; set; } = 1;
    public int[] CostumeSexes { get; set; } = new int[10];
    public DateTime SavedAtUtc { get; set; }

    public OutfitState ToState()
    {
        var state = new OutfitState
        {
            Slots = (int[])(Slots ?? new int[10]).Clone(),
            Sex = Sex,
            FaceType = FaceType,
            CostumeSexes = (int[])(CostumeSexes ?? new int[10]).Clone()
        };
        state.Validate();
        return state;
    }

    public override string ToString() => Name;
}

internal sealed class WardrobeStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public string Folder { get; }

    public WardrobeStore(string folder) => Folder = folder;

    public List<WardrobeEntry> List()
    {
        Directory.CreateDirectory(Folder);
        var entries = new List<WardrobeEntry>();
        foreach (string file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<WardrobeEntry>(File.ReadAllText(file, Encoding.UTF8), JsonOptions);
                if (entry == null || !Guid.TryParse(entry.Id, out _) || string.IsNullOrWhiteSpace(entry.Name)) continue;
                entry.ToState();
                entries.Add(entry);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                       ex is JsonException || ex is ArgumentException || ex is NotSupportedException)
            {
                // Keep damaged user files untouched; ignore only this record.
            }
        }
        return entries.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenByDescending(x => x.SavedAtUtc).ToList();
    }

    public WardrobeEntry Save(string name, OutfitState state, byte[]? thumbnailPng = null)
    {
        state.Validate();
        name = (name ?? "").Trim();
        if (name.Length == 0 || name.Length > 60)
            throw new ArgumentException("穿搭名称须为 1–60 个字符。", nameof(name));

        var existing = List().FirstOrDefault(x =>
            string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
        var entry = new WardrobeEntry
        {
            Id = existing != null ? Guid.Parse(existing.Id).ToString("N") : Guid.NewGuid().ToString("N"),
            Name = name,
            Slots = (int[])state.Slots.Clone(),
            Sex = state.Sex,
            FaceType = state.FaceType,
            CostumeSexes = (int[])state.CostumeSexes.Clone(),
            SavedAtUtc = DateTime.UtcNow
        };

        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, entry.Id + ".json");
        string temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(entry, JsonOptions), new UTF8Encoding(false));
        if (File.Exists(path))
        {
            File.Copy(path, path + ".bak", true);
            File.Move(temp, path, true);
        }
        else File.Move(temp, path);

        if (thumbnailPng is { Length: > 0 }) SaveThumbnail(entry, thumbnailPng);
        return entry;
    }

    public void Rename(WardrobeEntry entry, string newName)
    {
        if (entry == null || !Guid.TryParse(entry.Id, out var guid))
            throw new ArgumentException("穿搭记录无效。", nameof(entry));
        newName = (newName ?? "").Trim();
        if (newName.Length == 0 || newName.Length > 60)
            throw new ArgumentException("穿搭名称须为 1–60 个字符。", nameof(newName));
        if (List().Any(x => x.Id != entry.Id &&
                string.Equals(x.Name, newName, StringComparison.CurrentCultureIgnoreCase)))
            throw new ArgumentException("已有同名穿搭，请换一个名称。", nameof(newName));

        string path = Path.Combine(Folder, guid.ToString("N") + ".json");
        if (!File.Exists(path)) throw new FileNotFoundException("找不到对应穿搭。", path);
        // Keep the ID, stored slots, sex, face, saved time and any thumbnail exactly as-is.
        var original = JsonSerializer.Deserialize<WardrobeEntry>(File.ReadAllText(path, Encoding.UTF8), JsonOptions)
            ?? throw new InvalidDataException("穿搭数据无效。");
        original.ToState();
        original.Name = newName;
        string temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(original, JsonOptions), new UTF8Encoding(false));
        File.Copy(path, path + ".bak", true);
        File.Move(temp, path, true);
    }
    public string ThumbnailPath(WardrobeEntry entry)
    {
        if (entry == null || !Guid.TryParse(entry.Id, out var guid))
            throw new ArgumentException("穿搭记录 ID 无效。", nameof(entry));
        return Path.Combine(Folder, guid.ToString("N") + ".png");
    }

    public void SaveThumbnail(WardrobeEntry entry, byte[] png)
    {
        if (png == null || png.Length < 8 || png.Length > 5 * 1024 * 1024 ||
            png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71 ||
            png[4] != 13 || png[5] != 10 || png[6] != 26 || png[7] != 10)
            throw new ArgumentException("预览图不是有效的 PNG，或文件过大。", nameof(png));

        string json = Path.Combine(Folder, Guid.Parse(entry.Id).ToString("N") + ".json");
        if (!File.Exists(json)) throw new FileNotFoundException("找不到对应的穿搭记录。", json);
        string path = ThumbnailPath(entry);
        string temp = path + ".new";
        File.WriteAllBytes(temp, png);
        if (File.Exists(path))
        {
            File.Copy(path, path + ".bak", true);
            File.Move(temp, path, true);
        }
        else File.Move(temp, path);
    }

    public void Delete(WardrobeEntry entry)
    {
        if (entry == null || !Guid.TryParse(entry.Id, out var guid))
            throw new ArgumentException("穿搭记录 ID 无效。", nameof(entry));
        string id = guid.ToString("N");
        foreach (string path in new[] { Path.Combine(Folder, id + ".json"), Path.Combine(Folder, id + ".png") })
            foreach (string file in new[] { path, path + ".bak", path + ".new" })
                if (File.Exists(file)) File.Delete(file);
    }
}
