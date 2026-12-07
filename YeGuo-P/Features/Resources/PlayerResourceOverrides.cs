#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace YeGuo.UI.Prototype
{
    internal static class PlayerResourceOverrides
    {
        private static readonly Regex CodePattern = new Regex(
            @"^[mfu]_(cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)[0-9]{3,}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string BackupRoot => Path.Combine(ResourcePaths.Root, "official_backups");
        private static string ArchiveRoot => Path.Combine(ResourcePaths.Root, "removed_overrides");

        public static bool IsValidCode(string code)
        {
            return !string.IsNullOrWhiteSpace(code) && CodePattern.IsMatch(code);
        }

        public static void ValidateCodeAndRegistration(
            string code, string part, int? type, int? sex, int? serial)
        {
            if (!IsValidCode(code))
                throw new InvalidDataException("资源码格式无效：" + code);
            if (string.IsNullOrEmpty(part) ||
                !code.Substring(2).StartsWith(part, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(code.Substring(2), part + ExtractSerial(code),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("服装部位与资源码不一致：" + part + " / " + code);

            if (!type.HasValue && !sex.HasValue && !serial.HasValue) return;
            if (!type.HasValue || !sex.HasValue || !serial.HasValue)
                throw new InvalidDataException("填写物品 ID 时必须同时提供 type、sex、serial");
            if (type.Value <= 0 || sex.Value < 0 || sex.Value > 2 || serial.Value <= 0)
                throw new InvalidDataException("type、sex、serial 不符合有效范围");

            string expected = (sex == 1 ? "m" : sex == 2 ? "f" : "u") +
                "_" + part + serial.Value.ToString("000");
            if (!string.Equals(expected, code, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("type/part/sex/serial 与 code 不匹配");

            var index = JObject.Parse(File.ReadAllText(ResourcePaths.DataFile("h5_costume_index.json")));
            foreach (JObject item in ((JArray)index["items"] ?? new JArray()).OfType<JObject>())
            {
                int existingType = item.Value<int?>("type") ?? 0;
                string existingPart = (string)item["part"];
                int existingSex = item.Value<int?>("sex") ?? 0;
                int existingSerial = item.Value<int?>("serial") ?? 0;
                string existingCode = (existingSex == 1 ? "m" : existingSex == 2 ? "f" : "u") +
                    "_" + existingPart + existingSerial.ToString("000");
                if ((existingType == type.Value && !string.Equals(existingCode, code,
                        StringComparison.OrdinalIgnoreCase)) ||
                    (string.Equals(existingCode, code, StringComparison.OrdinalIgnoreCase)
                     && existingType != type.Value))
                    throw new InvalidDataException("玩家 ID 或资源码与现有图鉴条目冲突：" +
                        existingType + " / " + existingCode);
            }
        }

        private static string ExtractSerial(string code)
        {
            var match = Regex.Match(code, @"[0-9]+$");
            return match.Success ? match.Value : "";
        }

        public static void PrepareForImport(string code)
        {
            CostumePackStore.WaitForMigrationAsync().GetAwaiter().GetResult();
            if (!IsValidCode(code)) throw new InvalidDataException("非法资源码");
            string target = Path.Combine(ResourcePaths.CostumeCache, code);
            string backup = Path.Combine(BackupRoot, code);
            if (!Directory.Exists(target) && CostumePackStore.IsPacked(code) && !Directory.Exists(backup))
            {
                CopyDirectory(CostumePackStore.MaterializeDirectory(code), backup);
            }
            if (Directory.Exists(target) &&
                !File.Exists(Path.Combine(target, "player_override.flag")) &&
                !Directory.Exists(backup))
            {
                CopyDirectory(target, backup);
            }
        }

        public static string[] ListOverrides()
        {
            ResourcePaths.Ensure();
            return Directory.GetDirectories(ResourcePaths.CostumeCache)
                .Where(x => File.Exists(Path.Combine(x, "player_override.flag")))
                .Select(Path.GetFileName).Where(IsValidCode)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static string Restore(string code)
        {
            if (!IsValidCode(code)) throw new InvalidDataException("非法资源码");
            string target = Path.Combine(ResourcePaths.CostumeCache, code);
            if (!File.Exists(Path.Combine(target, "player_override.flag")))
                throw new InvalidOperationException("该资源不是玩家覆盖，无法恢复");
            Directory.CreateDirectory(ArchiveRoot);
            string removed = Path.Combine(ArchiveRoot,
                code + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmssfff"));
            Directory.Move(target, removed);

            string backup = Path.Combine(BackupRoot, code);
            try
            {
                if (Directory.Exists(backup))
                {
                    CopyDirectory(backup, target);
                }
                UndoPlayerRegistry(code);
                if (Directory.Exists(backup)) Directory.Delete(backup, true);
            }
            catch
            {
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(removed, target);
                throw;
            }
            return Directory.Exists(target)
                ? "已恢复本机备份中的官方资源：" + code
                : "已移除玩家覆盖，后续会从官方/内置缓存查找：" + code;
        }

        private static void UndoPlayerRegistry(string code)
        {
            string path = ResourcePaths.DataFile("h5_costume_index.json");
            var index = JObject.Parse(File.ReadAllText(path));
            var items = (JArray)index["items"] ?? new JArray();
            var removedTypes = items.OfType<JObject>()
                .Where(x => (string)x["logical"] == "player:" + code)
                .Select(x => x.Value<int>("type")).ToList();
            foreach (var item in items.OfType<JObject>()
                .Where(x => (string)x["logical"] == "player:" + code).ToList())
                item.Remove();
            index["count"] = items.Count;
            index["items"] = items;
            File.WriteAllText(Path.Combine(ResourcePaths.Data, "h5_costume_index.json"),
                index.ToString(Formatting.Indented));

            string namesFile = ResourcePaths.DataFile("costume_names.json");
            if (!File.Exists(namesFile)) return;
            var names = JsonConvert.DeserializeObject<Dictionary<string, string>>(
                File.ReadAllText(namesFile)) ?? new Dictionary<string, string>();
            var bundledFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "data", "costume_names.json");
            var bundled = File.Exists(bundledFile)
                ? JsonConvert.DeserializeObject<Dictionary<string, string>>(
                    File.ReadAllText(bundledFile))
                : new Dictionary<string, string>();
            foreach (int type in removedTypes)
            {
                string original;
                if (bundled != null && bundled.TryGetValue(type.ToString(), out original))
                    names[type.ToString()] = original;
                else names.Remove(type.ToString());
            }
            // Also restore official names that a same-ID local override may have changed.
            foreach (JObject item in items.OfType<JObject>())
            {
                string existingCode = ((item.Value<int?>("sex") ?? 0) == 1 ? "m"
                    : (item.Value<int?>("sex") ?? 0) == 2 ? "f" : "u") +
                    "_" + (string)item["part"] + (item.Value<int?>("serial") ?? 0).ToString("000");
                if (!string.Equals(existingCode, code, StringComparison.OrdinalIgnoreCase)) continue;
                string id = (item.Value<int?>("type") ?? 0).ToString();
                string original;
                if (bundled != null && bundled.TryGetValue(id, out original)) names[id] = original;
                else names.Remove(id);
            }
            File.WriteAllText(Path.Combine(ResourcePaths.Data, "costume_names.json"),
                JsonConvert.SerializeObject(names, Formatting.Indented));
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
            {
                if (Path.GetFileName(file).Equals(".pack-materialized", StringComparison.OrdinalIgnoreCase))
                    continue;
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
            }
            foreach (string folder in Directory.GetDirectories(source))
                CopyDirectory(folder, Path.Combine(dest, Path.GetFileName(folder)));
        }
    }
}
