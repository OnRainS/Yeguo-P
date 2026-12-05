using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace YeGuo.UI.Prototype;

// Use the bundled ThirdParty/LibreSprite directory as the canonical runtime.
// This native build requires an ASCII installation path; user artwork and sessions
// remain in the user's workshop and AppData rather than a duplicated engine tree.
internal static class LibreSpriteRuntime
{
    public static string Prepare(string bundledExe, string workshop, string project, bool referenceOnly = false)
    {
        string runtime = Path.GetFullPath(Path.GetDirectoryName(bundledExe)!);
        // LibreSprite and its native bridge are shipped together in ThirdParty/LibreSprite.
        // Use that canonical payload directly instead of cloning a second 110 MiB engine
        // tree into EmbeddedEditor on every application launch.
        // User documents and session directories may still use Chinese names, but the
        // native engine installation directory itself must remain ASCII-only.
        if (runtime.Any(c => c > 127))
            throw new InvalidOperationException(
                "绘图内核暂不支持中文等非英文安装路径。请关闭软件，将整个软件文件夹移动到纯英文路径后重新打开。作品和缓存不受影响。");
        if (!File.Exists(bundledExe) ||
            !File.Exists(Path.Combine(runtime, "InProcessDeps", "yeguo-editor-host.dll")))
            throw new FileNotFoundException("绘图内核或 YeGuo 原生桥接组件不完整。", bundledExe);
        Directory.CreateDirectory(PortableData.NativeEditor);
        string config = Path.Combine(PortableData.NativeEditor, "libresprite.ini");
        string previousConfig = Path.Combine(workshop, "EmbeddedEditor", "libresprite.ini");
        if (!File.Exists(config) && File.Exists(previousConfig))
            File.Copy(previousConfig, config, overwrite: false);

        if (!File.Exists(config)) File.WriteAllText(config,
            "[GfxMode]\nMaximized = false\nWidth = 1200\nHeight = 720\n" +
            "\n[general]\nlanguage = zh\nscreen_scale = 1\nvisible_timeline = true\n" +
            "\n[experimental]\nui_scale = 2\n\n[MiniEditor]\nEnabled = false\n" +
            "\n[layout:main_window]\ncolor_bar_splitter = 80\npalette_spectrum_splitter = 80\ntimeline_splitter = 72\n", new UTF8Encoding(false));
        // LibreSprite natively restores its active layer from a per-document INI.
        // Initialize only once so subsequent sessions keep the user's selection.
        EnsureChineseLanguage(config);
        string configName = new string(project.Select(c => c is ' ' or '/' or '\\' or ':' or '.' ? '-' : c).ToArray());
        string preferences = Path.Combine(PortableData.NativeEditor, "files", configName + ".ini");
        if (!referenceOnly && (!File.Exists(preferences) || new FileInfo(preferences).Length == 0))
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(project, ".yeguo.json")));
            int layer = manifest.RootElement.GetProperty("layers").EnumerateArray()
                .Select((item, index) => (item, index)).First(x => x.item.GetProperty("export").GetBoolean()).index;
            Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
            File.WriteAllText(preferences, "[site]\nframe = 0\nlayer = " + layer + "\n", new UTF8Encoding(false));
        }
        return Path.Combine(runtime, Path.GetFileName(bundledExe));
    }

    private static void EnsureChineseLanguage(string config)
    {
        var lines = File.ReadAllLines(config, Encoding.UTF8).ToList();
        bool inGeneral = false;
        bool foundGeneral = false;
        bool foundLanguage = false;

        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                if (inGeneral && !foundLanguage)
                {
                    lines.Insert(i, "language = zh");
                    foundLanguage = true;
                    i++;
                }
                inGeneral = string.Equals(trimmed, "[general]", StringComparison.OrdinalIgnoreCase);
                foundGeneral |= inGeneral;
                continue;
            }

            if (inGeneral && Regex.IsMatch(lines[i], @"^\s*language\s*=", RegexOptions.IgnoreCase))
            {
                lines[i] = Regex.Replace(lines[i], @"^(\s*language\s*=\s*).*$", "$1zh", RegexOptions.IgnoreCase);
                foundLanguage = true;
            }
        }

        if (inGeneral && !foundLanguage)
        {
            lines.Add("language = zh");
            foundLanguage = true;
        }
        if (!foundGeneral)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add(string.Empty);
            lines.Add("[general]");
            lines.Add("language = zh");
        }

        File.WriteAllText(config, string.Join(Environment.NewLine, lines) + Environment.NewLine, new UTF8Encoding(false));
    }

}
