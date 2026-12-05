#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace YeGuo.UI.Prototype
{
    internal sealed class ResourceImportResult
    {
        public int Imported { get; set; }
        public int Registered { get; set; }
        public int Failed { get; set; }
        public List<string> Messages { get; } = new List<string>();
    }

    internal static class ResourceImportService
    {
        private static readonly Regex CodeRegex = new Regex(
            @"(?<code>[mfu]_(?<part>cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)\d{3,})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ResourceImportResult ImportFiles(
            IEnumerable<string> files, IProgress<string> progress = null)
        {
            ResourcePaths.Ensure();
            var result = new ResourceImportResult();
            foreach (string file in files)
            {
                try
                {
                    progress?.Report("正在导入 " + Path.GetFileName(file));
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    long maxBytes = ext == ".zip" ? 128L * 1024 * 1024 : 64L * 1024 * 1024;
                    if (new FileInfo(file).Length > maxBytes)
                        throw new InvalidDataException(ext == ".zip" ? "玩家 ZIP 超过 128 MiB 限制" : "玩家资源文件超过 64 MiB 限制");
                    bool ok;
                    if (ext == ".zip") ok = ImportZip(file, result);
                    else if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                        ok = ImportImage(file, result);
                    else if (ext == ".json") ok = ImportManifest(file, result);
                    else
                    {
                        result.Messages.Add("不支持的文件：" + Path.GetFileName(file));
                        result.Failed++;
                        continue;
                    }
                    if (ok) result.Imported++; else result.Failed++;
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Messages.Add(Path.GetFileName(file) + "：导入失败：" + ex.Message);
                }
            }
            return result;
        }

        public static List<string> PreviewConflicts(IEnumerable<string> files)
        {
            var conflicts = new List<string>();
            foreach (string file in files)
            {
                try
                {
                    string code = GuessCode(file);
                    if (code == null || !PlayerResourceOverrides.IsValidCode(code)) continue;
                    bool overrideExists = File.Exists(Path.Combine(
                        ResourcePaths.CostumeCache, code, "player_override.flag"));
                    bool localExists = Directory.Exists(Path.Combine(ResourcePaths.CostumeCache, code));
                    bool officialExists = ResourcePaths.FindCostumeFile(code, "asset.zip") != null
                        || ResourcePaths.FindCostumeFile(code, "catalog.png") != null;
                    if (localExists || officialExists)
                        conflicts.Add(code + (overrideExists ? "（已有玩家覆盖）" : "（已有官方/缓存资源）"));
                }
                catch { }
            }
            return conflicts.Distinct().ToList();
        }

        private static string GuessCode(string file)
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension == ".json")
                return (string)JObject.Parse(File.ReadAllText(file))["code"];
            if (extension != ".zip") return InferCode(Path.GetFileNameWithoutExtension(file));
            using (var zip = ZipFile.OpenRead(file))
            {
                var manifest = zip.GetEntry("yeguo_resource.json");
                if (manifest != null)
                {
                    using (var reader = new StreamReader(manifest.Open()))
                    {
                        var custom = JObject.Parse(reader.ReadToEnd());
                        if ((string)custom["format"] == "YeGuo.H5Costume") return null;
                        return (string)custom["code"];
                    }
                }
                string code = InferCode(Path.GetFileNameWithoutExtension(file));
                if (code != null) return code;
                var data = zip.GetEntry("data.json");
                if (data == null) return null;
                using (var reader = new StreamReader(data.Open()))
                {
                    var obj = JObject.Parse(reader.ReadToEnd());
                    foreach (var symbol in ((JArray)obj["symbols"] ?? new JArray()).OfType<JObject>())
                    {
                        code = InferCode((string)symbol["className"]);
                        if (code != null) return code;
                    }
                }
                return null;
            }
        }

        private static bool ImportZip(string file, ResourceImportResult result)
        {
            bool isBundle;
            using (var probe = ZipFile.OpenRead(file)) isBundle = probe.GetEntry("yeguo_bundle.json") != null;
            if (isBundle) return ImportDiyBundle(file, result);
            JObject manifest = null;
            string code = null;
            string part = null;
            bool useMask = false;
            int? type = null;
            int? sex = null;
            int? serial = null;
            string displayName = null;

            using (var archive = ZipFile.OpenRead(file))
            {
                var yeguo = archive.GetEntry("yeguo_resource.json");
                if (yeguo != null)
                {
                    using (var sr = new StreamReader(yeguo.Open()))
                        manifest = JObject.Parse(sr.ReadToEnd());
                    code = (string)manifest["code"];
                    part = (string)manifest["part"];
                    displayName = (string)manifest["name"];
                    type = manifest.Value<int?>("type");
                    sex = manifest.Value<int?>("sex");
                    serial = manifest.Value<int?>("serial");
                    useMask = manifest.Value<bool?>("useMask") ?? false;
                }

                if (string.IsNullOrEmpty(code))
                {
                    code = InferCode(Path.GetFileNameWithoutExtension(file));
                    var dataEntry = archive.GetEntry("data.json");
                    if (code == null && dataEntry != null)
                    {
                        using (var sr = new StreamReader(dataEntry.Open()))
                        {
                            var data = JObject.Parse(sr.ReadToEnd());
                            foreach (var sym in ((JArray)data["symbols"] ?? new JArray()).OfType<JObject>())
                            {
                                code = InferCode((string)sym["className"]);
                                if (code != null) break;
                            }
                        }
                    }
                }

                if (part == null && code != null) part = GetPart(code);
                if (manifest != null && (string)manifest["format"] == "YeGuo.H5Costume" && !type.HasValue)
                    return ImportDiyH5Package(file, code, part, sex, serial, displayName, result);

                if (code != null || part != null)
                    PlayerResourceOverrides.ValidateCodeAndRegistration(
                        code, part, type, sex, serial);

                if (archive.GetEntry("data.json") == null && manifest != null)
                {
                    var preview = archive.GetEntry((string)manifest["preview"] ?? "preview.png");
                    if (preview != null && code != null && part != null)
                    {
                        string folder = Path.Combine(ResourcePaths.CostumeCache, code);
                        PlayerResourceOverrides.PrepareForImport(code);
                        Directory.CreateDirectory(folder);
                        string temp = Path.Combine(ResourcePaths.Imported,
                            Guid.NewGuid().ToString("N") + Path.GetExtension(preview.Name));
                        using (var input = preview.Open())
                        using (var output = File.Create(temp)) input.CopyTo(output);
                        var processed = CostumePackageProcessor.ProcessLooseImage(
                            temp, code, part, folder, useMask);
                        TryDelete(temp);
                        if (!processed.Success)
                        {
                            result.Messages.Add(processed.Message);
                            return false;
                        }
                        File.WriteAllText(Path.Combine(folder, "player_override.flag"), DateTime.Now.ToString("s"));
                        RegisterIfPossible(type, part, sex, serial, code, displayName, result);
                        SaveImportedCopy(file);
                        result.Messages.Add("自制包已导入：" + code);
                        return true;
                    }
                }
            }

            if (code == null || part == null)
            {
                SaveImportedCopy(file);
                result.Messages.Add("ZIP 已保存到玩家资源库，但无法识别服装码；请加入 yeguo_resource.json。");
                return true;
            }

            string outputFolder = Path.Combine(ResourcePaths.CostumeCache, code);
            PlayerResourceOverrides.PrepareForImport(code);
            var r = CostumePackageProcessor.ProcessOfficialZip(
                file, code, part, outputFolder, useMask);
            if (!r.Success)
            {
                result.Messages.Add(code + "：" + r.Message);
                SaveImportedCopy(file);
                return false;
            }

            File.WriteAllText(Path.Combine(outputFolder, "player_override.flag"), DateTime.Now.ToString("s"));
            RegisterIfPossible(type, part, sex, serial, code, displayName, result);
            SaveImportedCopy(file);
            result.Messages.Add("H5/玩家 ZIP 已处理：" + code);
            return true;
        }

        private static bool ImportDiyH5Package(string file, string code, string part,
            int? sex, int? serial, string displayName, ResourceImportResult result)
        {
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(part))
                throw new InvalidDataException("自制 H5 包缺少 code 或 part。");
            string tempPng = Path.Combine(ResourcePaths.Imported, Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var info = H5CostumePackageCodec.ExtractPrimaryImage(file, tempPng);
                int resolvedSex = sex ?? info.Sex ?? 0;
                string resolvedName = string.IsNullOrWhiteSpace(displayName) ? info.Name ?? code : displayName;
                string indexPath = ResourcePaths.DataFile("h5_costume_index.json");
                var index = JObject.Parse(File.ReadAllText(indexPath));
                var official = ((JArray)index["items"] ?? new JArray()).OfType<JObject>()
                    .Select(x => (x.Value<int?>("type") ?? 0, x.Value<int?>("serial") ?? 0,
                        (string)x["part"] ?? "", x.Value<int?>("sex") ?? 0)).ToArray();
                var added = DiyGarmentLibrary.Import(tempPng, resolvedName, part, resolvedSex,
                    ResourcePaths.Data, ResourcePaths.CostumeCache, official, file, code);
                try { WorkshopResourceIndex.Refresh(ResourcePaths.Data, ResourcePaths.CostumeCache); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                { result.Messages.Add("自制部件已导入，但 yg 资源索引刷新失败：" + ex.Message); }
                SaveImportedCopy(file);
                result.Registered++;
                result.Messages.Add("H5 自制部件已加入图鉴：" + added.Name);
                return true;
            }
            finally { TryDelete(tempPng); }
        }
        private static bool ImportDiyBundle(string file, ResourceImportResult result)
        {
            string temp = Path.Combine(ManagedCache.TemporaryDirectory, "YeGuo-H5BundleImport-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var candidates = DiyBatchImport.Scan(new[] { file }, temp);
                string indexPath = ResourcePaths.DataFile("h5_costume_index.json");
                var index = JObject.Parse(File.ReadAllText(indexPath));
                var official = ((JArray)index["items"] ?? new JArray()).OfType<JObject>()
                    .Select(x => (x.Value<int?>("type") ?? 0, x.Value<int?>("serial") ?? 0,
                        (string)x["part"] ?? "", x.Value<int?>("sex") ?? 0)).ToArray();
                var imported = DiyBatchImport.Import(candidates, null, null,
                    ResourcePaths.Data, ResourcePaths.CostumeCache, official);
                result.Registered += imported.Imported;
                if (imported.Imported > 0) SaveImportedCopy(file);
                result.Messages.Add($"自制部件合集：成功 {imported.Imported} 件，跳过 {imported.Skipped} 件。");
                result.Messages.AddRange(imported.Messages.Take(12));
                return imported.Imported > 0 || candidates.Count == 0;
            }
            finally { try { Directory.Delete(temp, true); } catch { } }
        }

        private static bool ImportImage(string file, ResourceImportResult result)
        {
            string code = InferCode(Path.GetFileNameWithoutExtension(file));
            SaveImportedCopy(file);
            if (code == null)
            {
                result.Messages.Add("图片已保存到玩家资源库；文件名需包含如 f_hair001 才能自动生成服装缓存。");
                return true;
            }

            string part = GetPart(code);
            PlayerResourceOverrides.ValidateCodeAndRegistration(code, part, null, null, null);
            PlayerResourceOverrides.PrepareForImport(code);
            string folder = Path.Combine(ResourcePaths.CostumeCache, code);
            var processed = CostumePackageProcessor.ProcessLooseImage(
                file, code, part, folder, false);
            if (processed.Success)
                File.WriteAllText(Path.Combine(folder, "player_override.flag"), DateTime.Now.ToString("s"));
            result.Messages.Add(processed.Success
                ? "玩家图片已处理：" + code
                : code + "：" + processed.Message);
            return processed.Success;
        }

        private static bool ImportManifest(string file, ResourceImportResult result)
        {
            var manifest = JObject.Parse(File.ReadAllText(file));
            string image = (string)manifest["image"] ?? (string)manifest["preview"];
            if (string.IsNullOrEmpty(image))
            {
                SaveImportedCopy(file);
                result.Messages.Add("JSON 已保存；缺少 image/preview 字段。");
                return true;
            }

            if (!Path.IsPathRooted(image))
                image = Path.Combine(Path.GetDirectoryName(file), image);
            if (!File.Exists(image))
            {
                result.Messages.Add("清单引用的图片不存在：" + image);
                return false;
            }
            if (new FileInfo(image).Length > 64L * 1024 * 1024)
                throw new InvalidDataException("清单引用的图片超过 64 MiB 限制");

            string code = (string)manifest["code"] ?? InferCode(Path.GetFileNameWithoutExtension(image));
            string part = (string)manifest["part"] ?? GetPart(code);
            if (code == null || part == null)
            {
                result.Messages.Add("清单缺少 code/part，无法加入服装缓存。");
                return false;
            }

            PlayerResourceOverrides.ValidateCodeAndRegistration(
                code, part, manifest.Value<int?>("type"),
                manifest.Value<int?>("sex"), manifest.Value<int?>("serial"));
            PlayerResourceOverrides.PrepareForImport(code);
            bool useMask = manifest.Value<bool?>("useMask") ?? false;
            string folder = Path.Combine(ResourcePaths.CostumeCache, code);
            var processed = CostumePackageProcessor.ProcessLooseImage(
                image, code, part, folder, useMask);
            if (!processed.Success)
            {
                result.Messages.Add(processed.Message);
                return false;
            }

            File.WriteAllText(Path.Combine(folder, "player_override.flag"), DateTime.Now.ToString("s"));
            RegisterIfPossible(manifest.Value<int?>("type"), part,
                manifest.Value<int?>("sex"), manifest.Value<int?>("serial"),
                code, (string)manifest["name"], result);
            SaveImportedCopy(file);
            result.Messages.Add("玩家清单已处理：" + code);
            return true;
        }

        private static void RegisterIfPossible(int? type, string part, int? sex,
            int? serial, string code, string name, ResourceImportResult result)
        {
            if (!type.HasValue || !sex.HasValue || !serial.HasValue) return;
            string indexPath = ResourcePaths.DataFile("h5_costume_index.json");
            JObject index = JObject.Parse(File.ReadAllText(indexPath));
            var items = (JArray)index["items"] ?? new JArray();
            bool exists = items.OfType<JObject>().Any(x =>
                x.Value<int?>("type") == type.Value);
            if (!exists)
            {
                items.Add(new JObject
                {
                    ["type"] = type.Value,
                    ["part"] = part,
                    ["sex"] = sex.Value,
                    ["serial"] = serial.Value,
                    ["logical"] = "player:" + code,
                    ["url"] = ""
                });
                index["items"] = items;
                index["count"] = items.Count;
                File.WriteAllText(Path.Combine(ResourcePaths.Data, "h5_costume_index.json"),
                    index.ToString(Formatting.Indented));
                result.Registered++;
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                string namesPath = ResourcePaths.DataFile("costume_names.json");
                Dictionary<string, string> names;
                try
                {
                    names = JsonConvert.DeserializeObject<Dictionary<string, string>>(
                        File.ReadAllText(namesPath)) ?? new Dictionary<string, string>();
                }
                catch { names = new Dictionary<string, string>(); }
                names[type.Value.ToString()] = name.Trim();
                File.WriteAllText(Path.Combine(ResourcePaths.Data, "costume_names.json"),
                    JsonConvert.SerializeObject(names, Formatting.Indented));
            }
        }

        private static string InferCode(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = CodeRegex.Match(text);
            return m.Success ? m.Groups["code"].Value.ToLowerInvariant() : null;
        }

        private static string GetPart(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            var m = CodeRegex.Match(code);
            return m.Success ? m.Groups["part"].Value.ToLowerInvariant() : null;
        }

        private static void SaveImportedCopy(string file)
        {
            ResourcePaths.Ensure();
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmssfff");
            string dest = Path.Combine(ResourcePaths.Imported,
                stamp + "_" + Path.GetFileName(file));
            File.Copy(file, dest, true);
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch { }
        }
    }
}
