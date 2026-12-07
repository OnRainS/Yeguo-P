using System;
using System.IO;

namespace YeGuo.UI.Prototype;

// Runtime assets ship beside the Avalonia executable. The legacy project is an
// optional development-time fallback for its large (361 MiB) costume cache.
internal static class ResourceLocator
{
    public static string SourceRoot { get; } = Resolve();
    public static string? LegacyRoot => null; // no implicit or environment-selected legacy installation

    private static string Resolve()
    {
        var overrideRoot = Environment.GetEnvironmentVariable("YEGUO_ASSET_ROOT");
        if (!string.IsNullOrWhiteSpace(overrideRoot) && IsValid(overrideRoot))
            return Path.GetFullPath(overrideRoot);

        var appRoot = AppContext.BaseDirectory;
        // An actual release can ship without any game/reference artwork or
        // catalog. Its own branding marks the application directory.
        if (File.Exists(Path.Combine(appRoot, "Assets", "Branding", "YeGuo.ico")) ||
            IsValid(appRoot)) return Path.GetFullPath(appRoot);

        return Path.GetFullPath(appRoot);
    }

    // User-provided reference files live in the managed resource directory.
    // Missing files remain optional; callers decide whether a feature needs them.
    internal static string AssetPath(params string[] parts)
    {
        string relative = Path.Combine(parts);
        string local = Path.Combine(ResourcePaths.Root, "Assets", relative);
        if (File.Exists(local) || Directory.Exists(local)) return local;
        string packaged = Path.Combine(SourceRoot, "Assets", relative);
        if (File.Exists(packaged) || Directory.Exists(packaged)) return packaged;
        if (LegacyRoot is { } legacy)
        {
            string explicitLegacy = Path.Combine(legacy, "Assets", relative);
            if (File.Exists(explicitLegacy) || Directory.Exists(explicitLegacy)) return explicitLegacy;
        }
        return local;
    }

    private static bool IsValid(string root) =>
        Directory.Exists(Path.Combine(root, "Assets", "ActorBase")) &&
        File.Exists(Path.Combine(root, "data", "h5_costume_index.json"));
}
