using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

internal sealed record H5PackageImage(string ImagePath, string Code, string? Part, int? Sex, string? Name, string? YgCode = null);

internal static class H5CostumePackageCodec
{
    private const long MaxPackageBytes = 128L * 1024 * 1024;
    private static readonly System.Text.RegularExpressions.Regex CodeRegex = new(
        @"(?<code>[mfu]_(?<part>cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)\d+)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    public static H5PackageImage ReadPackage(string zipPath)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("找不到 H5 资源包。", zipPath);
        if (new FileInfo(zipPath).Length > MaxPackageBytes) throw new InvalidDataException("H5 资源包不能超过 128MB。");
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > 2048 || archive.Entries.Any(x => x.Length > 64L * 1024 * 1024))
            throw new InvalidDataException("H5 ZIP 条目数量或解压大小超限。");
        var dataEntry = archive.GetEntry("data.json") ?? throw new InvalidDataException("不是皮卡堂官方 H5 资源包：根目录缺少 data.json。");
        if (archive.GetEntry("library.json") == null)
            throw new InvalidDataException("官方 H5 资源包缺少根目录 library.json。请重新获取完整的原始 ZIP，不要上传拆散的图片文件夹。");
        JObject data;
        using (var reader = new StreamReader(dataEntry.Open(), Encoding.UTF8, true, 4096, false))
            data = JObject.Parse(reader.ReadToEnd());
        var symbols = data["symbols"] as JArray ?? throw new InvalidDataException("H5 data.json 缺少 symbols。");
        string? code = null;
        foreach (var symbol in symbols.OfType<JObject>())
        {
            var className = (string?)symbol["className"] ?? "";
            var match = CodeRegex.Match(className);
            if (match.Success && !className.Contains("_Animate", StringComparison.OrdinalIgnoreCase))
            { code = match.Groups["code"].Value.ToLowerInvariant(); break; }
        }
        if (code == null)
            throw new InvalidDataException("不是符合皮卡堂官方命名规则的 H5 素材：data.json 的 symbol className 中缺少 m_/f_/u_ + 部位码 + 数字序号（例如 f_hair3824）。请重新获取官方原始 H5 ZIP；不要上传其他软件的私有素材包。");
        var primarySymbol = symbols.OfType<JObject>().FirstOrDefault(x =>
            string.Equals((string?)x["className"], code, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace((string?)x["path"]));
        if (primarySymbol == null)
            throw new InvalidDataException($"官方资源码 {code} 没有对应的主图 symbol。请重新获取完整的原始 H5 ZIP。");
        string imagePath = ((string?)primarySymbol["path"] ?? "").Replace('\\', '/');
        if (!imagePath.StartsWith("symbols/", StringComparison.OrdinalIgnoreCase) || archive.GetEntry(imagePath) == null)
            throw new InvalidDataException($"官方资源码 {code} 指向的主图 {imagePath} 不存在于 ZIP 的 symbols 目录中。");
        string? part = null, name = null, ygCode = null;
        int? sex = null;
        var manifestEntry = archive.GetEntry("yeguo_resource.json");
        if (manifestEntry != null)
        {
            using var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8, true, 4096, false);
            var manifest = JObject.Parse(reader.ReadToEnd());
            name = (string?)manifest["name"]; part = (string?)manifest["part"];
            sex = manifest.Value<int?>("sex"); ygCode = (string?)manifest["ygCode"];
        }
        var matchCode = CodeRegex.Match(code);
        part ??= matchCode.Success ? matchCode.Groups["part"].Value.ToLowerInvariant() : null;
        if (matchCode.Success)
            sex ??= code.StartsWith("m_", StringComparison.OrdinalIgnoreCase) ? 1 :
                code.StartsWith("f_", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        return new H5PackageImage("", code, part, sex, name, ygCode);
    }

