using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed class RelatedOutfit
{
    public string Name { get; set; } = string.Empty;
    public int SetType { get; set; }
    public int[] Slots { get; set; } = Array.Empty<int>();
    public int[] Serials { get; set; } = Array.Empty<int>();
    public int[] Sexes { get; set; } = Array.Empty<int>();
    public int[] Ids { get; set; } = Array.Empty<int>();

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Name) &&
        Slots.Length > 1 &&
        Slots.Length == Serials.Length &&
        Slots.Length == Sexes.Length &&
        Slots.All(slot => slot >= 0 && slot < 10) &&
        Slots.Distinct().Count() == Slots.Length &&
        Serials.All(serial => serial >= 0) &&
        Sexes.All(sex => sex >= 0 && sex <= 2);

    public int Matches(OutfitState state)
    {
        if (!IsValid || state.Slots.Length != 10 || state.CostumeSexes.Length != 10) return 0;
        int count = 0;
        for (int i = 0; i < Slots.Length; i++)
        {
            int slot = Slots[i];
            if (state.Slots[slot] == Serials[i] &&
                (state.CostumeSexes[slot] == Sexes[i] || state.CostumeSexes[slot] == 0))
                count++;
        }
        return count;
    }
}

internal static class RelatedOutfitCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static List<RelatedOutfit> Load(IEnumerable<string> candidatePaths)
    {
        foreach (string path in candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            try
            {
                var loaded = ParseJson(File.ReadAllText(path));
                if (loaded.Count > 0) return loaded;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return new List<RelatedOutfit>();
    }

    public static List<RelatedOutfit> ParseJson(string json)
    {
        try
        {
            var loaded = JsonSerializer.Deserialize<List<RelatedOutfit>>(json, JsonOptions);
            return loaded?.Where(item => item != null && item.IsValid).ToList()
                ?? new List<RelatedOutfit>();
        }
        catch (JsonException)
        {
            return new List<RelatedOutfit>();
        }
    }

    public static List<RelatedOutfit> Recommend(
        IEnumerable<RelatedOutfit> source,
        OutfitState state,
        bool showAll)
    {
        return source
            .Select(item => (Item: item, Matches: item.Matches(state)))
            .Where(entry => showAll || entry.Matches > 0)
            .OrderByDescending(entry => entry.Matches)
            .ThenBy(entry => entry.Item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(entry => entry.Item)
            .ToList();
    }
}
