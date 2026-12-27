using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Threading;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Velopack;
using Velopack.Sources;
using Velopack.Logging;

namespace YeGuo.UI.Prototype;

// Velopack owns downloading, verification, delta reconstruction and installation.
internal static class SoftwareUpdateService
{
    internal enum Phase { Idle, Checking, Downloading, Ready, Current, Failed, Unmanaged }
    internal sealed record State(DateTimeOffset Attempt = default, DateTimeOffset Success = default,
        string? Latest = null, string? Error = null, Phase Stage = Phase.Idle, int Progress = 0);
    private static readonly object Gate = new();
    private static State? current;
    private static Task<State>? inFlight;
    private static bool startupStarted, restartRequested;
    private static string StatePath => Path.Combine(PortableData.Settings, "software-update-v2.json");
    private static string? Metadata(string key) => typeof(SoftwareUpdateService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == key)?.Value;
    internal static string Version => typeof(SoftwareUpdateService).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.2.0";
    internal static string Repository => Metadata("SoftwareUpdateRepository") ?? "OnRainS/Yeguo-P";
    private static readonly Lazy<UpdateManager> Manager = new(CreateManager);
    internal static event Action<State>? Changed;
    private static UpdateManager CreateManager()
    {
        string feed = Metadata("SoftwareUpdateFeed") ?? ("https://raw.githubusercontent.com/" + Repository + "/main/");
        if (Path.IsPathFullyQualified(feed))
            return new UpdateManager(new SimpleFileSource(new DirectoryInfo(feed)));
        return new UpdateManager(new DirectReleaseSource(feed, Repository));
    }

