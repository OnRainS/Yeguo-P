using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

// A tiny machine-local pointer beside the executable is necessary when the entire
// UserData tree has moved. Never include this file in a distribution package.
internal static class UserDataLocation
{
    internal sealed record Location(string? ActiveRoot = null, string? PendingRoot = null, string? Message = null);
    // User data is outside Velopack's replaceable current directory.
    internal static string InstallationRoot => ResolveInstallationRoot(AppContext.BaseDirectory);
    internal static string ResolveInstallationRoot(string contentRoot)
    {
        var content = new DirectoryInfo(Path.GetFullPath(contentRoot));
        if (content.Name.Equals("current", StringComparison.OrdinalIgnoreCase) &&
            content.Parent is { } parent && File.Exists(Path.Combine(parent.FullName, "Update.exe")) &&
            File.Exists(Path.Combine(content.FullName, "sq.version")))
        {
            // The installer owns only App/. Data survives replacement and uninstall.
            if (parent.Name.Equals("App", StringComparison.OrdinalIgnoreCase) &&
                parent.Parent is { } home && File.Exists(Path.Combine(home.FullName, ".yeguo-install")))
                return home.FullName;
            return parent.FullName;
        }
        return content.FullName;
    }
    internal static string DefaultRoot => Path.Combine(InstallationRoot, "UserData");
    internal static string Pointer => Path.Combine(InstallationRoot, "UserData.location.json");
    private static Location? current;
    internal static Location Read()
    {
        if (!File.Exists(Pointer)) return new();
        return JsonSerializer.Deserialize<Location>(File.ReadAllText(Pointer))
            ?? throw new InvalidDataException("用户数据位置配置损坏。");
    }
    internal static string ActiveRoot => (current ??= Read()).ActiveRoot ?? DefaultRoot;
    internal static string? PendingRoot => Read().PendingRoot;
    internal static string? Message => Read().Message;
    private static void Save(Location value)
    {
        var temp = Pointer + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(value)); File.Move(temp, Pointer, true); }
        finally { try { File.Delete(temp); } catch { } }
    }

    internal static string ValidateDestination(string target, string source, string installation)
    {
        target = Normalize(target); source = Normalize(source); installation = Normalize(installation);
        if (Overlaps(target, source)) throw new IOException("新目录不能与现有数据目录重叠。");
        if (!Same(target, Path.Combine(installation, "UserData")) && Overlaps(target, installation))
            throw new IOException("请选择软件目录以外的空文件夹，或默认 UserData 目录。");
        if (Path.GetPathRoot(target) == target) throw new IOException("不能将磁盘根目录作为数据目录。");
        if (File.Exists(target) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
            throw new IOException("请选择现有的空文件夹，或新建一个空文件夹。");
        var parent = Path.GetDirectoryName(target)!;
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("目标上级目录不存在。");
        RejectLinkAncestors(parent);
        if (Directory.Exists(target)) RejectLinkAncestors(target);
        string probe = Path.Combine(parent, ".yeguo-write-" + Guid.NewGuid().ToString("N"));
        try { using (File.Create(probe)) { } } finally { if (File.Exists(probe)) File.Delete(probe); }
        return target;
    }
    internal static void Queue(string target)
    {
        var old = Read();
        target = ValidateDestination(target, ActiveRoot, InstallationRoot);
        // Record only intent. Existing process continues to use its current tree.
        Save(old with { PendingRoot = target, Message = null });
    }
    internal static void Cancel()
    {
        var old = Read();
        Save(old with { PendingRoot = null, Message = null });
    }

    internal static void Initialize(Action<int, int>? progress = null)
    {
        current = Read();
        var source = current.ActiveRoot ?? DefaultRoot;
        if (current.ActiveRoot != null && !Directory.Exists(source))
            throw new DirectoryNotFoundException("已配置的数据目录不可用：" + source);
        if (current.PendingRoot == null) return;
        string target = current.PendingRoot;
        // Never migrate while another instance or detached native drawing process
        // may still have files open. Keep the request for the next clean launch.
        var apps = Process.GetProcessesByName("YeGuo.P").Concat(Process.GetProcessesByName("YeGuo.Light")).Concat(Process.GetProcessesByName("libresprite")).ToArray();
        try
        {
            if (apps.Any(p => p.Id != Environment.ProcessId))
            {
                current = current with { Message = "仍有其他软件实例，暂缓迁移。" };
                Save(current); return;
            }
        }
        finally { foreach (var p in apps) p.Dispose(); }

        string? stage = null;
        bool committed = false;
        var previous = current;
        try
        {
            target = ValidateDestination(target, source, InstallationRoot);
            if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
            if (!File.Exists(Path.Combine(source, "Settings", "portable-v1.ok")))
                throw new IOException("原目录未标记为 YeGuo P 用户数据，拒绝删除。");
            if (!Same(source, DefaultRoot) && Overlaps(source, InstallationRoot))
                throw new IOException("原目录与软件目录重叠。");
            var oldPrefsPath = Path.Combine(source, "Settings", "storage.json");
            var oldPrefs = File.Exists(oldPrefsPath)
                ? JsonSerializer.Deserialize<StoragePreferences>(File.ReadAllText(oldPrefsPath)) ?? new()
                : new StoragePreferences();
            if (oldPrefs.ResourceSource != null || oldPrefs.SessionSource != null)
                throw new IOException("旧版目录迁移尚未完成，请先完成旧迁移后再次选择位置。");
            var oldResources = StoragePreferences.Resolve(oldPrefs.ResourceRoot, Path.Combine(source, "Resources"));
            var oldRuntime = StoragePreferences.Resolve(oldPrefs.RuntimeRoot, source);
            var sourceTree = new List<(string Source,string Relative)> { (source, "") };
            // Refuse ambiguous overlaps. External old roots are migrated by
            // explicit known subtree; never remove arbitrary unrelated files.
            if (!Same(oldResources, Path.Combine(source, "Resources")))
            {
                if (Overlaps(oldResources, source) || Overlaps(oldResources, target))
                    throw new IOException("旧素材位置与数据目录重叠，请先整理旧位置。");
                sourceTree.Add((oldResources, "Resources"));
            }
            if (!Same(oldRuntime, source))
            {
                if (Overlaps(oldRuntime, source) || Overlaps(oldRuntime, target) || Overlaps(oldRuntime, oldResources))
                    throw new IOException("旧缓存位置与数据目录重叠，请先整理旧位置。");
                foreach (string name in new[] { "Logs", "Cache", "Recovery" })
                {
                    string folder = Path.Combine(oldRuntime, name);
                    if (Directory.Exists(folder)) sourceTree.Add((folder, name));
                }
            }
            stage = target + ".migrating-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(stage);
            var proofs = new Dictionary<string, Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
            proofs[source] = CopyVerified(source, stage, progress);
            foreach (var pair in sourceTree.Skip(1))
            {
                string dest = Path.Combine(stage, pair.Relative);
                if (Directory.Exists(dest))
                {
                    string archive = Path.Combine(stage, "LegacyData", "BeforeLocationMove-" + Guid.NewGuid().ToString("N"), pair.Relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
                    Directory.Move(dest, archive);
                }
                proofs[pair.Source] = CopyVerified(pair.Source, dest, progress);
            }
            // The migrated configuration follows the new single data root.
            string prefs = Path.Combine(stage, "Settings", "storage.json");
            Directory.CreateDirectory(Path.GetDirectoryName(prefs)!);
            File.WriteAllText(prefs, JsonSerializer.Serialize(oldPrefs with
            { ResourceRoot = null, ResourceSource = null, RuntimeRoot = null, SessionSource = null }));
            if (Directory.Exists(target)) Directory.Delete(target, false); // must still be empty
            Directory.Move(stage, target);
            stage = null;
            var next = new Location(Same(target, DefaultRoot) ? null : target, null, "用户数据迁移完成。");
            // Switching the pointer is the commit point. No old file is deleted
            // before the new tree was verified and the new pointer persisted.
            Save(next);
            current = next;
            committed = true;
            var retained = new List<string>();
            foreach (var pair in sourceTree.AsEnumerable().Reverse())
            {
                try
                {
                    // Legacy external paths were owned by the old application;
                    // only delete its dedicated generated resource directory and
                    // known runtime children. Never delete an arbitrary parent.
                    if (pair.Relative == "Resources" &&
                        !Path.GetFileName(Normalize(pair.Source)).Equals("YeGuo P Resources", StringComparison.OrdinalIgnoreCase))
                    { retained.Add(pair.Source); continue; }
                    if (pair.Relative != "" && pair.Relative != "Resources" &&
                        !Path.GetFileName(Normalize(oldRuntime)).Equals("YeGuo P Cache", StringComparison.OrdinalIgnoreCase))
                    { retained.Add(pair.Source); continue; }
                    if (!MatchesProof(pair.Source, proofs[pair.Source]) || !SafeDelete(pair.Source)) retained.Add(pair.Source);
                }
                catch { retained.Add(pair.Source); }
            }
            if (!Same(oldRuntime, source) && Directory.Exists(oldRuntime) &&
                Path.GetFileName(oldRuntime).Equals("YeGuo P Cache", StringComparison.OrdinalIgnoreCase))
            {
                try { if (!Directory.EnumerateFileSystemEntries(oldRuntime).Any()) Directory.Delete(oldRuntime); else retained.Add(oldRuntime); }
                catch { retained.Add(oldRuntime); }
            }
            if (retained.Count > 0)
            {
                current = next with { Message = "新目录已启用；以下旧目录未能安全清理：" + string.Join("；", retained) };
                Save(current);
            }
        }
        catch (Exception ex)
        {
            if (!committed)
            {
                current = previous with { PendingRoot = null, Message = "迁移未完成，仍使用原目录：" + ex.Message };
                Save(current);
            }
            else current = current! with { Message = "新目录已启用，旧目录清理未完成：" + ex.Message };
        }
        finally { if (stage != null) try { SafeDelete(stage); } catch { } }
    }

    internal static Dictionary<string,string> CopyVerified(string source, string target, Action<int,int>? progress = null)
    {
        RejectLinkAncestors(source);
        var entries = Enumerate(source).ToArray();
        Directory.CreateDirectory(target);
        var proof = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        progress?.Invoke(0, entries.Length);
        foreach (var file in entries)
        {
            string dest = Path.Combine(target, Path.GetRelativePath(source, file));
            if (Directory.Exists(file)) { Directory.CreateDirectory(dest); proof[file] = "directory"; }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, false);
                File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(file));
                var digest = Hash(file);
                proof[file] = Convert.ToHexString(digest);
                if (!digest.SequenceEqual(Hash(dest)))
                    throw new IOException("迁移校验失败：" + Path.GetRelativePath(source, file));
            }
            if (++count % 64 == 0 || count == entries.Length) progress?.Invoke(count, entries.Length);
        }
        // Refuse if files appeared/disappeared while copying.
        if (!entries.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).SequenceEqual(
            Enumerate(source).OrderBy(x => x, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase))
            throw new IOException("迁移期间原目录内容发生变化。");
        return proof;
    }
    private static bool MatchesProof(string root, Dictionary<string,string> proof)
    {
        var actual = Enumerate(root).ToArray();
        return actual.Length == proof.Count && actual.All(path => proof.TryGetValue(path, out var expected) &&
            expected == (Directory.Exists(path) ? "directory" : Convert.ToHexString(Hash(path))));
    }
    private static byte[] Hash(string path) { using var s = File.OpenRead(path); return SHA256.HashData(s); }
    private static IEnumerable<string> Enumerate(string root)
    {
        var stack = new Stack<string>(); stack.Push(root);
        while (stack.Count > 0)
            foreach (string path in Directory.EnumerateFileSystemEntries(stack.Pop()))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("迁移目录中含符号链接或联接点，已拒绝：" + path);
                yield return path;
                if (Directory.Exists(path)) stack.Push(path);
            }
    }
    private static bool SafeDelete(string directory)
    {
        if (!Directory.Exists(directory)) return true;
        RejectLinkAncestors(directory);
        foreach (var _ in Enumerate(directory)) { }
        Directory.Delete(directory, true);
        return true;
    }
    private static void RejectLinkAncestors(string path)
    {
        for (DirectoryInfo? dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("不支持链接目录：" + dir.FullName);
    }
    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static bool Same(string a, string b) => Normalize(a).Equals(Normalize(b), StringComparison.OrdinalIgnoreCase);
    private static bool Overlaps(string a, string b)
    {
        a = Normalize(a); b = Normalize(b);
        return Same(a,b) || a.StartsWith(b + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
            b.StartsWith(a + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
}
