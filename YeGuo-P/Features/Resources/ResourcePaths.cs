using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

internal static class ResourcePaths
{
    private static int _embeddedSessionCleanupStarted;
    internal static readonly StoragePreferences Storage = StoragePreferences.Load();
    public static readonly string RuntimeRoot = StoragePreferences.Resolve(Storage.RuntimeRoot, PortableData.Root);
    public static readonly string Logs = Path.Combine(RuntimeRoot, "Logs");
    public static readonly string TempRoot = Path.Combine(RuntimeRoot, "Cache", "Temporary");
    public static readonly string EmbeddedEditor = Path.Combine(RuntimeRoot, "Recovery");
    public static readonly string EmbeddedSessions = Path.Combine(EmbeddedEditor, "Sessions");
    public static readonly string Root = StoragePreferences.Resolve(Storage.ResourceRoot, PortableData.DefaultResources);
    public static readonly string CostumeCache = Path.Combine(Root, "h5_costumes");
    public static readonly string Imported = Path.Combine(Root, "imports");
    public static readonly string Data = Path.Combine(Root, "data");
    public static readonly string StateFile = Path.Combine(Root, "resource_state.json");
    public static readonly string OfficialSnapshotFile = Path.Combine(Root, "official_resource_snapshot.json");
    public static readonly string LastResourceErrorFile = Path.Combine(Root, "last_resource_error.txt");
    public static readonly string SettingsFile = Path.Combine(Root, "resource_settings.json");

    // No implicit import from older installations. Only sources explicitly
    // recorded in this installation's own preferences may be migrated.
    public static void InitializePortableResources(Action<int, int>? progress = null, Action<int, int>? cleanupProgress = null)
    {
        bool firstInitialization = !File.Exists(PortableData.MigrationMarker);
        if (Storage.ResourceSource != null)
        {
            string source = StoragePreferences.Resolve(Storage.ResourceSource, Root);
            if (!Directory.Exists(Root) && !Directory.Exists(source))
                throw new DirectoryNotFoundException("Resource source is unavailable: " + Storage.ResourceSource);
            SeedPortableDirectory(Root, source, progress);
        }
        else Directory.CreateDirectory(Root);
        if (Storage.SessionSource != null)
            SeedPortableDirectory(EmbeddedSessions, StoragePreferences.Resolve(Storage.SessionSource, EmbeddedSessions), progress);
        else Directory.CreateDirectory(EmbeddedSessions);
        PortableData.InitializeUserDirectories();
        PortableData.InitializeNativeEditor(EmbeddedSessions);
        var settled = Storage with { ResourceSource = null, SessionSource = null };
        if (firstInitialization || Storage.ResourceSource != null || Storage.SessionSource != null)
            settled.Save();
        if (firstInitialization)
            File.WriteAllText(PortableData.MigrationMarker, "1");
        if (Storage.ClearOfficialArchives)
        {
            using var current = Process.GetCurrentProcess();
            var others = Process.GetProcessesByName(current.ProcessName);
            try
            {
                if (others.Length == 1)
                {
                    var snapshot = OfficialResourceSnapshot.TryLoadCache(OfficialSnapshotFile);
                    if (snapshot != null)
                    {
                        ManagedCache.ClearOfficialZipArchives(CostumeCache, snapshot, cleanupProgress);
                        // Force a new official audit rather than relying on a stale completed state.
                        File.Delete(StateFile);
                        (settled with { ClearOfficialArchives = false }).Save();
                    }
                }
            }
            finally { foreach (var process in others) process.Dispose(); }
        }
        Ensure();
        // Convert the old many-small-files official cache in the background.
        // Resource update/import operations await this task before touching a costume.
        CostumePackStore.StartBackgroundMigration();
    }

