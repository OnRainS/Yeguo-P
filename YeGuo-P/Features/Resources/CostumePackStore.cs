using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

// One official costume becomes one container. Player overrides stay as editable folders.
internal static class CostumePackStore
{
    private static readonly object Gate = new();
    private static Task _migrationTask = Task.CompletedTask;
    private static readonly Regex SafeCode = new(
        @"^[mfu]_(cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)[0-9]{3,}$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static string PackRoot => Path.Combine(ResourcePaths.Root, "CostumePacks");
    internal static string MaterializedRoot => Path.Combine(ManagedCache.TemporaryDirectory, "CostumeFiles");

    internal static bool IsValidCode(string? code) =>
        !string.IsNullOrWhiteSpace(code) && SafeCode.IsMatch(code);

    internal static string PackPath(string code) =>
        Path.Combine(PackRoot, code.ToLowerInvariant() + ".ygc");

    internal static bool IsPacked(string code) =>
        IsValidCode(code) && File.Exists(PackPath(code));

    internal static string[] GetPackedCodes()
    {
        if (!Directory.Exists(PackRoot)) return Array.Empty<string>();
        return Directory.EnumerateFiles(PackRoot, "*.ygc", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName).Where(x => x != null)
            .Select(x => Path.GetFileNameWithoutExtension(x!))
            .Where(IsValidCode).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static bool ContainsEntry(string code, string relativePath)
    {
        if (!IsValidCode(code) || !IsSafeEntryName(relativePath)) return false;
        string loose = LoosePath(code, relativePath);
        if (File.Exists(loose)) return true;
        string looseDirectory = Path.Combine(ResourcePaths.CostumeCache, code);
        if (File.Exists(Path.Combine(looseDirectory, "player_override.flag"))) return false;
        string pack = PackPath(code);
        if (!File.Exists(pack)) return false;
        try { using var archive = ZipFile.OpenRead(pack); return archive.GetEntry(relativePath.Replace('\\', '/')) != null; }
        catch (IOException) { return false; }
        catch (InvalidDataException) { return false; }
    }

    internal static Stream? OpenEntry(string code, string relativePath)
    {
        if (!IsValidCode(code) || !IsSafeEntryName(relativePath)) return null;
        string loose = LoosePath(code, relativePath);
        if (File.Exists(loose))
        {
            try { return new FileStream(loose, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (FileNotFoundException) { }
        }
        string looseDirectory = Path.Combine(ResourcePaths.CostumeCache, code);
        if (File.Exists(Path.Combine(looseDirectory, "player_override.flag"))) return null;
        string pack = PackPath(code);
        if (!File.Exists(pack)) return null;
        try
        {
            var archive = ZipFile.OpenRead(pack);
            var entry = archive.GetEntry(relativePath.Replace('\\', '/'));
            if (entry == null) { archive.Dispose(); return null; }
            return new ArchiveOwnedStream(entry.Open(), archive);
        }
        catch (IOException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    internal static string? MaterializeFile(string code, string relativePath)
    {
        if (!IsValidCode(code) || !IsSafeEntryName(relativePath)) return null;
        string loose = LoosePath(code, relativePath);
        if (File.Exists(loose)) return loose;
        string root = CacheRoot(code);
        string destination = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(destination)) return destination;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var input = OpenEntry(code, relativePath);
            if (input == null) return null;
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                input.CopyTo(output);
            if (new FileInfo(temp).Length == 0) return null;
            File.Move(temp, destination, true);
            return destination;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        finally { try { File.Delete(temp); } catch { } }
    }

    internal static string MaterializeDirectory(string code)
    {
        if (!IsValidCode(code)) throw new InvalidDataException("无效的素材编号。");
        string loose = Path.Combine(ResourcePaths.CostumeCache, code);
        string pack = PackPath(code);
        bool playerOverride = File.Exists(Path.Combine(loose, "player_override.flag"));
        if (Directory.Exists(loose) && (playerOverride || !File.Exists(pack))) return loose;
        if (!File.Exists(pack)) throw new DirectoryNotFoundException("找不到素材资源包：" + code);
        string destination = CacheRoot(code);
        if (File.Exists(Path.Combine(destination, ".pack-materialized"))) return destination;
        string stage = destination + ".extracting-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(stage);
            using (var archive = ZipFile.OpenRead(pack))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    if (!IsSafeEntryName(entry.FullName)) throw new InvalidDataException("资源包包含非法路径。");
                    string output = Path.GetFullPath(Path.Combine(stage, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    string root = Path.GetFullPath(stage) + Path.DirectorySeparatorChar;
                    if (!output.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("资源包路径越界。");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    entry.ExtractToFile(output, true);
                }
            }
            File.WriteAllText(Path.Combine(stage, ".pack-materialized"), "1");
            if (Directory.Exists(destination)) Directory.Delete(destination, true);
            Directory.Move(stage, destination);
            return destination;
        }
        finally { try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { } }
    }

    internal static bool PackDirectory(string code, string sourceDirectory, bool removeSource)
    {
        if (!IsValidCode(code) || !Directory.Exists(sourceDirectory) ||
            File.Exists(Path.Combine(sourceDirectory, "player_override.flag"))) return false;
        var files = Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories)
            .Where(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0).ToArray();
        if (files.Length == 0 || !files.Any(path => Path.GetFileName(path).Equals("catalog.png", StringComparison.OrdinalIgnoreCase))) return false;
        lock (Gate)
        {
            Directory.CreateDirectory(PackRoot);
            string target = PackPath(code), temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
                {
                    foreach (string file in files)
                    {
                        string relative = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
                        if (!IsSafeEntryName(relative)) continue;
                        var level = Path.GetExtension(file).ToLowerInvariant() is ".png" or ".zip"
                            ? CompressionLevel.NoCompression : CompressionLevel.Fastest;
                        archive.CreateEntryFromFile(file, relative, level);
                    }
                }
                if (!ValidatePack(temp, files, sourceDirectory)) return false;
                File.Move(temp, target, true);
                string materialized = Path.Combine(MaterializedRoot, code.ToLowerInvariant());
                try { if (Directory.Exists(materialized)) Directory.Delete(materialized, true); } catch { }
                if (removeSource) Directory.Delete(sourceDirectory, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
            finally { try { File.Delete(temp); } catch { } }
        }
    }

    internal static void StartBackgroundMigration()
    {
        lock (Gate)
        {
            if (!_migrationTask.IsCompleted) return;
            _migrationTask = Task.Run(() =>
            {
                try { MigrateLegacyCache(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    try { File.WriteAllText(Path.Combine(ResourcePaths.Logs, "costume-pack-migration.log"), ex.ToString()); } catch { }
                }
            });
        }
    }

    internal static Task WaitForMigrationAsync(CancellationToken token = default)
    {
        Task task;
        lock (Gate) task = _migrationTask;
        return task.WaitAsync(token);
    }

    internal static int MigrateLegacyCache(Action<int, int, string>? progress = null)
    {
        string root = ResourcePaths.CostumeCache;
        if (!Directory.Exists(root)) return 0;
        string marker = Path.Combine(ResourcePaths.Data, "costume_pack_migration_v1.ok");
        if (File.Exists(marker)) return 0;
        var directories = Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly).ToArray();
        int packed = 0, done = 0;
        var newlyPacked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string directory in directories)
        {
            string code = Path.GetFileName(directory);
            if (IsValidCode(code) && !File.Exists(Path.Combine(directory, "player_override.flag")))
                if (PackDirectory(code, directory, removeSource: false))
                {
                    packed++;
                    newlyPacked.Add(code);
                }
            done++;
            if (done == 1 || done % 64 == 0 || done == directories.Length)
                progress?.Invoke(done, directories.Length, code);
        }
        // Commit every eligible pack before deleting any legacy directory. A catalog
        // enumeration racing this migration can then always recover from the pack set.
        foreach (string directory in directories)
        {
            string code = Path.GetFileName(directory);
            if (!newlyPacked.Contains(code) || File.Exists(Path.Combine(directory, "player_override.flag")))
                continue;
            try { Directory.Delete(directory, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        bool remaining = Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly)
            .Any(directory => IsValidCode(Path.GetFileName(directory)) &&
                !File.Exists(Path.Combine(directory, "player_override.flag")));
        if (!remaining)
        {
            Directory.CreateDirectory(ResourcePaths.Data);
            AtomicTextFile.Write(marker, DateTime.UtcNow.ToString("O"));
        }
        return packed;
    }

    internal static bool RemoveEntry(string code, string relativePath)
    {
        if (!IsValidCode(code) || !IsSafeEntryName(relativePath)) return false;
        string pack = PackPath(code);
        if (!File.Exists(pack)) return false;
        lock (Gate)
        {
            string temp = pack + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var source = ZipFile.OpenRead(pack))
                using (var target = ZipFile.Open(temp, ZipArchiveMode.Create))
                {
                    foreach (var entry in source.Entries)
                    {
                        if (string.Equals(entry.FullName, relativePath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
                        var created = target.CreateEntry(entry.FullName, CompressionLevel.NoCompression);
                        using var input = entry.Open();
                        using var output = created.Open();
                        input.CopyTo(output);
                    }
                }
                File.Move(temp, pack, true);
                string cachedRoot = Path.Combine(MaterializedRoot, code.ToLowerInvariant());
                try { if (Directory.Exists(cachedRoot)) Directory.Delete(cachedRoot, true); } catch { }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
            finally { try { File.Delete(temp); } catch { } }
        }
    }

    private static string CacheRoot(string code)
    {
        string pack = PackPath(code);
        string version = File.Exists(pack)
            ? File.GetLastWriteTimeUtc(pack).Ticks.ToString("x16")
            : "loose";
        return Path.Combine(MaterializedRoot, code.ToLowerInvariant(), version);
    }

    private static string LoosePath(string code, string relativePath) =>
        Path.Combine(ResourcePaths.CostumeCache, code, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static bool ValidatePack(string packPath, string[] files, string sourceRoot)
    {
        using var archive = ZipFile.OpenRead(packPath);
        var entries = archive.Entries.ToDictionary(x => x.FullName, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(sourceRoot, file).Replace('\\', '/');
            if (!entries.TryGetValue(relative, out var entry) || entry.Length != new FileInfo(file).Length) return false;
        }
        return entries.ContainsKey("catalog.png");
    }

    private static bool IsSafeEntryName(string name) =>
        !string.IsNullOrWhiteSpace(name) && !name.StartsWith("/", StringComparison.Ordinal) &&
        !name.Contains(':') && !name.Contains('\\') &&
        name.Split('/').All(part => part.Length > 0 && part != "." && part != "..");

    private sealed class ArchiveOwnedStream : Stream
    {
        private readonly Stream _inner;
        private readonly ZipArchive _archive;
        internal ArchiveOwnedStream(Stream inner, ZipArchive archive) { _inner = inner; _archive = archive; }
        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { _inner.Dispose(); _archive.Dispose(); }
            base.Dispose(disposing);
        }
    }
}