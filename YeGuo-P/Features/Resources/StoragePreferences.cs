using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace YeGuo.UI.Prototype;

// Machine-local choices, never included in a release package.
internal sealed record StoragePreferences(string? ResourceRoot = null, string? ResourceSource = null,
    string? RuntimeRoot = null, string? SessionSource = null, bool ClearOfficialArchives = false, bool AutoClean = true)
{
    internal static string FilePath => Path.Combine(PortableData.Settings, "storage.json");
    internal static StoragePreferences Load() =>
        AtomicTextFile.LoadConfig(FilePath, () => new StoragePreferences()) with { AutoClean = true };

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var portable = this with
        {
            ResourceRoot = StorePath(ResourceRoot), ResourceSource = StorePath(ResourceSource),
            RuntimeRoot = StorePath(RuntimeRoot), SessionSource = StorePath(SessionSource)
        };
        AtomicTextFile.SaveConfig(FilePath, portable);
    }

    internal static string Resolve(string? path, string fallback)
    {
        if (string.IsNullOrWhiteSpace(path)) return fallback;
        if (Path.IsPathFullyQualified(path)) return Path.GetFullPath(path);
        string full = Path.GetFullPath(path, UserDataLocation.InstallationRoot);
        string relative = Path.GetRelativePath(UserDataLocation.InstallationRoot, full);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : fallback;
    }

    private static string? StorePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!Path.IsPathFullyQualified(path)) return path;
        string relative = Path.GetRelativePath(UserDataLocation.InstallationRoot, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? relative : path;
    }

    internal static string NewDestination(string parent, string name, params string[] protectedRoots)
    {
        string target = Path.GetFullPath(Path.Combine(parent, name));
        foreach (string root in protectedRoots)
        {
            if (Overlaps(target, root))
                throw new IOException("新目录不能与当前数据目录或程序目录重叠。");
        }
        if (Directory.Exists(target) || File.Exists(target))
            throw new IOException("目标目录已存在。请选择另一个位置，软件会创建独立的数据目录。");
        // Test write access without creating the destination that startup will seed.
        string probe = Path.Combine(parent, ".yeguo-write-" + Guid.NewGuid().ToString("N"));
        try { using (File.Create(probe)) { } }
        finally { if (File.Exists(probe)) File.Delete(probe); }
        return target;
    }

    private static bool Overlaps(string a, string b)
    {
        a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a));
        b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b));
        return a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class ManagedCache
{
    private static readonly Lazy<string> Current = new(CreateCurrent);
    public static string TemporaryDirectory => Current.Value;
    private static string CreateCurrent()
    {
        string path = Path.Combine(ResourcePaths.TempRoot, Environment.ProcessId + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        // Automatic cache cleanup already runs off the UI thread on next startup.
        // Do not walk and delete a potentially large temporary tree during process exit.
        if (!ResourcePaths.Storage.AutoClean)
            AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { DeleteTree(path); } catch { } };
        return path;
    }

    internal static long Size(string path)
    {
        try
        {
            if (!Directory.Exists(path) || IsLink(path)) return 0;
            return Directory.EnumerateFiles(path, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }).Sum(file => { try { return new FileInfo(file).Length; } catch { return 0L; } });
        }
        catch { return 0; }
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    // Refuse a tree with links rather than follow junctions into external files.
    internal static bool DeleteTree(string path)
    {
        if (!Directory.Exists(path)) return true;
        if (IsLink(path)) return false;
        var pending = new System.Collections.Generic.Stack<string>();
        pending.Push(path);
        while (pending.Count > 0)
            foreach (string entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
            {
                if (IsLink(entry)) return false;
                if (Directory.Exists(entry)) pending.Push(entry);
            }
        Directory.Delete(path, true);
        return true;
    }

    internal static int ClearTemporary(string root, Func<int,bool>? alive = null)
    {
        if (!Directory.Exists(root) || IsLink(root)) return 0;
        alive ??= ResourcePaths.IsProcessAlive;
        int removed = 0;
        foreach (string path in Directory.EnumerateDirectories(root))
        {
            try
            {
                var name = Path.GetFileName(path).Split('-', 2);
                if (name.Length != 2 || !int.TryParse(name[0], out int pid) || pid <= 0 ||
                    !Guid.TryParseExact(name[1], "N", out _) || alive(pid)) continue;
                if (DeleteTree(path)) removed++;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    // Only remove the proven official archive bytes, not any PNG, project,
    // override, index, template or unknown file. Run before catalog loading.
    internal static int ClearOfficialZipArchives(string cache, OfficialResourceSnapshot snapshot, Action<int,int>? progress = null)
    {
        if (!Directory.Exists(cache) || IsLink(cache)) return 0;
        int removed = 0, done = 0;
        var records = snapshot.Records.Where(r => r.Downloadable).ToArray();
        foreach (var record in records)
        {
            try
            {
                string folder = Path.Combine(cache, record.Code);
                if (Directory.Exists(folder) && (IsLink(folder) || File.Exists(Path.Combine(folder, "player_override.flag")))) continue;
                if (CostumePackStore.IsPacked(record.Code))
                {
                    if (CostumePackStore.RemoveEntry(record.Code, "asset.zip", record.Hash)) removed++;
                    continue;
                }
                if (!Directory.Exists(folder) || IsLink(folder) ||
                    File.Exists(Path.Combine(folder, "player_override.flag"))) continue;
                string zip = Path.Combine(folder, "asset.zip");
                if (!File.Exists(zip) || IsLink(zip)) continue;
                string digest;
                using (var stream = File.OpenRead(zip))
                    digest = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream));
                if (!digest.Equals(record.Hash, StringComparison.OrdinalIgnoreCase)) continue;
                string preview = Path.Combine(folder, "catalog.png");
                string marker = Path.Combine(folder, OfficialResourceSnapshot.PrunedArchiveMarker);
                if (!File.Exists(preview) || IsLink(preview) || new FileInfo(preview).Length == 0 ||
                    (File.Exists(marker) && IsLink(marker))) continue;
                AtomicTextFile.Write(marker, record.Hash);
                File.Delete(zip);
                removed++;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { if (++done % 128 == 0 || done == records.Length) progress?.Invoke(done, records.Length); }
        }
        return removed;
    }

    internal static int ClearLogs()
    {
        int removed = 0;
        foreach (string path in new[] { Path.Combine(ResourcePaths.Logs, "errors.log"),
            Path.Combine(ResourcePaths.Logs, "errors.log.old"), Path.Combine(ResourcePaths.Logs, "startup-timing.log"),
            Path.Combine(ResourcePaths.EmbeddedEditor, "embedded-editor.log"), Path.Combine(ResourcePaths.Logs, "embedded-editor.log") })
        {
            try { if (File.Exists(path) && !IsLink(path) && !IsLink(Path.GetDirectoryName(path)!)) { File.Delete(path); removed++; } }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }
}
