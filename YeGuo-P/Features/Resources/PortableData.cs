using System;
using System.IO;

namespace YeGuo.UI.Prototype;

// All application-owned state is relative to the executable by default.
// Read legacy profiles only during first migration; never write to them.
internal static class PortableData
{
    public static readonly string Root = UserDataLocation.ActiveRoot;
    public static readonly string Settings = Path.Combine(Root, "Settings");
    public static readonly string NativeEditor = Path.Combine(Settings, "LibreSprite");
    public static readonly string Projects = Path.Combine(Root, "Projects");
    public static readonly string Templates = Path.Combine(Root, "Templates");
    public static readonly string Wardrobe = Path.Combine(Root, "Wardrobe");
    public static readonly string Drafts = Path.Combine(Projects, "Drafts");
    public static readonly string Favorites = Path.Combine(Settings, "favorites.json");
    public static readonly string LegacyProfile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeGuo Dress Simulator");
    public static readonly string LegacyProjects = Path.Combine(LegacyProfile, "LibreSprite Templates");
    public static readonly string MigrationMarker = Path.Combine(Settings, "portable-v1.ok");
    public static readonly string DefaultResources = Path.Combine(Root, "Resources");

    internal static void MigrateUserData(Action<int,int>? progress)
    {
        if (File.Exists(MigrationMarker)) return;
        Directory.CreateDirectory(Settings);
        ResourcePaths.SeedPortableDirectory(Projects, LegacyProjects, progress);
        ResourcePaths.SeedPortableDirectory(Wardrobe, Path.Combine(LegacyProfile, "wardrobe"), progress);
        ResourcePaths.SeedPortableDirectory(Drafts, Path.Combine(LegacyProfile, "workshop-drafts"), progress);
        string oldFavorites = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YeGuo UI Prototype", "favorites.json");
        if (!File.Exists(Favorites) && File.Exists(oldFavorites)) File.Copy(oldFavorites, Favorites);
        // Rewrite only the pointer, not the original project or external saves.
        string last = Path.Combine(Projects, "last-project.txt");
        if (File.Exists(last))
        {
            string path = File.ReadAllText(last).Trim();
            if (Path.IsPathFullyQualified(path))
            {
                string relative = Path.GetRelativePath(LegacyProjects, path);
                if (!Path.IsPathRooted(relative) && relative != ".." &&
                    !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                    File.Exists(Path.Combine(Projects, relative)))
                    File.WriteAllText(last, relative);
                else File.WriteAllText(last, StoreProjectPath(path));
            }
        }
        // Keep the old logs as an archive; never overwrite this launch's log.
        string oldLogs = Path.Combine(LegacyProfile, "Logs");
        if (Directory.Exists(oldLogs))
            ResourcePaths.SeedPortableDirectory(Path.Combine(Root, "Logs", "Legacy"), oldLogs, progress);
    }

    internal static void InitializeNativeEditor(string bridgeSessions)
    {
        Directory.CreateDirectory(NativeEditor);
        string marker = Path.Combine(NativeEditor, "portable-editor-v1.ok");
        if (!File.Exists(marker))
        {
            string old = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite");
            foreach (string name in new[] { "files", "palettes", "scripts", "sessions" })
            {
                string source = Path.Combine(old, name), target = Path.Combine(NativeEditor, name);
                if (Directory.Exists(source) && !Directory.Exists(target))
                    Directory.Move(source, target);
            }
            if (Directory.Exists(old))
                foreach (string file in Directory.EnumerateFiles(old))
                {
                    string name = Path.GetFileName(file);
                    if (name == "libresprite.ini" || name.StartsWith("user.", StringComparison.OrdinalIgnoreCase))
                    {
                        string target = Path.Combine(NativeEditor, name);
                        if (!File.Exists(target)) File.Move(file, target);
                    }
                }
            // Native crash sessions copied by earlier versions were mixed into the
            // bridge directory. Return only known native session shapes to the
            // native recovery service; keep originals if a target already exists.
            if (Directory.Exists(bridgeSessions))
                foreach (string source in Directory.EnumerateDirectories(bridgeSessions))
                    if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(source), @"^\d{8}-\d{6}-\d+$") &&
                        File.Exists(Path.Combine(source, "pid")) &&
                        (File.GetAttributes(source) & FileAttributes.ReparsePoint) == 0)
                        ResourcePaths.SeedPortableDirectory(Path.Combine(NativeEditor, "sessions", Path.GetFileName(source)), source);
            File.WriteAllText(marker, "1");
        }
        // Win32 GetEnvironmentVariableW is used by the native resolver; the
        // environment is process-local and inherited by diagnostic child editors.
        Environment.SetEnvironmentVariable("YEGUO_NATIVE_USER_DIR", NativeEditor);
    }

    internal static string StoreProjectPath(string path)
    {
        if (!Path.IsPathFullyQualified(path)) return path;
        string relative = Path.GetRelativePath(Projects, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? relative : path;
    }

    internal static string ResolveProjectPath(string path) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, Projects);
}
