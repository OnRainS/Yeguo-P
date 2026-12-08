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

    // The outfit defines clothing slots, never the wearer's base model.
    internal OutfitState ApplyTo(OutfitState current, out int removedConflicts)
    {
        if (!IsValid) throw new ArgumentException("Invalid related outfit");
        var next = current.Clone();
        for (int i = 0; i < Slots.Length; i++)
        {
            int slot = Slots[i];
            next.Slots[slot] = Serials[i];
            next.CostumeSexes[slot] = Sexes[i];
        }

        removedConflicts = 0;
        bool fullSet = Slots.Contains(0) && next.Slots[0] > 0;
        bool splitClothing = Slots.Any(slot => slot is 2 or 3 or 4);
        if (fullSet || (!splitClothing && next.Slots[0] > 0))
        {
            foreach (int slot in new[] { 2, 3, 4 })
            {
                if (next.Slots[slot] > 0) removedConflicts++;
                next.Slots[slot] = 0;
                next.CostumeSexes[slot] = 0;
            }
        }
        else if (splitClothing)
        {
            if (next.Slots[0] > 0) removedConflicts++;
            next.Slots[0] = 0;
            next.CostumeSexes[0] = 0;
        }
        return next;
    }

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


    internal sealed record Costume(int Id, int Serial, int Sex, string Part, string Name, string Path);
    private static readonly string[] Parts = { "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing" };
    private static readonly string[] Labels = { "套装", "发型", "上衣", "下装", "外套", "帽饰", "胡子", "眼部装饰", "面饰", "翅膀" };
    private static readonly string[] Suffixes = (
        "男发型 女发型 男头发 女头发 男发饰 女发饰 男头饰 女头饰 男眼瞳 女眼瞳 男眼镜 女眼镜 男帽子 女帽子 男下装 女下装 " +
        "男上衣 女上衣 男裤子 女裤子 男短裤 女短裤 男外套 女外套 男套装 女套装 男翅膀 女翅膀 男羽翼 女羽翼 男胡子 女胡子 " +
        "男胡须 女胡须 男面具 女面具 男面罩 女面罩 男衣服 女衣服 男装 女装 男发 女发 男帽 女帽 男套 女套 男款 女款 男瞳 女瞳 男眸 女眸 " +
        "发型 头发 发饰 头饰 眼瞳 睡眼 眼镜 眼睛 眼罩 异瞳 上衣 下装 裤子 短裤 长裤 裙子 外套 披风 斗篷 胡子 胡须 " +
        "帽子 头花 帽 翅膀 羽翼 之翼 翅 翼 面罩 面具 口罩 鼻子 蝴蝶结 发圈 头巾 衣服 瞳 眸").Split(' ');
    private static readonly System.Text.RegularExpressions.Regex GenderTail = new(
        @"[（(]([男女])[）)]$|([男女])(?:装|发型|头发|发饰|头饰|眼瞳|眼镜|帽子|帽|下装|上衣|裤子|短裤|外套|套装|套|款|发|翅膀|羽翼|胡子|胡须|面具|面罩|衣服|瞳|眸)$");
    private static int Gender(Costume c)
    {
        if (c.Sex != 0) return c.Sex;
        var match = GenderTail.Match(c.Name.Trim());
        return !match.Success ? 0 : match.Value.Contains('男') ? 1 : 2;
    }
    private static string Stem(string name)
    {
        string result = System.Text.RegularExpressions.Regex.Replace(name.Trim(), @"[（(][男女][）)]$", "");
        for (int i = 0; i < 3; i++)
        {
            var suffix = Suffixes.FirstOrDefault(s => result.Length > s.Length && result.EndsWith(s, StringComparison.Ordinal));
            if (suffix == null) break;
            result = result[..^suffix.Length].Trim();
        }
        return result;
    }

    // Infer related looks only from the current locally indexed garments. No
    // archived app, bundled game data, network request or persisted index needed.
    internal static List<RelatedOutfit> BuildFromCostumes(IEnumerable<Costume> source, Func<Costume, bool>? available = null)
    {
        available ??= c => File.Exists(c.Path);
        var rows = source.Where(c => c.Id > 0 && c.Serial > 0 && c.Sex is >= 0 and <= 2 &&
            Array.IndexOf(Parts, c.Part) >= 0 && !string.IsNullOrWhiteSpace(c.Name) &&
            !c.Name.Contains("道具") && !c.Name.Contains("作废") &&
            !System.Text.RegularExpressions.Regex.IsMatch(c.Name, @"[（(]租[）)]$"))
            .GroupBy(c => (c.Part, c.Serial, c.Sex))
            .Select(g => g.OrderBy(c => c.Id).First())
            .Select(c => (Costume: c, Stem: Stem(c.Name), Gender: Gender(c)))
            .Where(x => x.Stem.Length >= 2)
            .ToArray();
        var groups = rows.ToLookup(x => (x.Stem, x.Costume.Part));
        var result = new List<RelatedOutfit>();
        var seen = new HashSet<int>();
        bool Compatible(int gender, int other) => other == 0 || gender == other;
        Costume? Closest(string stem, string part, int gender, int id, int maxGap)
        {
            var candidates = groups[(stem, part)].Where(x => Compatible(gender, x.Gender))
                .Select(x => (x.Costume, Gap: Math.Abs((long)x.Costume.Id - id)))
                .Where(x => x.Gap <= maxGap).OrderBy(x => x.Gap).Take(2).ToArray();
            if (candidates.Length == 0 || (candidates.Length > 1 && candidates[0].Gap == candidates[1].Gap))
                return null;
            return candidates[0].Costume;
        }
        void Add(Costume anchor, Costume hair, string stem, int gender, bool fullSet)
        {
            if (!available(anchor) || !available(hair) || !seen.Add(anchor.Id)) return;
            var members = new List<Costume> { anchor, hair };
            foreach (string part in Parts)
            {
                if (part == "cset" || part == anchor.Part || part == "hair" ||
                    (fullSet && part is "clot" or "pant" or "coat")) continue;
                var item = Closest(stem, part, gender, anchor.Id, 10);
                if (item != null && available(item)) members.Add(item);
            }
            members.Sort((a,b) => Array.IndexOf(Parts,a.Part).CompareTo(Array.IndexOf(Parts,b.Part)));
            var slots = members.Select(c => Array.IndexOf(Parts,c.Part)).ToArray();
            var name = fullSet ? anchor.Name : stem + (gender == 1 ? "男装" : gender == 2 ? "女装" : "");
            result.Add(new RelatedOutfit
            {
                Name = name + "（" + string.Join(" + ", slots.Select(s => Labels[s])) + "）",
                SetType = anchor.Id, Slots = slots, Serials = members.Select(c => c.Serial).ToArray(),
                Sexes = members.Select(c => c.Sex).ToArray(), Ids = members.Select(c => c.Id).ToArray()
            });
        }
        foreach (var entry in rows.Where(x => x.Costume.Part == "cset"))
        {
            // Existing verified series also contain a few hair items up to ten
            // IDs away; require an unambiguous closest name/gender match.
            var hair = Closest(entry.Stem, "hair", entry.Gender, entry.Costume.Id, 10);
            if (hair != null) Add(entry.Costume, hair, entry.Stem, entry.Gender, true);
        }
        foreach (var group in rows.Where(x => x.Costume.Part is "clot" or "pant" or "coat")
                     .GroupBy(x => (x.Stem, x.Gender)))
        {
            var (stem, gender) = group.Key;
            if (groups[(stem, "cset")].Any(x => Compatible(gender, x.Gender))) continue;
            var primary = group.OrderBy(x => Array.IndexOf(Parts,x.Costume.Part)).First().Costume.Part;
            var pairs = group.Where(x => x.Costume.Part == primary)
                .Select(x => (Anchor: x.Costume, Hair: Closest(stem, "hair", gender, x.Costume.Id, 250)))
                .Where(x => x.Hair != null)
                .Select(x => (x.Anchor, Hair: x.Hair!, Gap: Math.Abs((long)x.Anchor.Id - x.Hair!.Id)))
                .OrderBy(x => x.Gap).Take(2).ToArray();
            if (pairs.Length == 0 || (pairs.Length > 1 && pairs[0].Gap == pairs[1].Gap)) continue;
            Add(pairs[0].Anchor, pairs[0].Hair, stem, gender, false);
        }
        return result.OrderBy(x => x.SetType).ToList();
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