    internal static void SeedPortableDirectory(string root, string legacyRoot, Action<int, int>? progress = null)
    {
        if (Directory.Exists(root)) return;
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToUpperInvariant())))[..24];
        using var gate = new Mutex(false, "YeGuoResources_" + key);
        try { gate.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            if (!Directory.Exists(root) && Directory.Exists(legacyRoot))
            {
                string stage = root + ".migrating";
                Directory.CreateDirectory(stage);
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
                // Directory-level parallelism avoids creating hundreds of thousands of tasks.
                CopyDirectoryFiles(legacyRoot, stage);
                var directories = Directory.EnumerateDirectories(legacyRoot, "*", options).ToArray();
                int copied = 0;
                int reported = 0;
                var reportGate = new object();
                progress?.Invoke(0, directories.Length);
                Parallel.ForEach(directories,
                    new ParallelOptions { MaxDegreeOfParallelism = 8 }, dir =>
                    {
                        CopyDirectoryFiles(dir, Path.Combine(stage, Path.GetRelativePath(legacyRoot, dir)));
                        int done = Interlocked.Increment(ref copied);
                        if (done % 128 == 0 || done == directories.Length)
                            lock (reportGate)
                                if (done > reported) { reported = done; progress?.Invoke(done, directories.Length); }
                    });
                Directory.Move(stage, root);
            }
            // With neither portable nor legacy cache, create a clean cache. DataFile
            // uses the bundled index for offline browsing only; downloads require a live official check.
            Directory.CreateDirectory(root);
        }
        finally { gate.ReleaseMutex(); }
    }

    private static void CopyDirectoryFiles(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            var info = new FileInfo(file);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            string destination = Path.Combine(target, info.Name);
            var existing = new FileInfo(destination);
            if (existing.Exists && existing.Length == info.Length &&
                existing.LastWriteTimeUtc == info.LastWriteTimeUtc) continue;
            File.Copy(file, destination, overwrite: true);
            File.SetLastWriteTimeUtc(destination, info.LastWriteTimeUtc);
        }
    }

    // A partially populated portable cache can recover a missing costume from
    // the old local cache without a network call or replacing user-edited files.
    internal static bool TryRestoreLegacyCostume(string code) =>
        false; // legacy profile is migrated once; subsequent missing resources use official checks

    internal static bool TryRestoreCostumeDirectory(string oldCache, string newCache, string code)
    {
        if (string.IsNullOrWhiteSpace(code) || Path.GetFileName(code) != code || code is "." or "..") return false;
        string source = Path.Combine(oldCache, code);
        string target = Path.Combine(newCache, code);
        string catalog = Path.Combine(target, "catalog.png");
        if (File.Exists(catalog) && new FileInfo(catalog).Length > 0) return true;
        // Do not overwrite a partially edited or imported directory.
        if (Directory.Exists(target) || !File.Exists(Path.Combine(source, "catalog.png"))) return false;
        string stage = target + ".restoring-" + Guid.NewGuid().ToString("N");
        try
        {
            if (new FileInfo(Path.Combine(source, "catalog.png")).Length == 0) return false;
            CopyDirectoryFiles(source, stage);
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string dir in Directory.EnumerateDirectories(source, "*", options))
                CopyDirectoryFiles(dir, Path.Combine(stage, Path.GetRelativePath(source, dir)));
            Directory.Move(stage, target);
            return File.Exists(catalog);
        }
        catch (IOException) { return File.Exists(catalog); }
        catch (UnauthorizedAccessException) { return false; }
        finally
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        }
    }

    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(CostumeCache);
        Directory.CreateDirectory(Imported);
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(EmbeddedSessions);
        if (Storage.AutoClean && Interlocked.Exchange(ref _embeddedSessionCleanupStarted, 1) == 0)
            _ = Task.Run(() =>
            {
                try { CleanupStaleEmbeddedSessions(EmbeddedSessions); ManagedCache.ClearTemporary(TempRoot); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            });
    }

    // Bridge sessions are GUID-named direct children containing layers.txt.
    // LibreSprite's own timestamp/PID recovery sessions deliberately do not
    // match this shape and remain under LibreSprite's native recovery policy.
    internal static int CleanupStaleEmbeddedSessions(string sessionsRoot,
        Func<int, bool>? isProcessAlive = null)
    {
        if (!Directory.Exists(sessionsRoot)) return 0;
        string root = Path.GetFullPath(sessionsRoot);
        isProcessAlive ??= IsProcessAlive;
        int removed = 0;

        foreach (string path in Directory.EnumerateDirectories(root))
        {
            try
            {
                var info = new DirectoryInfo(path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    !Guid.TryParseExact(info.Name, "N", out _) ||
                    !File.Exists(Path.Combine(info.FullName, "layers.txt")))
                    continue;

                bool hasValidProcessMarker = false;
                bool active = false;
                bool unverifiableMarker = false;
                foreach (string marker in new[] { "owner.pid", "editor.pid" })
                {
                    string markerPath = Path.Combine(info.FullName, marker);
                    if (!File.Exists(markerPath)) continue;
                    string value = File.ReadAllText(markerPath).Trim();
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
                    {
                        unverifiableMarker = true;
                        continue;
                    }
                    hasValidProcessMarker = true;
                    if (isProcessAlive(pid)) active = true;
                }

                // Either process may legitimately outlive the other: the native
                // editor can be detached while YeGuo exits, or vice versa. If a
                // marker cannot be read, preserve the directory rather than guess.
                if (active || unverifiableMarker) continue;

                // Markerless legacy folders are intentionally preserved: without
                // an owner PID we cannot prove that an older editor instance is gone.
                if (hasValidProcessMarker && TryDeleteEmbeddedSession(info.FullName, root)) removed++;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    internal static void WriteEmbeddedSessionProcess(string directory, string marker, int processId)
    {
        if (marker is not ("owner.pid" or "editor.pid") || processId <= 0 ||
            !IsEmbeddedBridgeSession(directory, EmbeddedSessions))
            return;
        File.WriteAllText(Path.Combine(directory, marker), processId.ToString(CultureInfo.InvariantCulture));
    }

    internal static bool TryDeleteEmbeddedSession(string? directory, string? sessionsRoot = null)
    {
        if (string.IsNullOrWhiteSpace(directory)) return false;
        string root = Path.GetFullPath(sessionsRoot ?? EmbeddedSessions);
        if (!IsEmbeddedBridgeSession(directory, root)) return false;
        string full = Path.GetFullPath(directory);
        if (!File.Exists(Path.Combine(full, "owner.pid")) &&
            !File.Exists(Path.Combine(full, "editor.pid")))
            return false;
        try
        {
            return ManagedCache.DeleteTree(Path.GetFullPath(directory));
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool IsEmbeddedBridgeSession(string directory, string sessionsRoot)
    {
        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessionsRoot));
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            return string.Equals(Path.GetDirectoryName(full), root, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(Path.GetFileName(full), "N", out _) &&
                Directory.Exists(full) &&
                (new DirectoryInfo(full).Attributes & FileAttributes.ReparsePoint) == 0 &&
                File.Exists(Path.Combine(full, "layers.txt"));
        }
        catch (ArgumentException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static bool IsProcessAlive(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch { return true; } // Fail closed if Windows cannot inspect the process.
    }

    public static string DataFile(string name)
    {
        Ensure();
        string updated = Path.Combine(Data, name);
        if (File.Exists(updated)) return updated;
        string original = Path.Combine(ResourceLocator.SourceRoot, "data", name);
        return File.Exists(original) ? original : Path.Combine(AppContext.BaseDirectory, "data", name);
    }

    public static string CostumeAssetUri(string code, string fileName) =>
        "ygcostume://" + code + "/" + Uri.EscapeDataString(fileName.Replace('\\', '/'));

    public static bool IsCostumeAssetUri(string path) =>
        Uri.TryCreate(path, UriKind.Absolute, out var uri) &&
        string.Equals(uri.Scheme, "ygcostume", StringComparison.OrdinalIgnoreCase);

    public static bool TryParseCostumeAssetUri(string path, out string code, out string fileName)
    {
        code = fileName = string.Empty;
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, "ygcostume", StringComparison.OrdinalIgnoreCase)) return false;
        code = uri.Host;
        fileName = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        return CostumePackStore.IsValidCode(code) && !string.IsNullOrWhiteSpace(fileName);
    }

    public static bool AssetExists(string path)
    {
        if (TryParseCostumeAssetUri(path, out var code, out var name))
        {
            if (string.Equals(name, "catalog.png", StringComparison.OrdinalIgnoreCase) &&
                CostumePackStore.HasPackedCatalog(code))
                return true;
            return CostumePackStore.ContainsEntry(code, name);
        }
        return File.Exists(path);
    }

    public static Stream OpenAssetRead(string path)
    {
        if (TryParseCostumeAssetUri(path, out var code, out var name))
            return CostumePackStore.OpenEntry(code, name) ?? throw new FileNotFoundException("找不到素材资源。", path);
        return File.OpenRead(path);
    }

    public static string? MaterializeAsset(string path)
    {
        if (TryParseCostumeAssetUri(path, out var code, out var name))
            return CostumePackStore.MaterializeFile(code, name);
        return File.Exists(path) ? path : null;
    }

    public static string MaterializeCostumeDirectory(string code) =>
        CostumePackStore.MaterializeDirectory(code);

    public static string? ResolveCostumeAsset(string code, string fileName)
    {
        string current = Path.Combine(CostumeCache, code, fileName);
        string currentFolder = Path.Combine(CostumeCache, code);
        if (Directory.Exists(currentFolder) && File.Exists(Path.Combine(currentFolder, "player_override.flag")))
            return File.Exists(current) ? current : null;
        if (Directory.Exists(currentFolder) || CostumePackStore.IsPacked(code))
            return CostumeAssetUri(code, fileName);

        string[] legacy =
        {
            Path.Combine(AppContext.BaseDirectory, "cache", "h5_costumes", code, fileName),
            Path.Combine(ResourceLocator.SourceRoot, "cache", "h5_costumes", code, fileName),
            Path.Combine(ResourceLocator.SourceRoot, "Assets", "CostumeSamples", code, fileName),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "cache", "h5_costumes", code, fileName),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "Assets", "CostumeSamples", code, fileName)
        };
        return legacy.FirstOrDefault(File.Exists);
    }

    public static string? FindCostumeFile(string code, string fileName)
    {
        string current = Path.Combine(CostumeCache, code, fileName);
        if (File.Exists(current)) return current;
        string[] legacy =
        {
            Path.Combine(AppContext.BaseDirectory, "cache", "h5_costumes", code, fileName),
            Path.Combine(ResourceLocator.SourceRoot, "cache", "h5_costumes", code, fileName),
            Path.Combine(ResourceLocator.SourceRoot, "Assets", "CostumeSamples", code, fileName),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "cache", "h5_costumes", code, fileName),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "Assets", "CostumeSamples", code, fileName)
        };
        foreach (string candidate in legacy)
            if (File.Exists(candidate)) return candidate;
        return CostumePackStore.MaterializeFile(code, fileName);
    }
}