    // Static JSON feed plus exact versioned asset URLs (no GitHub REST token).
    internal sealed class DirectReleaseSource(string feed, string repository) : SimpleWebSource(feed)
    {
        public override async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger,
            string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
        {
            var result = await base.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease);
            foreach (var asset in result.Assets)
            {
                _ = AssetUrl(repository, asset);
                if (asset.Size <= 0 || !Regex.IsMatch(asset.SHA256 ?? "", "^[0-9a-fA-F]{64}$"))
                    throw new InvalidDataException("更新索引缺少有效 SHA-256 或文件大小。");
            }
            return result;
        }
        internal static string AssetUrl(string repo, VelopackAsset asset)
        {
            if (!Regex.IsMatch(repo, "^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$") ||
                asset.PackageId != "YeGuoP" || !Regex.IsMatch(asset.FileName ?? "", "^[A-Za-z0-9_.-]+[.]nupkg$"))
                throw new InvalidDataException("更新包名称或仓库不合法。");
            return "https://github.com/" + repo + "/releases/download/v" +
                Uri.EscapeDataString(asset.Version.ToString()) + "/" + Uri.EscapeDataString(asset.FileName!);
        }
        public override Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry,
            string localFile, Action<int> progress, CancellationToken cancelToken = default) =>
            Downloader.DownloadFile(AssetUrl(repository, releaseEntry), localFile, progress,
                null, Timeout, cancelToken);
    }

    private static State Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) ?? new();
            return s with { Stage = s.Stage is Phase.Failed or Phase.Current ? s.Stage : Phase.Idle, Progress = 0 };
        }
        catch { return new(); }
    }
    private static bool Installed => Manager.Value.IsInstalled;
    private static VelopackAsset? Pending => Installed ? Manager.Value.UpdatePendingRestart : null;
    internal static State Read()
    {
        lock (Gate)
        {
            var state = current ??= Load();
            if (!Installed) return state with { Stage = Phase.Unmanaged, Latest = null, Error = null };
            if (inFlight is not { IsCompleted: false } && Pending is { } pending)
                return state with { Stage = Phase.Ready, Latest = pending.Version.ToString(), Progress = 100, Error = null };
            if (state.Stage == Phase.Ready && inFlight is not { IsCompleted: false })
                return state with { Stage = Phase.Idle, Latest = null, Progress = 0 };
            return state;
        }
    }
    private static void Publish(State state, bool save = false)
    {
        lock (Gate)
        {
            current = state;
            if (save)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                    string temp = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try { File.WriteAllText(temp, JsonSerializer.Serialize(state)); File.Move(temp, StatePath, true); }
                    finally { try { File.Delete(temp); } catch {} }
                }
                catch (Exception ex) { CrashLog.Write("Software update state", ex); }
            }
        }
        Changed?.Invoke(state);
    }
    // Match Velopack when moving between release candidates and the final release.
    internal static bool IsNewer(string latest, string installed) =>
        SemanticVersion.TryParse(latest, out var found) &&
        SemanticVersion.TryParse(installed, out var running) && found.CompareTo(running) > 0;
    internal static bool IsAvailable(State state) =>
        state.Latest is { } latest && IsNewer(latest, Version);
    internal static bool IsPrepared(State state) => state.Stage == Phase.Ready && IsAvailable(state);

    internal static Task<State> UpdateAsync(bool manual)
    {
        lock (Gate)
        {
            if (inFlight is { IsCompleted: false }) return inFlight;
            var state = Read();
            if (!Installed || IsPrepared(state)) return Task.FromResult(state);
            if (!manual && startupStarted)
                return Task.FromResult(state);
            if (!manual) startupStarted = true;
            return inFlight = Task.Run(() => RunAsync(state));
        }
    }
    private static async Task<State> RunAsync(State state)
    {
        state = state with { Attempt = DateTimeOffset.UtcNow, Stage = Phase.Checking, Error = null };
        Publish(state, true);
        try
        {
            var manager = Manager.Value;
            var update = await manager.CheckForUpdatesAsync();
            if (update == null)
                state = state with { Success = DateTimeOffset.UtcNow, Latest = null, Stage = Phase.Current };
            else
            {
                state = state with { Latest = update.TargetFullRelease.Version.ToString(), Stage = Phase.Downloading, Progress = 0 };
                Publish(state);
                var downloading = state;
                await manager.DownloadUpdatesAsync(update, percent => Publish(downloading with { Progress = Math.Clamp(percent, 0, 100) }));
                var pending = manager.UpdatePendingRestart ?? throw new InvalidDataException("更新包未准备完成。");
                state = state with { Stage = Phase.Ready, Progress = 100, Success = DateTimeOffset.UtcNow, Latest = pending.Version.ToString() };
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Software update", ex);
            state = state with { Stage = Phase.Failed, Error = FriendlyError(ex) };
        }
        Publish(state, true);
        return state;
    }
    private static string FriendlyError(Exception ex)
    {
        var cause = ex.GetBaseException();
        if (cause is System.Net.Http.HttpRequestException http &&
            http.StatusCode == System.Net.HttpStatusCode.NotFound)
            return "更新服务暂不可用，请稍后重试。";
        if (cause is System.Net.Http.HttpRequestException || cause is TimeoutException ||
            cause is OperationCanceledException)
            return "连接更新服务失败，请检查网络后重试。";
        return "更新未完成，已保留当前版本。请稍后重试。";
    }
    internal static void RequestRestart() => restartRequested = true;
    internal static void CancelRestartRequest() => restartRequested = false;

    // Only called when the UI lifetime has already returned after safe document cleanup.
    internal static void ApplyAfterExit()
    {
        try
        {
            if (Pending is not { } pending || OtherOwnedProcessExists()) return;
            Manager.Value.WaitExitThenApplyUpdates(pending, silent: false, restart: restartRequested);
        }
        catch (Exception ex) { CrashLog.Write("Software update apply", ex); }
    }
    internal static bool OtherOwnedProcessExists()
    {
        string content = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)) + Path.DirectorySeparatorChar;
        foreach (string name in new[] { "YeGuo.P", "YeGuo.Light", "libresprite" })
            foreach (var proc in Process.GetProcessesByName(name))
                using (proc)
                {
                    if (proc.Id == Environment.ProcessId) continue;
                    try
                    {
                        var path = proc.MainModule?.FileName;
                        if (path == null || Path.GetFullPath(path).StartsWith(content, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { return true; }
                }
        return false;
    }
}
