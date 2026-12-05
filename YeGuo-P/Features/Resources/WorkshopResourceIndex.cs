using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed record WorkshopAsset(
    string YgCode, string Part, int Sex, string Name,
    int LocalDressSlot, string RuntimeCode, string RelativeAssetPath, string Sha256);
internal sealed record WorkshopManifest(string Namespace, string Runtime,
    string ImportantLimit, WorkshopAsset[] Assets);

internal static class WorkshopResourceIndex
{
    // Namespace must never reuse the game's official m_/f_/u_ codes.
    // Its numeric projection is only valid inside YeGuo's own catalog and renderer.
    public static string YgCode(DiyGarment item) => IsValidYgCode(item.YgCode, item.Part)
        ? item.YgCode : $"yg_legacy_{item.Part}_{item.Serial:000000}";

    public static bool IsValidYgCode(string? code, string part) =>
        code != null && System.Text.RegularExpressions.Regex.IsMatch(code,
            "^yg_" + System.Text.RegularExpressions.Regex.Escape(part) + "_[0-9a-f]{32}$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static WorkshopManifest Build(string dataFolder, string costumeFolder)
    {
        var assets = new List<WorkshopAsset>();
        foreach (var item in DiyGarmentLibrary.Load(dataFolder))
        {
            string code = DiyGarmentLibrary.Code(item);
            string path = Path.Combine(costumeFolder, code, "source.png");
            if (!File.Exists(path))
                path = Path.Combine(costumeFolder, code, "asset.zip");
            if (!File.Exists(path))
                path = Path.Combine(costumeFolder, code, "catalog.png");
            if (!File.Exists(path)) continue;
            using var stream = File.OpenRead(path);
            string sha = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            assets.Add(new WorkshopAsset(
                YgCode(item), item.Part, item.Sex, item.Name, item.Serial, code,
                code + "/" + Path.GetFileName(path), sha));
        }
        return new WorkshopManifest("yg/v1", "YeGuo local image catalog",
            "十槽 Dress 只接收数字。这里的 LocalDressSlot 仅用于本地模拟；Flash/H5 要展示它还需完成自制资源加载及 URL/类名映射，不会提交给官方服务器。",
            assets.ToArray());
    }

    public static WorkshopAsset? Find(string publicCode, string dataFolder, string costumeFolder)
    {
        if (string.IsNullOrWhiteSpace(publicCode) || !publicCode.StartsWith("yg_", StringComparison.Ordinal))
            return null;
        return Build(dataFolder, costumeFolder).Assets
            .FirstOrDefault(x => string.Equals(x.YgCode, publicCode, StringComparison.Ordinal));
    }

    public static void Refresh(string dataFolder, string costumeFolder) =>
        Export(Path.Combine(dataFolder, "yg_workshop_resources.json"), dataFolder, costumeFolder);

    public static void Export(string path, string dataFolder, string costumeFolder)
    {
        var manifest = Build(dataFolder, costumeFolder);
        var root = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(root);
        string temp = path + ".new";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(manifest,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
