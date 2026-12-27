using System;
using System.IO;
namespace YeGuo.Light.Desktop
{
    internal static class LightPaths
    {
        internal static readonly string Data = ResolveDataRoot(AppDomain.CurrentDomain.BaseDirectory);
        internal static string Personal => Path.Combine(Data, "Light");
        internal static string Cache => Path.Combine(Data, "Cache", "Light");
        internal static string Browser => Path.Combine(Cache, "CefCache");
        internal static string Logs => Path.Combine(Data, "Logs", "Light");

        internal static string ResolveDataRoot(string path)
        {
            var content = new DirectoryInfo(path);
            if (content.Name.Equals("YeGuoLight", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(content.Parent?.Name, "Components", StringComparison.OrdinalIgnoreCase))
                content = content.Parent.Parent;
            var root = content;
            if (content.Name.Equals("current", StringComparison.OrdinalIgnoreCase) && content.Parent != null &&
                File.Exists(Path.Combine(content.Parent.FullName, "Update.exe")) && File.Exists(Path.Combine(content.FullName, "sq.version")))
            {
                root = content.Parent;
                if (root.Name.Equals("App", StringComparison.OrdinalIgnoreCase) && root.Parent != null &&
                    File.Exists(Path.Combine(root.Parent.FullName, ".yeguo-install"))) root = root.Parent;
            }
            var pointer = Path.Combine(root.FullName, "UserData.location.json");
            if (File.Exists(pointer))
            {
                string active = (string)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(pointer))["ActiveRoot"];
                if (!string.IsNullOrWhiteSpace(active))
                {
                    if (!Path.IsPathRooted(active) || !Directory.Exists(active))
                        throw new DirectoryNotFoundException("用户数据目录不可用：" + active);
                    return active;
                }
            }
            return Path.Combine(root.FullName, "UserData");
        }

        internal static void Initialize()
        {
            Directory.CreateDirectory(Logs);
            var temp = Directory.CreateDirectory(Path.Combine(Cache, "Runtime")).FullName;
            Environment.SetEnvironmentVariable("TEMP", temp);
            Environment.SetEnvironmentVariable("TMP", temp);
            Directory.CreateDirectory(Browser);
            Directory.CreateDirectory(Personal);
            // Import only personal files, never cookies, sessions or historical caches.
            var marker = Path.Combine(Personal, ".imported-v1");
            if (File.Exists(marker)) return;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var characters = Path.Combine(local, "YeGuo Light", "characters");
            if (Directory.Exists(characters))
                foreach (var actor in Directory.GetDirectories(characters))
                {
                    long id;
                    if (long.TryParse(Path.GetFileName(actor), out id) && id > 0)
                        Import(Path.Combine(actor, "dress"), Path.Combine(Personal, "characters", Path.GetFileName(actor), "dress"), "*.txt");
                }
            Import(Path.Combine(local, "YeGuo", "RoomBlueprints"), Path.Combine(Personal, "RoomBlueprints"), "*.ygr");
            File.WriteAllText(marker, "1");
        }

        private static void Import(string from, string to, string pattern)
        {
            if (!Directory.Exists(from)) return;
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from, pattern))
            {
                var target = Path.Combine(to, Path.GetFileName(file));
                if (File.Exists(target) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                var stage = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.Copy(file, stage); File.Move(stage, target); }
                finally { if (File.Exists(stage)) File.Delete(stage); }
            }
        }

        internal static string ComponentDirectory
        {
            get
            {
                var root = AppDomain.CurrentDomain.BaseDirectory;
                var component = Path.Combine(root, "Components", "YeGuoLight");
                return Directory.Exists(component) ? component : root;
            }
        }
    }
}