    // Validate the actual H5 symbol graph, not merely a ZIP with the right filenames.
    // Animation packages may have more than one symbol and separate alpha references.
    internal static void ValidateOfficialLayout(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var dataEntry = archive.GetEntry("data.json")
            ?? throw new InvalidDataException("H5 ZIP 缺少 data.json");
        var libraryEntry = archive.GetEntry("library.json")
            ?? throw new InvalidDataException("H5 ZIP 缺少 library.json");
        JObject data, library;
        using (var input = new StreamReader(dataEntry.Open(), Encoding.UTF8))
            data = JObject.Parse(input.ReadToEnd());
        using (var input = new StreamReader(libraryEntry.Open(), Encoding.UTF8))
            library = JObject.Parse(input.ReadToEnd());
        if (data.Value<int?>("root") != 0 ||
            data["symbols"] is not JArray symbols || symbols.Count < 2 ||
            symbols.OfType<JObject>().All(x => x.Value<int?>("type") != 5))
            throw new InvalidDataException("H5 符号根节点结构不符合已验证的官方素材");
        if (library["assets"] is not JArray assets ||
            library["libraryArgs"] is not JArray args || args.Count < 2 ||
            (string?)args[0] != "data.json" ||
            (string?)args[1] != data.Value<string>("uuid") ||
            library.Value<string>("libraryType") != "swf.exporters.animate.AnimateLibrary")
            throw new InvalidDataException("H5 library.json 与 data.json 的资源库引用不匹配");
        foreach (var symbol in symbols.OfType<JObject>())
        {
            foreach (string property in new[] { "path", "alpha" })
            {
                string? path = symbol.Value<string>(property);
                if (!string.IsNullOrWhiteSpace(path) && archive.GetEntry(path) == null)
                    throw new InvalidDataException("H5 符号引用丢失：" + path);
            }
        }
        foreach (var asset in assets.OfType<JObject>())
        {
            string? path = asset.Value<string>("path");
            if (string.IsNullOrWhiteSpace(path) || archive.GetEntry(path) == null)
                throw new InvalidDataException("H5 素材清单引用丢失：" + path);
        }
        if (!symbols.OfType<JObject>().Any(x => x.Value<int?>("type") == 0 &&
            !string.IsNullOrWhiteSpace(x.Value<string>("className")) &&
            !string.IsNullOrWhiteSpace(x.Value<string>("path"))))
            throw new InvalidDataException("H5 ZIP 缺少可识别的服装图像符号");
    }

