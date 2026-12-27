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
    private static readonly object MigrationGate = new();
    // Serialize writes for the same costume, not for the entire library.
    private static readonly object[] PackGates = Enumerable.Range(0, 1024).Select(_ => new object()).ToArray();
    private static object PackGate(string code) =>
        PackGates[(int)((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(code) % (uint)PackGates.Length)];
    private static Task _migrationTask = Task.CompletedTask;
    private static readonly Regex SafeCode = new(
        @"^[mfu]_(cset|hair|clot|pant|coat|hats|bear|glas|mask|wing|ying)[0-9]{3,}$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static string PackRoot => Path.Combine(ResourcePaths.Root, "CostumePacks");
    internal static string MaterializedRoot => Path.Combine(ManagedCache.TemporaryDirectory, "CostumeFiles");

    internal static bool IsValidCode(string? code) =>
        !string.IsNullOrWhiteSpace(code) && SafeCode.IsMatch(code);

    internal static string PackPath(string code) =>
        Path.Combine(PackRoot, code.ToLowerInvariant() + ".ygc");

    internal static bool IsPacked(string code) =>
        IsValidCode(code) && File.Exists(PackPath(code));

    // Every committed .ygc pack is validated to contain catalog.png. Avoid
    // opening thousands of ZIPs just to classify catalog rows during startup.
    // A player override disables this fast path so the loose override remains authoritative.
    internal static bool HasPackedCatalog(string code) =>
        IsValidCode(code) &&
        File.Exists(PackPath(code)) &&
        !File.Exists(Path.Combine(ResourcePaths.CostumeCache, code, "player_override.flag"));

    internal static string[] PreviewLayers(string code)
    {
        if (!IsValidCode(code)) return Array.Empty<string>();
        using var archive = ZipFile.OpenRead(PackPath(code));
        return archive.Entries.Where(e => e.Name == e.FullName && IsSafeEntryName(e.Name) &&
                e.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Select(e => ResourcePaths.CostumeAssetUri(code, e.Name)).ToArray();
    }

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
        if (!IsValidCode(code)) return false;
        lock (PackGate(code))
        {
            if (!Directory.Exists(sourceDirectory) ||
                File.Exists(Path.Combine(sourceDirectory, "player_override.flag"))) return false;
            var files = Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories)
                .Where(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0).ToArray();
            if (files.Length == 0 || !files.Any(path => Path.GetFileName(path).Equals("catalog.png", StringComparison.OrdinalIgnoreCase))) return false;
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

    // New official downloads never write individual preview files. The
    // encoded PNGs are committed directly to the same validated YGC format.
    internal static void CommitGeneratedPack(string code, string sourceZip, string hash,
        IReadOnlyDictionary<string, byte[]> previews)
    {
        using var input = File.OpenRead(sourceZip);
        CommitGeneratedPack(code, input, hash, previews);
    }

    internal readonly record struct PackIoTimings(double AssembleMs, double WriteMs, double RenameMs, double CleanupMs, double TotalMs);

    internal static PackIoTimings CommitGeneratedPack(string code, Stream sourceZip, string hash,
        IReadOnlyDictionary<string, byte[]> previews)
    {
        if (!IsValidCode(code) || !previews.TryGetValue("catalog.png", out var catalog) || catalog.Length == 0 ||
            previews.Keys.Any(name => !IsSafeEntryName(name) ||
                name.Equals("asset.zip", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("source_hash.txt", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Invalid generated costume entries");
        var total = System.Diagnostics.Stopwatch.StartNew();
        lock (PackGate(code))
        {
            string loose = Path.Combine(ResourcePaths.CostumeCache, code);
            if (File.Exists(Path.Combine(loose, "player_override.flag")))
                throw new IOException("Player override must not be replaced");
            Directory.CreateDirectory(PackRoot);
            string target = PackPath(code), temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool committed = false;
            try
            {
                var phase = System.Diagnostics.Stopwatch.StartNew();
                double assembleMs;
                var stamp = System.Text.Encoding.UTF8.GetBytes(hash ?? "");
                long zipLength = sourceZip.Length;
                sourceZip.Position = 0;
                long estimatedSize = zipLength + previews.Sum(item => (long)item.Value.Length) + stamp.Length + (previews.Count + 2L) * 256;
                // Assemble small containers in RAM; larger ones retain the bounded disk path.
                bool inMemory = estimatedSize <= 4 * 1024 * 1024;
                using (Stream stream = inMemory ? new MemoryStream((int)estimatedSize) :
                    new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 128 * 1024))
                {
                    using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        foreach (var item in previews)
                        {
                            using var entry = archive.CreateEntry(item.Key, CompressionLevel.NoCompression).Open();
                            entry.Write(item.Value);
                        }
                        using (var entry = archive.CreateEntry("source_hash.txt", CompressionLevel.NoCompression).Open())
                            entry.Write(stamp);
                        using (var entry = archive.CreateEntry("asset.zip", CompressionLevel.NoCompression).Open())
                            sourceZip.CopyTo(entry);
                    }
                    stream.Position = 0;
                    using var verified = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
                    if (verified.Entries.Count != previews.Count + 2 ||
                        verified.GetEntry("asset.zip")?.Length != zipLength ||
                        verified.GetEntry("source_hash.txt")?.Length != stamp.Length ||
                        previews.Any(item => verified.GetEntry(item.Key)?.Length != item.Value.Length))
                        throw new InvalidDataException("Generated costume pack validation failed");
                    assembleMs = phase.Elapsed.TotalMilliseconds;
                    phase.Restart();
                    if (stream is MemoryStream memory)
                    {
                        using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        output.Write(memory.GetBuffer().AsSpan(0, (int)memory.Length));
                    }
                }
                double writeMs = phase.Elapsed.TotalMilliseconds;
                phase.Restart();
                if (File.Exists(Path.Combine(loose, "player_override.flag")))
                    throw new IOException("Player override must not be replaced");
                File.Move(temp, target, true);
                committed = true;
                double renameMs = phase.Elapsed.TotalMilliseconds;
                phase.Restart();
                string materialized = Path.Combine(MaterializedRoot, code.ToLowerInvariant());
                try { if (Directory.Exists(materialized)) Directory.Delete(materialized, true); } catch { }
                if (Directory.Exists(loose) && !File.Exists(Path.Combine(loose, "player_override.flag")))
                    Directory.Delete(loose, true);
                return new PackIoTimings(assembleMs, writeMs, renameMs, phase.Elapsed.TotalMilliseconds, total.Elapsed.TotalMilliseconds);
            }
            finally { if (!committed) { try { File.Delete(temp); } catch { } } }
        }
    }

    internal static void StartBackgroundMigration()
    {
        lock (MigrationGate)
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
        lock (MigrationGate) task = _migrationTask;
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

    internal static bool RemoveEntry(string code, string relativePath, string? prunedHash = null)
    {
        if (!IsValidCode(code) || !IsSafeEntryName(relativePath)) return false;
        string pack = PackPath(code);
        if (!File.Exists(pack)) return false;
        lock (PackGate(code))
        {
            string temp = pack + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var source = ZipFile.OpenRead(pack))
                using (var target = ZipFile.Open(temp, ZipArchiveMode.Create))
                {
                    if (prunedHash != null)
                    {
                        var zip = source.GetEntry("asset.zip");
                        if (zip == null || source.GetEntry("catalog.png") is not { Length: > 0 }) return false;
                        using var input = zip.Open();
                        if (!string.Equals(Convert.ToHexString(System.Security.Cryptography.MD5.HashData(input)),
                            prunedHash, StringComparison.OrdinalIgnoreCase)) return false;
                    }
                    foreach (var entry in source.Entries)
                    {
                        if (string.Equals(entry.FullName, relativePath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
                        if (prunedHash != null && entry.FullName == OfficialResourceSnapshot.PrunedArchiveMarker) continue;
                        var created = target.CreateEntry(entry.FullName, CompressionLevel.NoCompression);
                        using var input = entry.Open();
                        using var output = created.Open();
                        input.CopyTo(output);
                    }
                    if (prunedHash != null)
                    {
                        using var writer = new StreamWriter(target.CreateEntry(OfficialResourceSnapshot.PrunedArchiveMarker).Open());
                        writer.Write(prunedHash);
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