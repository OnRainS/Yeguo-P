#pragma warning disable SYSLIB0014
#nullable disable
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace YeGuo.UI.Prototype
{
    internal readonly record struct ResourceUpdateProgress(int Done, int Total, string Status,
        int Ready = 0, int Unavailable = 0, int Failed = 0, int NeedsWork = 0,
        int Downloaded = 0, int Updated = 0, int Repaired = 0, double Rate = 0,
        int Active = 0, int Target = 0, double Cooldown = 0, bool IsAudit = false,
        int LocalActive = 0, int LocalTarget = 0, int LocalWaiting = 0);

    internal sealed class ResourceUpdateResult
    {
        public int RemoteCount { get; set; }
        public int Downloaded { get; set; }
        public int Updated { get; set; }
        public int Skipped { get; set; }
        public int Failed { get; set; }
        public int Unavailable { get; set; }
        public int RepairedPreviews { get; set; }
        public int RepairedItems { get; set; }
        public int MissingArchives { get; set; }
        public int OutdatedArchives { get; set; }
        public int MissingPreviews { get; set; }
        public int PlayerOverrides { get; set; }
        public int NameCount { get; set; }
        public string ManifestName { get; set; }
        public string Message { get; set; }
        public bool CatalogChanged { get; set; }
    }

    internal sealed class ResourceSettings
    {
        public bool AutoCheckOnStartup { get; set; } = true;
        public bool DownloadNewResourcesAutomatically { get; set; } = true;

        public static ResourceSettings Load()
        {
            ResourcePaths.Ensure();
            return AtomicTextFile.LoadConfig(ResourcePaths.SettingsFile, () => new ResourceSettings(), allowDefaultOnCorrupt: true);
        }

        public void Save()
        {
            ResourcePaths.Ensure();
            AtomicTextFile.SaveConfig(ResourcePaths.SettingsFile, this);
        }
    }

    internal static class ResourceUpdateService
    {
        private const string SiteRoot = "https://web.picatown.com/";
        private static readonly HttpClient OfficialAssetHttp = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(90),
            // Reuse a multiplexed connection where the server supports HTTP/2.
            // HTTP/1.1 fallback and all server throttling rules remain in effect.
            DefaultRequestVersion = System.Net.HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        private const int InitialDownloadConcurrency = 8;
        private const int MaxDownloadConcurrency = 24;
        // Local ZIP/preview commits are the measured bottleneck. Use most logical
        // processors to drain the local queue while keeping network concurrency bounded.
        private static readonly int LocalProcessingCount = Math.Clamp(Environment.ProcessorCount * 4 / 5, 8, 16);
        private static readonly int BulkWorkerCount = MaxDownloadConcurrency + LocalProcessingCount;
        private static readonly AdaptiveDownloadLimiter OfficialDownloadSlots = new AdaptiveDownloadLimiter(InitialDownloadConcurrency, MaxDownloadConcurrency);
        private static readonly SemaphoreSlim LocalProcessingSlots = new SemaphoreSlim(LocalProcessingCount, LocalProcessingCount);
        private static int localProcessingActive, localProcessingWaiting;
        private static (int Active, int Waiting, int Target) LocalProcessingState =>
            (Volatile.Read(ref localProcessingActive), Volatile.Read(ref localProcessingWaiting), LocalProcessingCount);

        private sealed class LocalProcessingLease : IDisposable
        {
            private int disposed;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) != 0) return;
                Interlocked.Decrement(ref localProcessingActive);
                LocalProcessingSlots.Release();
            }
        }

        private static async Task<IDisposable> EnterLocalProcessingAsync(CancellationToken token)
        {
            Interlocked.Increment(ref localProcessingWaiting);
            try { await LocalProcessingSlots.WaitAsync(token); }
            finally { Interlocked.Decrement(ref localProcessingWaiting); }
            Interlocked.Increment(ref localProcessingActive);
            return new LocalProcessingLease();
        }
        private static readonly SemaphoreSlim[] CostumeGates = Enumerable.Range(0, 1024).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
        private static readonly object UpdateSync = new object();
        private static UpdateOperation ActiveUpdate;
        private static OfficialResourceSnapshot verifiedSnapshot;
        private static readonly Lazy<OfficialResourceSnapshot> SavedSnapshot = new(() =>
        {
            // A cache with missing local catalog files cannot verify the fallback
            // bundled index. Rebuild them the next time the server is contacted.
            if (!File.Exists(Path.Combine(ResourcePaths.Data, "h5_costume_index.json")) ||
                !File.Exists(Path.Combine(ResourcePaths.Data, "costume_render_meta.json"))) return null;
            return OfficialResourceSnapshot.TryLoadCache(ResourcePaths.OfficialSnapshotFile);
        });
        internal static OfficialResourceSnapshot LastSnapshot => Volatile.Read(ref verifiedSnapshot) ?? SavedSnapshot.Value;
        internal static OfficialResourceSnapshot VerifiedSnapshot
        {
            get
            {
                var snapshot = LastSnapshot;
                return snapshot?.IsFresh(DateTime.UtcNow) == true ? snapshot : null;
            }
        }

        private static void SaveVerifiedSnapshot(OfficialResourceSnapshot snapshot, IProgress<string> progress)
        {
            try { snapshot.SaveCache(ResourcePaths.OfficialSnapshotFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { progress?.Report("已通过官方核验，但无法保存下次启动的缓存：" + ex.Message); }
        }

        // One shared job per process. The startup check and the resource center
        // subscribe to the same progress instead of starting another full scan.
        private sealed class UpdateOperation
        {
            private readonly object sync = new object();
            private readonly List<Observer> observers = new List<Observer>();
            private string latestMessage = "正在准备资源检查…";
            private ResourceUpdateProgress? latestCounts;
            private readonly CancellationTokenSource cancellation = new CancellationTokenSource();

            public readonly bool Download;
            public readonly bool Automatic;
            public readonly bool FullAudit;
            public readonly Task<ResourceUpdateResult> Completion;
            public readonly TaskCompletionSource<OfficialResourceSnapshot> SnapshotReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public UpdateOperation(bool download, bool automatic = false, bool fullAudit = true)
            {
                Download = download;
                Automatic = automatic;
                FullAudit = fullAudit;
                Completion = Task.Run(async () =>
                {
                    try
                    {
                        return await CheckAndUpdateCoreAsync(download,
                            new InlineProgress<string>(ReportMessage), cancellation.Token,
                            new InlineProgress<ResourceUpdateProgress>(ReportCounts),
                            automatic, fullAudit, snapshot =>
                            {
                                Volatile.Write(ref verifiedSnapshot, snapshot);
                                SnapshotReady.TrySetResult(snapshot);
                            });
                    }
                    catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                    { throw new TimeoutException("检查官方资源版本超时，请稍后重试。"); }
                    finally { SnapshotReady.TrySetResult(null); }
                });
                _ = Completion.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }

            public sealed class Observer
            {
                public IProgress<string> Message;
                public IProgress<ResourceUpdateProgress> Counts;
            }

            public Observer Subscribe(IProgress<string> progress,
                IProgress<ResourceUpdateProgress> counts, bool joined)
            {
                var observer = new Observer { Message = progress, Counts = counts };
                lock (sync)
                {
                    observers.Add(observer);
                    if (joined) progress?.Report("已连接正在执行的资源检查任务，无需重复检查。");
                    progress?.Report(latestMessage);
                    if (latestCounts.HasValue) counts?.Report(latestCounts.Value);
                }
                return observer;
            }

            public void Unsubscribe(Observer observer)
            { lock (sync) observers.Remove(observer); }

            public void Cancel()
            { if (!Completion.IsCompleted) cancellation.Cancel(); }

            private void ReportMessage(string message)
            {
                lock (sync)
                {
                    latestMessage = message;
                    foreach (var observer in observers) observer.Message?.Report(message);
                }
            }

            private void ReportCounts(ResourceUpdateProgress counts)
            {
                lock (sync)
                {
                    latestCounts = counts;
                    foreach (var observer in observers) observer.Counts?.Report(counts);
                }
            }
        }

        private sealed class InlineProgress<T> : IProgress<T>
        {
            private readonly Action<T> report;
            public InlineProgress(Action<T> report) { this.report = report; }
            public void Report(T value) => report(value);
        }

        public static bool TryGetActiveUpdate(out bool download, out bool fullAudit)
        {
            lock (UpdateSync)
            {
                download = ActiveUpdate?.Download ?? false;
                fullAudit = ActiveUpdate?.FullAudit ?? false;
                return ActiveUpdate != null && !ActiveUpdate.Completion.IsCompleted;
            }
        }
        // Join the live check, including an active bulk update, but wait only
        // until the official catalog is verified, not until all downloads finish.
        private static async Task<OfficialResourceSnapshot> GetVerifiedSnapshotAsync(IProgress<string> progress, CancellationToken token)
        {
            UpdateOperation operation;
            bool joined;
            lock (UpdateSync)
            {
                joined = ActiveUpdate != null && !ActiveUpdate.Completion.IsCompleted;
                if (!joined && VerifiedSnapshot != null) return VerifiedSnapshot;
                if (!joined) ActiveUpdate = new UpdateOperation(false, automatic: true, fullAudit: false);
                operation = ActiveUpdate;
            }
            var observer = operation.Subscribe(progress, null, joined);
            try
            {
                var snapshot = await operation.SnapshotReady.Task.WaitAsync(token);
                if (snapshot != null) return snapshot;
                await operation.Completion.WaitAsync(token);
                throw new InvalidOperationException("官方资源清单未完成核验。");
            }
            finally { operation.Unsubscribe(observer); }
        }
        private static readonly Regex MainJsRegex =
            new Regex(@"Main_[0-9]+\.js", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ResourceListRegex =
            new Regex(@"resource_list_[0-9A-Za-z_\-]+\.txt",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string UserResourceDataFile(string name)
        {
            ResourcePaths.Ensure();
            return Path.Combine(ResourcePaths.Data, name);
        }

        private static (string MainJsName, string ManifestName)? ReadOfficialVersionMarker()
        {
            try
            {
                string path = UserResourceDataFile("official_resource_version.json");
                if (!File.Exists(path)) return null;
                var marker = JObject.Parse(File.ReadAllText(path));
                string main = marker.Value<string>("mainJsName");
                string manifest = marker.Value<string>("manifestName");
                if (string.IsNullOrWhiteSpace(main) || !MainJsRegex.IsMatch(main) ||
                    string.IsNullOrWhiteSpace(manifest) || !ResourceListRegex.IsMatch(manifest))
                    return null;
                return (main, manifest);
            }
            catch { return null; }
        }

        private static void SaveOfficialVersionMarker(string mainJsName, string manifestName)
        {
            string path = UserResourceDataFile("official_resource_version.json");
            string temp = path + ".updating";
            try
            {
                File.WriteAllText(temp, new JObject
                {
                    ["schema"] = 1,
                    ["mainJsName"] = mainJsName,
                    ["manifestName"] = manifestName,
                    ["checkedUtc"] = DateTime.UtcNow
                }.ToString(Formatting.None));
                File.Move(temp, path, true);
            }
            finally { try { File.Delete(temp); } catch { } }
        }

        public static async Task<(bool Success, string Message, string CatalogPath)> EnsureOfficialCostumeAsync(
            int sex, string part, int serial, CancellationToken cancellationToken, IProgress<string> progress = null, bool requireArchive = false)
        {
            await CostumePackStore.WaitForMigrationAsync(cancellationToken);
            ResourcePaths.Ensure();
            string code = CostumeCode(sex, part, serial);
            string folder = Path.Combine(ResourcePaths.CostumeCache, code);
            string catalog = ResourcePaths.CostumeAssetUri(code, "catalog.png");
            if (ResourcePaths.AssetExists(catalog) && (!requireArchive || CostumePackStore.ContainsEntry(code, "asset.zip")))
                return (true, "本地素材可直接使用。", catalog);

            OfficialResourceSnapshot snapshot;
            try
            {
                progress?.Report("正在通过官方 H5 清单核验素材…");
                snapshot = await GetVerifiedSnapshotAsync(progress, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                return (false, "暂时无法联网核验官方素材，请稍后重试。 " + ex.Message, catalog);
            }
            if (!snapshot.TryGet(code, out var record) || !record.Downloadable)
                return (false, "官方最新清单中没有该素材的有效下载地址。", catalog);

            var gate = CostumeGate(code);
            await gate.WaitAsync(cancellationToken);
            try
            {
                if (ResourcePaths.AssetExists(catalog) && (!requireArchive || CostumePackStore.ContainsEntry(code, "asset.zip")))
                return (true, "本地素材可直接使用。", catalog);
                if (!Directory.Exists(folder))
                    await Task.Run(() => ResourcePaths.TryRestoreLegacyCostume(code), cancellationToken);
                string archive = CostumePackStore.IsPacked(code) ? null : ResourcePaths.FindCostumeFile(code, "asset.zip");
                var status = OfficialResourceSnapshot.Inspect(record, folder, archive, requireArchive);
                if (status == OfficialCacheStatus.PlayerOverride)
                    return (false, "这是玩家覆盖素材，请在资源中心恢复官方版本。", catalog);
                if (status == OfficialCacheStatus.Complete && ResourcePaths.AssetExists(catalog))
                    return (true, "已从本地恢复并通过官方版本核验。", catalog);
                if (status is OfficialCacheStatus.MissingPreview or OfficialCacheStatus.Complete)
                {
                    archive ??= ResourcePaths.FindCostumeFile(code, "asset.zip");
                    var repaired = await ProcessPackageAsync(archive, code, part, folder, record.UseMask, cancellationToken);
                    if (repaired.Success && HasFile(Path.Combine(folder, "catalog.png")))
                    {
                        File.WriteAllText(Path.Combine(folder, "source_hash.txt"), record.Hash);
                        CostumePackStore.PackDirectory(code, folder, removeSource: true);
                        return (true, "已使用本地同版本 ZIP 修复预览。", catalog);
                    }
                }
                progress?.Report("官方清单已确认，等待下载队列…");
                await DownloadAndProcessAsync(record.Url, code, part, folder, record.UseMask, record.Hash, progress, cancellationToken, priority: true);
                return (true, "官方素材已恢复。", catalog);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return (false, "官方素材下载失败：" + ex.Message, catalog); }
            finally { gate.Release(); }
        }

        private static string CostumeCode(int sex, string part, int serial) =>
            (sex == 1 ? "m" : sex == 2 ? "f" : "u") + "_" + part + serial.ToString("000");

        private static bool HasFile(string path) => File.Exists(path) && new FileInfo(path).Length > 0;

        private static SemaphoreSlim CostumeGate(string code) =>
            CostumeGates[(int)((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(code) % (uint)CostumeGates.Length)];

        private static async Task<PackageProcessResult> ProcessPackageAsync(string archive, string code, string part, string folder, bool useMask, CancellationToken token)
        {
            using (await EnterLocalProcessingAsync(token))
                return await Task.Run(() => CostumePackageProcessor.ProcessOfficialZip(archive, code, part, folder, useMask), token);
        }

        private readonly record struct DownloadTimings(double AdmissionMs, double TransferMs, double QueueMs, double PreviewMs, double PackMs, int HttpMajor, CostumePackStore.PackIoTimings PackIo);
        private static async Task<DownloadTimings> DownloadAndProcessAsync(string url, string code, string part, string folder,
            bool useMask, string hash, IProgress<string> progress, CancellationToken token, bool priority = false)
        {
            string downloadRoot = Path.Combine(ResourcePaths.TempRoot, "OfficialDownloads");
            string temp = Path.Combine(downloadRoot, code + "." + Guid.NewGuid().ToString("N") + ".download");
            // Most archives are small. Bound per-worker memory and spill only large responses.
            const int memoryLimit = 2 * 1024 * 1024;
            Stream download = new MemoryStream();
            bool spilled = false;
            var clock = Stopwatch.StartNew();
            double admissionMs = 0, transferMs = 0;
            int httpMajor = 0;
            try
            {
                // Network admissions and local decoding use separate bounded queues.
                // Start the timeout only after admission, not while waiting for a slot.
                using (await OfficialDownloadSlots.EnterAsync(token, priority))
                {
                    admissionMs = clock.Elapsed.TotalMilliseconds;
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(90));
                    try
                    {
                        progress?.Report("正在连接官方资源服务器…");
                        using (var response = await OfficialAssetHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token))
                        {
                            httpMajor = response.Version.Major;
                            if ((int)response.StatusCode == 429 || (int)response.StatusCode == 503)
                            {
                                var retry = response.Headers.RetryAfter;
                                var wait = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(30);
                                OfficialDownloadSlots.ReportThrottle(wait);
                            }
                            response.EnsureSuccessStatusCode();
                            await using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
                            long total = response.Content.Headers.ContentLength ?? -1;
                            long received = 0, lastReport = 0;
                            byte[] buffer = new byte[128 * 1024];
                            int read;
                            while (true)
                            {
                                try { read = await input.ReadAsync(buffer.AsMemory(), deadline.Token); }
                                catch (IOException ex) { throw new HttpRequestException("Interrupted response stream", ex); }
                                if (read == 0) break;
                                received += read;
                                if (received > 128L * 1024 * 1024) throw new InvalidDataException("ZIP 超过 128 MiB 限制");
                                if (!spilled && received > memoryLimit)
                                {
                                    Directory.CreateDirectory(downloadRoot);
                                    var spill = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 128 * 1024, true);
                                    spilled = true;
                                    try
                                    {
                                        download.Position = 0;
                                        await download.CopyToAsync(spill, deadline.Token);
                                    }
                                    catch { spill.Dispose(); throw; }
                                    download.Dispose();
                                    download = spill;
                                }
                                await download.WriteAsync(buffer.AsMemory(0, read), deadline.Token);
                                if (received - lastReport >= 512 * 1024 || received == total)
                                {
                                    progress?.Report($"正在下载：{received / 1024d / 1024d:0.0} MiB" +
                                        (total > 0 ? $" ({received * 100d / total:0}%)" : ""));
                                    lastReport = received;
                                }
                            }
                            if (total >= 0 && received != total) throw new HttpRequestException("Incomplete response body");
                            await download.FlushAsync(deadline.Token);
                        }
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        var timeout = new TimeoutException("官方资源下载超过 90 秒");
                        OfficialDownloadSlots.ReportFailure(timeout);
                        throw timeout;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TimeoutException or InvalidDataException)
                    {
                        OfficialDownloadSlots.ReportFailure(ex);
                        throw;
                    }
                }
                transferMs = clock.Elapsed.TotalMilliseconds - admissionMs;
                token.ThrowIfCancellationRequested();
                download.Position = 0;
                if (!string.IsNullOrEmpty(hash) && hash.Length == 32 &&
                    !string.Equals(Convert.ToHexString(System.Security.Cryptography.MD5.HashData(download)), hash, StringComparison.OrdinalIgnoreCase))
                {
                    var integrityError = new ResourceIntegrityException("下载 ZIP 与官方清单 MD5 不一致");
                    OfficialDownloadSlots.ReportFailure(integrityError);
                    throw integrityError;
                }
                OfficialDownloadSlots.ReportSuccess();
                progress?.Report("下载完成，正在解包并生成预览…");
                var previews = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                var queueClock = Stopwatch.StartNew();
                double queueMs, previewMs, packMs;
                CostumePackStore.PackIoTimings packIo;
                using (await EnterLocalProcessingAsync(token))
                {
                    queueMs = queueClock.Elapsed.TotalMilliseconds;
                    var previewClock = Stopwatch.StartNew();
                    download.Position = 0;
                    var processed = await Task.Run(() => CostumePackageProcessor.GeneratePackedPreviews(download, code, part, folder, useMask, previews), token);
                    if (!processed.Success || !previews.ContainsKey("catalog.png"))
                        throw new InvalidDataException(processed.Message);
                    previewMs = previewClock.Elapsed.TotalMilliseconds;
                    token.ThrowIfCancellationRequested();
                    var packClock = Stopwatch.StartNew();
                    packIo = await Task.Run(() => CostumePackStore.CommitGeneratedPack(code, download, hash, previews), token);
                    packMs = packClock.Elapsed.TotalMilliseconds;
                }
                progress?.Report("本地缓存写入完成。");
                return new DownloadTimings(admissionMs, transferMs, queueMs, previewMs, packMs, httpMajor, packIo);
            }
            finally
            {
                try { download.Dispose(); }
                finally { if (spilled) { try { File.Delete(temp); } catch { } } }
            }
        }

        public static async Task<ResourceUpdateResult> CheckAndUpdateAsync(
            bool downloadResources, IProgress<string> progress, CancellationToken cancellationToken,
            IProgress<ResourceUpdateProgress> counts = null, bool observeOnly = false,
            bool automatic = false, bool fullAudit = true)
        {
            await CostumePackStore.WaitForMigrationAsync(cancellationToken);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                UpdateOperation operation;
                bool joined;
                lock (UpdateSync)
                {
                    joined = ActiveUpdate != null && !ActiveUpdate.Completion.IsCompleted;
                    if (!joined)
                    {
                        if (observeOnly) return null;
                        ActiveUpdate = new UpdateOperation(downloadResources, automatic, fullAudit);
                    }
                    operation = ActiveUpdate;
                }

                // A running check-only job cannot satisfy a new full repair request.
                // Observe its progress first, then start the repair when it finishes.
                bool needsRepair = !observeOnly &&
                    ((downloadResources && !operation.Download) || (fullAudit && !operation.FullAudit));
                var observer = operation.Subscribe(progress, counts, joined);
                try
                {
                    if (needsRepair)
                    {
                        progress?.Report("当前正在检查版本，完成后将继续补齐素材…");
                        await operation.Completion.WaitAsync(cancellationToken);
                    }
                    else
                    {
                        using var registration = cancellationToken.Register(operation.Cancel);
                        var result = await operation.Completion;
                        return result;
                    }
                }
                finally { operation.Unsubscribe(observer); }
            }
        }

        private static async Task<ResourceUpdateResult> CheckAndUpdateCoreAsync(
            bool downloadResources, IProgress<string> progress, CancellationToken cancellationToken,
            IProgress<ResourceUpdateProgress> counts,
            bool automatic, bool fullAudit, Action<OfficialResourceSnapshot> publishSnapshot)
        {
            ResourcePaths.Ensure();
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            using (var http = new HttpClient())
            {
                http.Timeout = TimeSpan.FromSeconds(30);
                progress?.Report("正在检查皮卡堂 H5 当前版本…");
                string html = await http.GetStringAsync(SiteRoot, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                var mainMatch = MainJsRegex.Match(html);
                if (!mainMatch.Success)
                    throw new InvalidOperationException("官网入口中没有找到 Main_*.js");

                string mainName = mainMatch.Value;
                progress?.Report("当前入口：" + mainName);
                var previousSnapshot = LastSnapshot;
                var versionMarker = ReadOfficialVersionMarker();
                string manifestName;
                if (versionMarker.HasValue &&
                    string.Equals(versionMarker.Value.MainJsName, mainName, StringComparison.Ordinal))
                {
                    manifestName = versionMarker.Value.ManifestName;
                    progress?.Report("官网脚本版本未变化，复用本地版本映射；跳过下载 Main.js。");
                }
                else
                {
                    progress?.Report("官网脚本版本发生变化，正在获取资源版本号…");
                    string mainJs = await http.GetStringAsync(SiteRoot + mainName, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    var listMatch = ResourceListRegex.Match(mainJs);
                    if (!listMatch.Success)
                        throw new InvalidOperationException("Main.js 中没有找到 resource_list");
                    manifestName = listMatch.Value;
                    SaveOfficialVersionMarker(mainName, manifestName);
                }

                bool sameManifest = previousSnapshot != null &&
                    string.Equals(manifestName, previousSnapshot.ManifestName, StringComparison.Ordinal);
                if (automatic && sameManifest &&
                    ResourceStartupChecker.CanReuseFullAudit(previousSnapshot, downloadResources,
                        ResourcePaths.StateFile, DateTime.UtcNow))
                {
                    var refreshed = previousSnapshot.Revalidated(DateTime.UtcNow);
                    SaveVerifiedSnapshot(refreshed, progress);
                    publishSnapshot(refreshed);
                    const string message = "官方资源版本未变化，复用近期完整核验结果。";
                    progress?.Report(message);
                    return new ResourceUpdateResult
                    {
                        ManifestName = manifestName,
                        RemoteCount = refreshed.Count,
                        Message = message
                    };
                }

                if (sameManifest && !fullAudit)
                {
                    var refreshed = previousSnapshot.Revalidated(DateTime.UtcNow);
                    SaveVerifiedSnapshot(refreshed, progress);
                    publishSnapshot(refreshed);
                    const string message = "官方资源版本未变化；本次只完成版本确认，没有扫描本地素材。";
                    progress?.Report(message);
                    return new ResourceUpdateResult
                    {
                        ManifestName = manifestName,
                        RemoteCount = refreshed.Count,
                        Message = message
                    };
                }

                OfficialResourceSnapshot snapshot;
                ResourceUpdateResult result;
                if (sameManifest)
                {
                    snapshot = previousSnapshot.Revalidated(DateTime.UtcNow);
                    result = new ResourceUpdateResult
                    {
                        RemoteCount = snapshot.Count,
                        ManifestName = manifestName
                    };
                    SaveVerifiedSnapshot(snapshot, progress);
                    publishSnapshot(snapshot);
                    progress?.Report("资源版本未变化，复用已核验的官方目录；开始执行本次要求的本地检查。");
                }
                else
                {
                    progress?.Report("正在下载官方资源清单…");
                    string manifestText = await http.GetStringAsync(
                        SiteRoot + "release/res/" + manifestName, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();

                    var manifest = ParseManifest(manifestText);
                    var logicalByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string key in manifest.Keys)
                        if (key.StartsWith("actorCostume/", StringComparison.OrdinalIgnoreCase) &&
                            key.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            logicalByCode.TryAdd(Path.GetFileNameWithoutExtension(key), key);

                    progress?.Report($"资源清单已读取：{logicalByCode.Count} 个服装 ZIP，正在获取服装配置…");
                    if (!manifest.TryGetValue("config/costumeConfig.json", out string costumeHash))
                        throw new InvalidOperationException("资源清单中没有 costumeConfig.json");

                    string costumeUrl = SiteRoot + "release/res/config/" +
                        costumeHash + "_costumeConfig.json";
                    var configTask = LoadCostumeConfigAsync(http, costumeHash, cancellationToken);
                    var namesTask = LoadNamesAsync(http, manifest, cancellationToken);
                    await Task.WhenAll(configTask, namesTask);
                    cancellationToken.ThrowIfCancellationRequested();
                    var costumes = JArray.Parse(await configTask);
                    Dictionary<string, string> names = await namesTask;
                    progress?.Report("官方名称同步：" + names.Count + " 条（propConfig 优先，保留已有名称）");
                    var renderMeta = new JObject();
                    var indexItems = new JArray();
                    int missingUrl = 0;

                    foreach (var token in costumes.OfType<JObject>())
                    {
                        string part = (string)token["part"];
                        int serial = token.Value<int?>("serial") ?? 0;
                        int sex = token.Value<int?>("sex") ?? 0;
                        int type = token.Value<int?>("type") ?? 0;
                        if (string.IsNullOrEmpty(part) || serial <= 0) continue;

                        string prefix = sex == 1 ? "m" : sex == 2 ? "f" : "u";
                        string code = prefix + "_" + part + serial.ToString("000");
                        cancellationToken.ThrowIfCancellationRequested();
                        string logical = logicalByCode.TryGetValue(code, out var foundLogical) ? foundLogical : null;
                        string hash = logical != null ? manifest[logical] : null;
                        string url = null;
                        if (logical != null && hash != null)
                        {
                            int slash = logical.LastIndexOf('/');
                            string folder = slash >= 0 ? logical.Substring(0, slash + 1) : "";
                            string file = slash >= 0 ? logical.Substring(slash + 1) : logical;
                            url = SiteRoot + "release/res/" + folder + hash + "_" + file;
                        }
                        else missingUrl++;

                        indexItems.Add(new JObject
                        {
                            ["type"] = type,
                            ["part"] = part,
                            ["sex"] = sex,
                            ["serial"] = serial,
                            ["logical"] = logical ?? "",
                            ["url"] = url ?? ""
                        });

                        renderMeta[code] = new JObject
                        {
                            ["type"] = type,
                            ["coverHead"] = token.Value<bool?>("coverHead") ?? false,
                            ["useMask"] = token.Value<bool?>("useMask") ?? false,
                            ["motionName"] = (string)token["motionName"] ?? "",
                            ["displaytemplate"] = token.Value<bool?>("displaytemplate") ?? false
                        };
                    }

                    result = new ResourceUpdateResult
                    {
                        RemoteCount = indexItems.Count,
                        NameCount = names.Count,
                        ManifestName = manifestName
                    };

                    snapshot = OfficialResourceSnapshot.FromLiveManifest(manifestName, indexItems, renderMeta, manifest);
                    if (!snapshot.Records.Any(x => x.Downloadable))
                        throw new InvalidDataException("官方资源清单未解析出有效服装下载地址，保留原缓存。");

                    progress?.Report($"已建立 {indexItems.Count} 条官方目录记录，正在保存索引…");
                    SaveDataFiles(indexItems, renderMeta, names, manifestName, costumeUrl, missingUrl);
                    SaveVerifiedSnapshot(snapshot, progress);
                    publishSnapshot(snapshot);
                    result.CatalogChanged = true;
                }

                var allResources = snapshot.Records.ToArray();
                var resources = allResources;
                JObject previousAuditState = null;
                bool incrementalAudit = false;
                if (automatic && !sameManifest && previousSnapshot != null &&
                    TryGetAppendOnlyResourceDelta(previousSnapshot, snapshot, downloadResources,
                        ResourcePaths.StateFile, DateTime.UtcNow, out previousAuditState, out var addedResources))
                {
                    incrementalAudit = true;
                    resources = addedResources;
                    progress?.Report($"官方目录仅追加了 {resources.Length} 件新素材；沿用上次完整审计结果，只核验新增项目。");
                }

                if (!fullAudit)
                {
                    result.Message = result.CatalogChanged
                        ? $"官方版本已更新，目录同步完成：{resources.Length:N0} 件素材。未扫描或修改本地缓存。"
                        : $"官方版本已确认：{resources.Length:N0} 件素材。本次没有扫描或修改本地缓存。";
                    progress?.Report(result.Message);
                    return result;
                }

                result.RepairedPreviews = await RepairCachedAnimationPreviewsAsync(snapshot, progress, cancellationToken);

                if (!downloadResources)
                {
                    progress?.Report(incrementalAudit
                        ? $"根据官方清单核对新增的 {resources.Length} 件素材…"
                        : $"根据官方清单核对 {resources.Length} 件独立素材的本地 ZIP、版本和预览…");
                    int done = 0, complete = 0, missing = 0, outdated = 0, preview = 0,
                        unavailable = 0, overrides = 0, failed = 0;
                    Parallel.ForEach(resources,
                        new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = cancellationToken },
                        record =>
                        {
                            var gate = CostumeGate(record.Code);
                            gate.Wait(cancellationToken);
                            try
                            {
                                var status = OfficialResourceSnapshot.Inspect(record,
                                    Path.Combine(ResourcePaths.CostumeCache, record.Code),
                                    record.Downloadable && !CostumePackStore.IsPacked(record.Code) ? ResourcePaths.FindCostumeFile(record.Code, "asset.zip") : null);
                                switch (status)
                                {
                                    case OfficialCacheStatus.Complete: Interlocked.Increment(ref complete); break;
                                    case OfficialCacheStatus.MissingArchive: Interlocked.Increment(ref missing); break;
                                    case OfficialCacheStatus.OutdatedArchive: Interlocked.Increment(ref outdated); break;
                                    case OfficialCacheStatus.MissingPreview: Interlocked.Increment(ref preview); break;
                                    case OfficialCacheStatus.NoOnlineResource: Interlocked.Increment(ref unavailable); break;
                                    case OfficialCacheStatus.PlayerOverride: Interlocked.Increment(ref overrides); break;
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                Interlocked.Increment(ref failed);
                            }
                            finally
                            {
                                gate.Release();
                                int checkedCount = Interlocked.Increment(ref done);
                                if (checkedCount == resources.Length || checkedCount % 256 == 0)
                                    counts?.Report(new ResourceUpdateProgress(checkedCount, resources.Length, "完整审计",
                                        complete + overrides, unavailable, failed, missing + outdated + preview, IsAudit: true));
                            }
                        });

                    if (incrementalAudit)
                    {
                        complete += previousAuditState.Value<int?>("complete") ?? 0;
                        missing += previousAuditState.Value<int?>("missing") ?? 0;
                        outdated += previousAuditState.Value<int?>("outdated") ?? 0;
                        preview += previousAuditState.Value<int?>("preview") ?? 0;
                        unavailable += previousAuditState.Value<int?>("unavailable") ?? 0;
                        overrides += previousAuditState.Value<int?>("overrides") ?? 0;
                        failed += previousAuditState.Value<int?>("failed") ?? 0;
                    }

                    result.Skipped = complete;
                    result.MissingArchives = missing;
                    result.OutdatedArchives = outdated;
                    result.MissingPreviews = preview;
                    result.Unavailable = unavailable;
                    result.PlayerOverrides = overrides;
                    result.Failed = failed;
                    result.Message = incrementalAudit
                        ? $"增量审计完成：新增核验 {resources.Length} 件；全库完整 {complete} · 缺少 ZIP {missing} · 版本不同 {outdated} · 缺预览 {preview} · 无官方地址 {unavailable} · 玩家覆盖 {overrides} · 检查失败 {failed}。"
                        : $"官方检查完成：完整 {complete} · 缺少 ZIP {missing} · 版本不同 {outdated} · 缺预览 {preview} · 无官方地址 {unavailable} · 玩家覆盖 {overrides} · 检查失败 {failed}。尚未下载资源。";
                    AtomicTextFile.Write(ResourcePaths.StateFile, JsonConvert.SerializeObject(new
                    {
                        manifest = manifestName,
                        checkedAt = DateTime.UtcNow,
                        remoteCount = result.RemoteCount,
                        uniqueCostumes = allResources.Length,
                        complete,
                        missing,
                        outdated,
                        preview,
                        unavailable,
                        overrides,
                        failed,
                        checkOnly = true,
                        fullAudit = true
                    }, Formatting.Indented));
                    return result;
                }

                DateTime lastCountReport = DateTime.MinValue;
                int completed = 0, newCount = 0, updatedCount = 0, skippedCount = 0,
                    unavailableCount = 0, failedCount = 0, repairedCount = 0;
                var reportLock = new object();
                var failures = new ConcurrentDictionary<string, (OfficialCostumeRecord Item, ResourceFailure Failure, int Attempts)>(StringComparer.OrdinalIgnoreCase);
                int recovered = 0, retryAttempts = 0, lastTimingReport = 0;
                var downloadClock = Stopwatch.StartNew();
                var recentDownloadCompletions = new Queue<(double Seconds, DownloadTimings Timings, double PackMs)>();
                progress?.Report($"开始补齐：共 {resources.Length} 件；遇限流自动降速，已有缓存跳过。");
                counts?.Report(new ResourceUpdateProgress(0, resources.Length, "补齐资源"));
                async ValueTask ProcessItem(OfficialCostumeRecord item, CancellationToken token, int round)
                {
                    bool succeeded = false, downloadedThisItem = false;
                    DownloadTimings timings = default;
                    double packMs = 0;
                    string part = item.Part;
                    string code = item.Code;
                    string url = item.Url;
                    string hash = item.Hash;
                    string folder = Path.Combine(ResourcePaths.CostumeCache, code);
                    string hashFile = Path.Combine(folder, "source_hash.txt");
                    var gate = CostumeGate(code);
                    await gate.WaitAsync(token);
                    try
                    {
                        if (item.Downloadable && !Directory.Exists(folder))
                            ResourcePaths.TryRestoreLegacyCostume(code);
                        bool wasPacked = CostumePackStore.IsPacked(code);
                        string existingAsset = item.Downloadable && !wasPacked
                            ? ResourcePaths.FindCostumeFile(code, "asset.zip") : null;
                        var status = OfficialResourceSnapshot.Inspect(item, folder, existingAsset);
                        if (status is OfficialCacheStatus.Complete or OfficialCacheStatus.PlayerOverride)
                        {
                            Interlocked.Increment(ref skippedCount);
                            succeeded = true;
                            return;
                        }
                        if (status == OfficialCacheStatus.NoOnlineResource)
                        {
                            Interlocked.Increment(ref unavailableCount);
                            succeeded = true;
                            return;
                        }

                        if (status == OfficialCacheStatus.MissingPreview)
                        {
                            existingAsset ??= ResourcePaths.FindCostumeFile(code, "asset.zip");
                            var repaired = await ProcessPackageAsync(existingAsset, code, part, folder, item.UseMask, token);
                            if (repaired.Success && HasFile(Path.Combine(folder, "catalog.png")))
                            {
                                File.WriteAllText(hashFile, hash);
                                CostumePackStore.PackDirectory(code, folder, removeSource: true);
                                Interlocked.Increment(ref repairedCount);
                                succeeded = true;
                                return;
                            }
                        }

                        if (Volatile.Read(ref completed) < 5)
                            progress?.Report("正在下载 " + code + "…");
                        timings = await DownloadAndProcessAsync(url, code, part, folder, item.UseMask, hash, null, token);
                        packMs = timings.PackMs;
                        if (existingAsset == null && !wasPacked) Interlocked.Increment(ref newCount);
                        else Interlocked.Increment(ref updatedCount);
                        downloadedThisItem = true;
                        succeeded = true;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        var failure = ResourceRetryPolicy.Classify(ex);
                        if (failures.TryAdd(code, (item, failure, 1 + round)))
                            Interlocked.Increment(ref failedCount);
                        else
                            failures[code] = (item, failure, 1 + round);
                        int failedCountNow = Volatile.Read(ref failedCount);
                        if (failedCountNow <= 10 || failedCountNow % 100 == 0)
                            progress?.Report($"下载/修复失败：{code} · {failure.Kind} {failure.HttpStatus}");
                    }
                    finally
                    {
                        if (succeeded && failures.TryRemove(code, out _))
                        {
                            Interlocked.Decrement(ref failedCount);
                            Interlocked.Increment(ref recovered);
                        }
                        gate.Release();
                        if (round > 0)
                        {
                            int attempted = Interlocked.Increment(ref retryAttempts);
                            if (attempted % 10 == 0)
                                counts?.Report(new ResourceUpdateProgress(resources.Length, resources.Length, $"正在重试第 {round} 轮",
                                    skippedCount + newCount + updatedCount + repairedCount, unavailableCount, failedCount,
                                    Downloaded: newCount, Updated: updatedCount, Repaired: repairedCount));
                        }
                        else lock (reportLock)
                        {
                            int done = ++completed;
                            double seconds = downloadClock.Elapsed.TotalSeconds;
                            if (downloadedThisItem) recentDownloadCompletions.Enqueue((seconds, timings, packMs));
                            while (recentDownloadCompletions.Count > 0 && recentDownloadCompletions.Peek().Seconds <= seconds - 10.0)
                                recentDownloadCompletions.Dequeue();
                            if (done == 1 || done == resources.Length ||
                                DateTime.UtcNow - lastCountReport >= TimeSpan.FromMilliseconds(250))
                            {
                                lastCountReport = DateTime.UtcNow;
                                double rate = recentDownloadCompletions.Count / Math.Max(1.0, Math.Min(10.0, seconds));
                                var state = OfficialDownloadSlots.State;
                                var local = LocalProcessingState;
                                counts?.Report(new ResourceUpdateProgress(done, resources.Length, "补齐资源",
                                    skippedCount + newCount + updatedCount + repairedCount, unavailableCount, failedCount,
                                    Downloaded: newCount, Updated: updatedCount, Repaired: repairedCount,
                                    Rate: rate, Active: state.Active, Target: state.Target, Cooldown: state.CooldownSeconds,
                                    LocalActive: local.Active, LocalTarget: local.Target, LocalWaiting: local.Waiting));
                                if (done == 1 || done == resources.Length || done / 100 != lastTimingReport / 100)
                                {
                                    lastTimingReport = done;
                                    if (recentDownloadCompletions.Count > 0)
                                    {
                                        string timing = $"[{DateTime.UtcNow:O}] {done}/{resources.Length} rate={rate:F1}/s network={state.Active}/{state.Target} local={local.Active}/{local.Target} local_wait={local.Waiting} cooldown={state.CooldownSeconds:F1}s http2={recentDownloadCompletions.Count(x => x.Timings.HttpMajor == 2)}/{recentDownloadCompletions.Count} avg_ms admission={recentDownloadCompletions.Average(x => x.Timings.AdmissionMs):F0} transfer={recentDownloadCompletions.Average(x => x.Timings.TransferMs):F0} queue={recentDownloadCompletions.Average(x => x.Timings.QueueMs):F0} preview={recentDownloadCompletions.Average(x => x.Timings.PreviewMs):F0} pack={recentDownloadCompletions.Average(x => x.PackMs):F0} pack_sched={recentDownloadCompletions.Average(x => Math.Max(0, x.PackMs - x.Timings.PackIo.TotalMs)):F0} pack_assemble={recentDownloadCompletions.Average(x => x.Timings.PackIo.AssembleMs):F0} pack_write={recentDownloadCompletions.Average(x => x.Timings.PackIo.WriteMs):F0} pack_rename={recentDownloadCompletions.Average(x => x.Timings.PackIo.RenameMs):F0} pack_cleanup={recentDownloadCompletions.Average(x => x.Timings.PackIo.CleanupMs):F0}";
                                        try { File.AppendAllText(Path.Combine(ResourcePaths.Logs, "resource-throughput.log"), timing + Environment.NewLine); }
                                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                                    }
                                }
                            }
                        }
                    }
                }

                await Parallel.ForEachAsync(resources,
                    new ParallelOptions { MaxDegreeOfParallelism = BulkWorkerCount, CancellationToken = cancellationToken },
                    (item, token) => ProcessItem(item, token, 0));
                for (int round = 1; round <= ResourceRetryPolicy.MaxRetryRounds; round++)
                {
                    var pending = failures.Values.Where(x => x.Failure.Retryable).Select(x => x.Item).ToArray();
                    if (pending.Length == 0) break;
                    var delay = ResourceRetryPolicy.DelayForRound(round);
                    string message = $"第 {round} 轮有限重试：{pending.Length} 件临时失败，等待约 {delay.TotalSeconds:0} 秒后低并发补齐。";

                    progress?.Report(message);
                    counts?.Report(new ResourceUpdateProgress(resources.Length, resources.Length, $"等待第 {round} 轮重试",
                        skippedCount + newCount + updatedCount + repairedCount, unavailableCount, failedCount,
                        Downloaded: newCount, Updated: updatedCount, Repaired: repairedCount));
                    await Task.Delay(delay, cancellationToken);
                    await Parallel.ForEachAsync(pending,
                        new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellationToken },
                        (item, token) => ProcessItem(item, token, round));
                }

                // Save only sanitized reason codes; no URLs, exception text or local paths.
                try
                {
                    string path = Path.Combine(ResourcePaths.Root, "resource_failures.json");
                    string temp = path + ".tmp";
                    try
                    {
                        File.WriteAllText(temp, JsonConvert.SerializeObject(new
                        {
                            manifest = manifestName, checkedAt = DateTime.UtcNow,
                            retryAttempts, recovered,
                            failures = failures.Values.OrderBy(x => x.Item.Code).Select(x => new
                            {
                                code = x.Item.Code, reason = x.Failure.Kind,
                                httpStatus = x.Failure.HttpStatus, retryable = x.Failure.Retryable, attempts = x.Attempts
                            }).ToArray()
                        }, Formatting.Indented));
                        File.Move(temp, path, true);
                    }
                    finally { try { File.Delete(temp); } catch { } }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    progress?.Report("未能保存本地失败摘要。");
                }

                result.Downloaded = newCount;
                result.Updated = updatedCount;
                result.Skipped = skippedCount;
                result.Unavailable = unavailableCount;
                result.Failed = failedCount;
                result.RepairedItems = repairedCount;
                result.RepairedPreviews += repairedCount;
                result.Message = "更新完成：新增 " + result.Downloaded + "，更新 " +
                    result.Updated + "，已有/玩家覆盖 " + result.Skipped + "，无在线资源 " +
                    result.Unavailable + "，修复旧预览 " + result.RepairedPreviews +
                    "，同步名称 " + result.NameCount + " 条，重试恢复 " + recovered + "，失败 " + result.Failed + "。";
                if (incrementalAudit)
                {
                    int deltaComplete = 0, deltaMissing = 0, deltaOutdated = 0, deltaPreview = 0,
                        deltaUnavailable = 0, deltaOverrides = 0, deltaFailed = 0;
                    Parallel.ForEach(resources,
                        new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = cancellationToken },
                        record =>
                        {
                            var gate = CostumeGate(record.Code);
                            gate.Wait(cancellationToken);
                            try
                            {
                                var status = OfficialResourceSnapshot.Inspect(record,
                                    Path.Combine(ResourcePaths.CostumeCache, record.Code),
                                    record.Downloadable && !CostumePackStore.IsPacked(record.Code) ? ResourcePaths.FindCostumeFile(record.Code, "asset.zip") : null);
                                switch (status)
                                {
                                    case OfficialCacheStatus.Complete: Interlocked.Increment(ref deltaComplete); break;
                                    case OfficialCacheStatus.MissingArchive: Interlocked.Increment(ref deltaMissing); break;
                                    case OfficialCacheStatus.OutdatedArchive: Interlocked.Increment(ref deltaOutdated); break;
                                    case OfficialCacheStatus.MissingPreview: Interlocked.Increment(ref deltaPreview); break;
                                    case OfficialCacheStatus.NoOnlineResource: Interlocked.Increment(ref deltaUnavailable); break;
                                    case OfficialCacheStatus.PlayerOverride: Interlocked.Increment(ref deltaOverrides); break;
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                Interlocked.Increment(ref deltaFailed);
                            }
                            finally { gate.Release(); }
                        });

                    int complete = (previousAuditState.Value<int?>("complete") ?? 0) + deltaComplete;
                    int missing = (previousAuditState.Value<int?>("missing") ?? 0) + deltaMissing;
                    int outdated = (previousAuditState.Value<int?>("outdated") ?? 0) + deltaOutdated;
                    int preview = (previousAuditState.Value<int?>("preview") ?? 0) + deltaPreview;
                    int unavailable = (previousAuditState.Value<int?>("unavailable") ?? 0) + deltaUnavailable;
                    int overrides = (previousAuditState.Value<int?>("overrides") ?? 0) + deltaOverrides;
                    int failed = (previousAuditState.Value<int?>("failed") ?? 0) + deltaFailed + failedCount;
                    if (missing + outdated + preview > 0) failed = Math.Max(1, failed);
                    AtomicTextFile.Write(ResourcePaths.StateFile, JsonConvert.SerializeObject(new
                    {
                        manifest = manifestName,
                        checkedAt = DateTime.UtcNow,
                        remoteCount = result.RemoteCount,
                        uniqueCostumes = allResources.Length,
                        complete,
                        missing,
                        outdated,
                        preview,
                        unavailable,
                        overrides,
                        failed,
                        checkOnly = false,
                        fullAudit = true,
                        downloaded = result.Downloaded,
                        updated = result.Updated,
                        retryAttempts, recovered
                    }, Formatting.Indented));
                }
                else
                {
                    AtomicTextFile.Write(ResourcePaths.StateFile, JsonConvert.SerializeObject(new
                    {
                        manifest = manifestName,
                        checkedAt = DateTime.UtcNow,
                        remoteCount = result.RemoteCount,
                        uniqueCostumes = allResources.Length,
                        checkOnly = false,
                        fullAudit = true,
                        complete = skippedCount + newCount + updatedCount + repairedCount,
                        missing = 0,
                        outdated = 0,
                        preview = 0,
                        unavailable = unavailableCount,
                        overrides = 0,
                        downloaded = result.Downloaded,
                        updated = result.Updated,
                        failed = result.Failed,
                        retryAttempts, recovered
                    }, Formatting.Indented));
                }
                return result;
            }
        }

        private static bool TryGetAppendOnlyResourceDelta(
            OfficialResourceSnapshot previous, OfficialResourceSnapshot current, bool downloadResources,
            string statePath, DateTime utcNow, out JObject previousState, out OfficialCostumeRecord[] added)
        {
            previousState = null;
            added = Array.Empty<OfficialCostumeRecord>();
            try
            {
                var state = JObject.Parse(File.ReadAllText(statePath));
                var checkedAt = state.Value<DateTime?>("checkedAt")?.ToUniversalTime();
                bool checkOnly = state.Value<bool?>("checkOnly") ?? true;
                if (state.Value<string>("manifest") != previous.ManifestName ||
                    state.Value<int?>("uniqueCostumes") != previous.Count ||
                    state.Value<int?>("failed") != 0 || state.Value<bool?>("fullAudit") == false ||
                    !checkedAt.HasValue || checkedAt.Value > utcNow ||
                    utcNow - checkedAt.Value >= ResourceStartupChecker.FullAuditInterval)
                    return false;

                int classified = (state.Value<int?>("complete") ?? 0) +
                    (state.Value<int?>("missing") ?? 0) +
                    (state.Value<int?>("outdated") ?? 0) +
                    (state.Value<int?>("preview") ?? 0) +
                    (state.Value<int?>("unavailable") ?? 0) +
                    (state.Value<int?>("overrides") ?? 0);
                if (classified != previous.Count) return false;

                if (downloadResources && checkOnly &&
                    ((state.Value<int?>("missing") ?? 1) > 0 ||
                     (state.Value<int?>("outdated") ?? 1) > 0 ||
                     (state.Value<int?>("preview") ?? 1) > 0))
                    return false;

                var oldByCode = previous.Records.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
                var addedList = new List<OfficialCostumeRecord>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in current.Records)
                {
                    if (!oldByCode.TryGetValue(item.Code, out var old))
                    {
                        addedList.Add(item);
                        continue;
                    }
                    seen.Add(item.Code);
                    if (!string.Equals(old.Part, item.Part, StringComparison.Ordinal) ||
                        !string.Equals(old.Hash, item.Hash, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(old.Url, item.Url, StringComparison.Ordinal) ||
                        old.UseMask != item.UseMask || old.Downloadable != item.Downloadable)
                        return false;
                }
                if (seen.Count != oldByCode.Count) return false;

                previousState = state;
                added = addedList.ToArray();
                return true;
            }
            catch { return false; }
        }

        private static readonly SemaphoreSlim PreviewMigrationGate = new(1);
        internal static async Task<int> RepairCachedAnimationPreviewsAsync(OfficialResourceSnapshot snapshot,
            IProgress<string> progress, CancellationToken token)
        {
            if (snapshot == null) return 0;
            string marker = UserResourceDataFile("official_preview_migration_v3.ok");
            if (File.Exists(marker)) return 0;
            await PreviewMigrationGate.WaitAsync(token);
            try
            {
                if (File.Exists(marker)) return 0;
                return await Task.Run(() =>
                {
                    int repaired = RepairIncrementalPreviews(snapshot.Records, progress, token, out bool complete);
                    if (complete) File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
                    return repaired;
                }, token);
            }
            finally { PreviewMigrationGate.Release(); }
        }

        // One-time migration for previously downloaded official resources produced by
        // the v1 processor. Only touch writable incremental cache: never rewrite the
        // 14k archival/development assets or a player's explicit override.
        internal static int RepairIncrementalPreviews(
            IEnumerable<OfficialCostumeRecord> records, IProgress<string> progress,
            CancellationToken token, out bool complete)
        {
            ResourcePaths.Ensure();
            int repaired = 0;
            complete = true;
            JObject renderMetadata = null;
            try { renderMetadata = JObject.Parse(File.ReadAllText(UserResourceDataFile("costume_render_meta.json"))); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            foreach (var record in records)
            {
                token.ThrowIfCancellationRequested();
                string code = record.Code;
                string folder = Path.Combine(ResourcePaths.CostumeCache, code);
                if (!Directory.Exists(folder)) continue;
                var gate = CostumeGate(code);
                gate.Wait(token);
                try
                {
                    if (File.Exists(Path.Combine(folder, "player_override.flag"))) continue;
                    string zip = Path.Combine(folder, "asset.zip");
                    if (!File.Exists(zip)) continue;
                    try { if (!CostumePackageProcessor.NeedsAnimationPreviewRepair(zip, folder, code, (string)renderMetadata?[code]?["motionName"])) continue; }
                    catch (Exception ex) when (ex is IOException or Newtonsoft.Json.JsonException or UnauthorizedAccessException)
                    {
                        complete = false;
                        progress?.Report("预览检查失败：" + code + " " + ex.Message);
                        continue;
                    }
                    var processed = CostumePackageProcessor.ProcessOfficialZip(
                        zip, code, record.Part, folder, record.UseMask);
                    if (processed.Success && HasFile(Path.Combine(folder, "catalog.png")))
                    {
                        repaired++;
                        if (repaired == 1 || repaired % 25 == 0)
                            progress?.Report("修复旧版换装预览：" + repaired);
                    }
                    else
                    {
                        complete = false;
                        progress?.Report("预览修复失败：" + code + " " + processed.Message);
                    }
                }
                finally { gate.Release(); }
            }
            return repaired;
        }

        private static string ComputeMd5(string path)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(md5.ComputeHash(stream))
                    .Replace("-", "").ToLowerInvariant();
            }
        }

        private static Dictionary<string, string> ParseManifest(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in text.Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries))
            {
                int comma = raw.IndexOf(',');
                if (comma <= 0) continue;
                string key = raw.Substring(0, comma).Trim();
                string value = raw.Substring(comma + 1).Trim();
                if (key.Length > 0 && value.Length > 0) result[key] = value;
            }
            return result;
        }

        // The live H5 client's PropConfig is the authoritative item display-name table.
        // The manifest supplies the latest hashed URLs. itemConfig is a fallback only,
        // never a reason to clear names preserved from a previous successful update.
        internal static async Task<Dictionary<string, string>> LoadNamesAsync(
            HttpClient http, Dictionary<string, string> manifest, CancellationToken cancellationToken = default)
        {
            string cachePath = UserResourceDataFile("official_name_cache.json");
            JObject cache;
            try { cache = File.Exists(cachePath) ? JObject.Parse(File.ReadAllText(cachePath)) : new JObject(); }
            catch { cache = new JObject(); }

            var propNames = cache["propNames"]?.ToObject<Dictionary<string, string>>() ??
                new Dictionary<string, string>(StringComparer.Ordinal);
            var itemNames = cache["itemNames"]?.ToObject<Dictionary<string, string>>() ??
                new Dictionary<string, string>(StringComparer.Ordinal);
            bool changed = false;

            foreach (string logical in new[] { "config/propConfig.json", "config/itemConfig.json" })
            {
                if (!manifest.TryGetValue(logical, out string hash) || string.IsNullOrWhiteSpace(hash))
                    continue;

                bool isProp = logical == "config/propConfig.json";
                string savedHash = cache.Value<string>(isProp ? "propHash" : "itemHash");
                var savedNames = isProp ? propNames : itemNames;
                bool hasCachedSource = cache[isProp ? "propNames" : "itemNames"] is JObject;
                if (string.Equals(savedHash, hash, StringComparison.OrdinalIgnoreCase) && hasCachedSource)
                {
                    if (isProp && propNames.Count > 1000) break;
                    continue;
                }

                try
                {
                    string json = await http.GetStringAsync(SiteRoot +
                        "release/res/config/" + hash + "_" + Path.GetFileName(logical), cancellationToken);
                    var data = JArray.Parse(json.TrimStart('\uFEFF'));
                    var parsed = ParseOfficialNames(data);
                    if (isProp)
                    {
                        propNames = parsed;
                        cache["propHash"] = hash;
                        cache["propNames"] = JObject.FromObject(propNames);
                    }
                    else
                    {
                        itemNames = parsed;
                        cache["itemHash"] = hash;
                        cache["itemNames"] = JObject.FromObject(itemNames);
                    }
                    changed = true;
                    if (isProp && propNames.Count > 1000) break;
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                    (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException))
                {
                    // Keep the last successful source cache and retry this hash next time.
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (changed)
            {
                cache["schema"] = 1;
                string temp = cachePath + ".updating";
                try
                {
                    File.WriteAllText(temp, cache.ToString(Formatting.None));
                    File.Move(temp, cachePath, true);
                }
                finally { try { File.Delete(temp); } catch { } }
            }

            var names = new Dictionary<string, string>(itemNames, StringComparer.Ordinal);
            foreach (var entry in propNames) names[entry.Key] = entry.Value;
            return names;
        }

        private static async Task<string> LoadCostumeConfigAsync(
            HttpClient http, string hash, CancellationToken cancellationToken)
        {
            string configPath = UserResourceDataFile("official_costume_config.json");
            string hashPath = UserResourceDataFile("official_costume_config_hash.txt");
            try
            {
                if (File.Exists(configPath) && File.Exists(hashPath) &&
                    string.Equals(File.ReadAllText(hashPath).Trim(), hash, StringComparison.OrdinalIgnoreCase))
                {
                    string cached = File.ReadAllText(configPath);
                    JArray.Parse(cached.TrimStart('\uFEFF'));
                    return cached;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }

            string json = await http.GetStringAsync(SiteRoot + "release/res/config/" +
                hash + "_costumeConfig.json", cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            JArray.Parse(json.TrimStart('\uFEFF'));

            string tempConfig = configPath + ".updating";
            string tempHash = hashPath + ".updating";
            try
            {
                File.WriteAllText(tempConfig, json);
                File.WriteAllText(tempHash, hash);
                File.Move(tempConfig, configPath, true);
                File.Move(tempHash, hashPath, true);
            }
            finally
            {
                try { File.Delete(tempConfig); } catch { }
                try { File.Delete(tempHash); } catch { }
            }
            return json;
        }

        internal static Dictionary<string, string> ParseOfficialNames(JArray data)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var x in data.OfType<JObject>())
            {
                int id = x.Value<int?>("type") ?? x.Value<int?>("Type") ??
                         x.Value<int?>("Id") ?? x.Value<int?>("id") ?? 0;
                string name = ((string)x["name"] ?? (string)x["Name"] ?? "").Trim();
                if (id > 0 && name.Length is > 0 and <= 80 &&
                    !name.Contains('\uFFFD'))
                    names[id.ToString()] = name;
            }
            return names;
        }
        private static void SaveDataFiles(JArray items, JObject meta,
            Dictionary<string, string> names, string manifestName,
            string source, int missingUrl)
        {
            ResourcePaths.Ensure();
            // Preserve player-only catalog entries when refreshing the online index.
            string previous = ResourcePaths.DataFile("h5_costume_index.json");
            if (File.Exists(previous))
            {
                try
                {
                    var oldItems = (JArray)JObject.Parse(File.ReadAllText(previous))["items"];
                    var liveTypes = new HashSet<int>(items.OfType<JObject>()
                        .Select(x => x.Value<int?>("type") ?? 0));
                    if (oldItems != null)
                        foreach (var record in oldItems.OfType<JObject>())
                        {
                            int type = record.Value<int?>("type") ?? 0;
                            if (((string)record["logical"] ?? "").StartsWith("player:",
                                    StringComparison.OrdinalIgnoreCase) && !liveTypes.Contains(type))
                            {
                                items.Add(record.DeepClone());
                                liveTypes.Add(type);
                            }
                        }
                }
                catch { }
            }
            // Names live in the index itself, and survive future official refreshes.
            var persistedNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string nameFile in new[] {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "costume_names.json"),
                ResourcePaths.DataFile("costume_names.json") })
            {
                try
                {
                    if (!File.Exists(nameFile)) continue;
                    foreach (var pair in JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(nameFile)))
                        if (!string.IsNullOrWhiteSpace(pair.Value)) persistedNames[pair.Key] = pair.Value;
                }
                catch { }
            }
            try
            {
                if (File.Exists(previous))
                    foreach (var record in ((JArray)JObject.Parse(File.ReadAllText(previous))["items"]).OfType<JObject>())
                    {
                        string name = (string)record["name"];
                        if (!string.IsNullOrWhiteSpace(name))
                            persistedNames[(record.Value<int?>("type") ?? 0).ToString()] = name;
                    }
            }
            catch { }
            foreach (var pair in names)
                if (!string.IsNullOrWhiteSpace(pair.Value)) persistedNames[pair.Key] = pair.Value;
            foreach (var record in items.OfType<JObject>())
            {
                string id = (record.Value<int?>("type") ?? 0).ToString();
                string name;
                if (string.IsNullOrWhiteSpace((string)record["name"]) &&
                    persistedNames.TryGetValue(id, out name))
                    record["name"] = name;
            }
            var index = new JObject
            {
                ["source"] = source,
                ["manifest"] = manifestName,
                ["count"] = items.Count,
                ["missingUrls"] = missingUrl,
                ["items"] = items
            };
            string indexTarget = Path.Combine(ResourcePaths.Data, "h5_costume_index.json");
            string indexTemp = indexTarget + ".updating";
            File.WriteAllText(indexTemp, index.ToString(Formatting.Indented));
            File.Move(indexTemp, indexTarget, true);
            AtomicTextFile.Write(Path.Combine(ResourcePaths.Data, "costume_render_meta.json"),
                meta.ToString(Formatting.Indented));
            if (names.Count > 0)
                AtomicTextFile.Write(Path.Combine(ResourcePaths.Data, "costume_names.json"),
                    JsonConvert.SerializeObject(names, Formatting.Indented));
        }
    }
}
