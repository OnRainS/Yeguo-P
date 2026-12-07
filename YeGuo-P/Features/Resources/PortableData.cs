using System;
using System.IO;

namespace YeGuo.UI.Prototype;

// All application-owned state is relative to the executable by default.
// A fresh installation never imports data from another installation.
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
    public static readonly string MigrationMarker = Path.Combine(Settings, "portable-v1.ok");
    public static readonly string DefaultResources = Path.Combine(Root, "Resources");

    internal static void InitializeUserDirectories()
    {
        foreach (string directory in new[] { Settings, Projects, Templates, Wardrobe, Drafts })
            Directory.CreateDirectory(directory);
    }

    internal static void InitializeNativeEditor(string bridgeSessions)
    {
        Directory.CreateDirectory(NativeEditor);
        string marker = Path.Combine(NativeEditor, "portable-editor-v1.ok");
        if (!File.Exists(marker))
        {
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