    public static H5PackageImage ExtractPrimaryImage(string zipPath, string outputPng)
    {
        var info = ReadPackage(zipPath);
        using var archive = ZipFile.OpenRead(zipPath);
        var dataEntry = archive.GetEntry("data.json")!;
        JObject data;
        using (var reader = new StreamReader(dataEntry.Open(), Encoding.UTF8, true, 4096, false))
            data = JObject.Parse(reader.ReadToEnd());
        var symbols = (JArray)data["symbols"]!;
        var symbol = symbols.OfType<JObject>().FirstOrDefault(x =>
            string.Equals((string?)x["className"], info.Code, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace((string?)x["path"]))
            ?? symbols.OfType<JObject>().FirstOrDefault(x => !string.IsNullOrWhiteSpace((string?)x["path"]) &&
                !((string?)x["className"] ?? "").Contains("_Animate", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("H5 资源包中找不到可用图片 symbol。");
        var imageEntry = archive.GetEntry((string)symbol["path"]!) ??
            throw new InvalidDataException("H5 图片路径不存在。");
        using var imageStream = imageEntry.Open();
        using var bitmap = SKBitmap.Decode(imageStream) ?? throw new InvalidDataException("无法解码 H5 图集。");
        if (bitmap.Width > 8192 || bitmap.Height > 8192 || (long)bitmap.Width * bitmap.Height > 16_000_000)
            throw new InvalidDataException("H5 图集尺寸超限。");
        string alphaPath = (string?)symbol["alpha"] ?? "";
        if (!string.IsNullOrWhiteSpace(alphaPath) && archive.GetEntry(alphaPath) is { } alphaEntry)
        {
            using var alphaStream = alphaEntry.Open();
            using var alpha = SKBitmap.Decode(alphaStream) ?? throw new InvalidDataException("无法解码 H5 alpha 图。");
            using var combined = bitmap.Copy();
            for (int y = 0; y < Math.Min(combined.Height, alpha.Height); y++)
                for (int x = 0; x < Math.Min(combined.Width, alpha.Width); x++)
                    combined.SetPixel(x, y, combined.GetPixel(x, y).WithAlpha(alpha.GetPixel(x, y).Red));
            SavePng(combined, outputPng);
        }
        else SavePng(bitmap, outputPng);
        return info with { ImagePath = outputPng };
    }

    // Native full-resolution eye preview in H5 is stored separately from 160x60 directions.
    // A 400x150 symbol contains four 100x150 animation poses. The first is the static pose.
    public static bool TryExtractEyePortrait(string zipPath, string code, string targetPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var dataEntry = archive.GetEntry("data.json");
        if (dataEntry == null) return false;
        JObject data;
        using (var reader = new StreamReader(dataEntry.Open(), Encoding.UTF8, true, 4096, false))
            data = JObject.Parse(reader.ReadToEnd());
        var symbol = (data["symbols"] as JArray)?.OfType<JObject>().FirstOrDefault(x =>
            string.Equals((string?)x["className"], code + "_Animate", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace((string?)x["path"]));
        if (symbol == null) return false;
        var entry = archive.GetEntry((string)symbol["path"]!);
        if (entry == null || entry.Length > 16L * 1024 * 1024) return false;
        using var source = SKBitmap.Decode(entry.Open());
        if (source == null || source.Width < 100 || source.Height != 150 || source.Width % 100 != 0)
            return false;
        using var first = new SKBitmap(100, 150, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(first))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(source, new SKRect(0, 0, 100, 150),
                new SKRect(0, 0, 100, 150));
            canvas.Flush();
        }
        SavePng(first, targetPath);
        return true;
    }
    public static bool IsSupportedImage(string path, string part)
    {
        try
        {
            using var image = SKBitmap.Decode(path);
            if (image == null) return false;
            if (image.Width == 700 && image.Height is >= 780 and <= 1024) return true;
            return image.Width == 160 && image.Height == 60 &&
                new[] { "hair", "hats", "bear", "glas", "mask" }.Contains(part, StringComparer.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
    public static void ExportBundle(System.Collections.Generic.IReadOnlyList<DiyGarment> items,
        string costumeFolder, string outputPath)
    {
        if (items.Count == 0) throw new InvalidOperationException("没有可导出的自制部件。");
        string temp = Path.Combine(ManagedCache.TemporaryDirectory, "YeGuo-H5Export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var manifestItems = new JArray();
            var renderMeta = new JObject();
            var indexItems = new JArray();
            var nameMap = new JObject();
            using var output = ZipFile.Open(outputPath, ZipArchiveMode.Create);
            foreach (var item in items)
            {
                string code = DiyGarmentLibrary.Code(item);
                string packagePath = Path.Combine(temp, code + ".zip");
                CreateSinglePackage(item, costumeFolder, packagePath);
                ValidateOfficialLayout(packagePath);
                string relative = "costumes/" + code + "/asset.zip";
                var entry = output.CreateEntry(relative, CompressionLevel.Optimal);
                using (var dest = entry.Open())
                using (var src = File.OpenRead(packagePath)) src.CopyTo(dest);
                manifestItems.Add(new JObject
                {
                    ["code"] = code, ["ygCode"] = WorkshopResourceIndex.YgCode(item), ["name"] = item.Name,
                    ["part"] = item.Part, ["sex"] = item.Sex, ["serial"] = item.Serial, ["package"] = relative,
                    ["autoGeneratedActionPoses"] = item.AutoGeneratedActionPoses,
                    ["renderConfig"] = new JObject
                    {
                        ["coverHead"] = item.CoverHead, ["displaytemplate"] = item.DisplayTemplate,
                        ["useMask"] = item.UseMask, ["motionName"] = item.MotionName ?? ""
                    }
                });
                renderMeta[code] = new JObject
                {
                    ["type"] = item.Part, ["coverHead"] = item.CoverHead,
                    ["displaytemplate"] = item.DisplayTemplate, ["useMask"] = item.UseMask,
                    ["motionName"] = item.MotionName ?? ""
                };
                indexItems.Add(new JObject
                {
                    ["type"] = item.Id, ["serial"] = item.Serial, ["part"] = item.Part,
                    ["sex"] = item.Sex, ["logical"] = "player:" + WorkshopResourceIndex.YgCode(item),
                    ["url"] = relative, ["name"] = item.Name
                });
                nameMap[item.Id.ToString()] = item.Name;
            }
            WriteEntry(output, "data/costume_render_meta.json",
                renderMeta.ToString(Newtonsoft.Json.Formatting.Indented));
            WriteEntry(output, "data/diy_garments.json",
                JArray.FromObject(items).ToString(Newtonsoft.Json.Formatting.Indented));
            WriteEntry(output, "data/h5_costume_index.json",
                new JObject { ["items"] = indexItems }.ToString(Newtonsoft.Json.Formatting.Indented));
            WriteEntry(output, "data/costume_names.json",
                nameMap.ToString(Newtonsoft.Json.Formatting.Indented));
            var bundle = new JObject
            {
                ["format"] = "YeGuo.DIY.Bundle", ["version"] = 2,
                ["description"] = "Official-style H5 asset.zip layout with separate YeGuo local render metadata.",
                ["items"] = manifestItems
            };
            WriteEntry(output, "yeguo_bundle.json", bundle.ToString(Newtonsoft.Json.Formatting.Indented));
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    internal static void CreateSinglePackage(DiyGarment item, string costumeFolder, string outputPath)
    {
        string code = DiyGarmentLibrary.Code(item);
        string folder = Path.Combine(costumeFolder, code);
        string originalZip = Path.Combine(folder, "asset.zip");
        if (File.Exists(originalZip))
        {
            if (!TryRewriteOriginalPackage(originalZip, outputPath, item))
                throw new InvalidDataException("已有 H5 ZIP 不完整，无法安全保留官方符号和动画结构：" + originalZip);
            return;
        }
        string? source = new[] { "source.png", "source.jpg", "original.png" }
            .Select(x => Path.Combine(folder, x)).FirstOrDefault(File.Exists);
        if (source == null) throw new FileNotFoundException("自制素材缺少原始图集：" + code);
        using var archive = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        using (var input = File.OpenRead(source))
        {
            var image = archive.CreateEntry("symbols/1.png", CompressionLevel.Optimal);
            using var dest = image.Open(); input.CopyTo(dest);
        }
        string uuid = Guid.NewGuid().ToString("N");
        var data = new JObject
        {
            ["root"] = 0, ["uuid"] = uuid, ["version"] = 0.1,
            ["symbols"] = new JArray
            {
                new JObject { ["type"] = 5, ["frames"] = new JArray(new JObject()) },
                new JObject { ["path"] = "symbols/1.png", ["type"] = 0, ["className"] = code, ["baseClassName"] = JValue.CreateNull(), ["id"] = 1 }
            },
            ["frameRate"] = 24
        };
        var library = new JObject
        {
            ["name"] = JValue.CreateNull(),
            ["assets"] = new JArray(
                new JObject { ["path"] = "symbols/1.png", ["type"] = "IMAGE" },
                new JObject { ["path"] = "data.json", ["type"] = "TEXT" }),
            ["rootPath"] = JValue.CreateNull(), ["version"] = 3,
            ["libraryArgs"] = new JArray("data.json", uuid),
            ["libraryType"] = "swf.exporters.animate.AnimateLibrary"
        };
        WriteEntry(archive, "data.json", data.ToString(Newtonsoft.Json.Formatting.None));
        WriteEntry(archive, "library.json", library.ToString(Newtonsoft.Json.Formatting.None));
        // Keep local identity and CostumeConfig outside the official-format asset.zip.
    }

    private static bool TryRewriteOriginalPackage(string sourceZip, string outputPath, DiyGarment item)
    {
        try
        {
            using var source = ZipFile.OpenRead(sourceZip);
            if (source.GetEntry("data.json") == null || source.GetEntry("library.json") == null ||
                !source.Entries.Any(e => e.FullName.StartsWith("symbols/", StringComparison.OrdinalIgnoreCase)))
                return false;
            using var output = ZipFile.Open(outputPath, ZipArchiveMode.Create);
            string code = DiyGarmentLibrary.Code(item);
            foreach (var oldEntry in source.Entries)
            {
                if (oldEntry.FullName.Equals("yeguo_resource.json", StringComparison.OrdinalIgnoreCase)) continue;
                var newEntry = output.CreateEntry(oldEntry.FullName, CompressionLevel.Optimal);
                using var dest = newEntry.Open();
                using var src = oldEntry.Open();
                if (oldEntry.FullName.Equals("data.json", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = new StreamReader(src, Encoding.UTF8, true, 4096, false);
                    var data = JObject.Parse(reader.ReadToEnd());
                    foreach (var symbol in (data["symbols"] as JArray ?? new JArray()).OfType<JObject>())
                    {
                        string oldClass = (string?)symbol["className"] ?? "";
                        if (CodeRegex.IsMatch(oldClass)) symbol["className"] = CodeRegex.Replace(oldClass, code, 1);
                    }
                    var bytes = Encoding.UTF8.GetBytes(data.ToString(Newtonsoft.Json.Formatting.None));
                    dest.Write(bytes, 0, bytes.Length);
                }
                else src.CopyTo(dest);
            }
            return true;
        }
        catch { try { File.Delete(outputPath); } catch { } return false; }
    }

    private static JObject ResourceManifest(DiyGarment item, string code) => new()
    {
        ["format"] = "YeGuo.H5Costume", ["version"] = 1, ["code"] = code,
        ["ygCode"] = WorkshopResourceIndex.YgCode(item), ["localOnly"] = true,
        ["name"] = item.Name, ["part"] = item.Part, ["sex"] = item.Sex,
        ["serial"] = item.Serial, ["sourceFormat"] = "yeguo-local-h5-layout"
    };

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void SavePng(SKBitmap bitmap, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        if (data == null) throw new IOException("PNG 编码失败。");
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
