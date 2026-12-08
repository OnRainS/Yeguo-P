using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

namespace YeGuo.UI.Prototype;

internal static class SoftwareUpdateService
{
    internal sealed record State(
        DateTimeOffset Attempt = default,
        DateTimeOffset Success = default,
        string? Latest = null,
        string? Error = null,
        string? ReleaseUrl = null,
        string? DownloadUrl = null,
        string? AssetDigest = null,
        long AssetSize = 0,
        string? DownloadedPath = null,
        string? DownloadedDigest = null,
        string? DownloadError = null);

    internal sealed record DownloadProgress(long Received, long Total);

    private static readonly string VersionString = typeof(SoftwareUpdateService).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.1.4";
    internal static string Version => VersionString;
    internal static string Repository => typeof(SoftwareUpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == "SoftwareUpdateRepository")?.Value ?? "";
    private static string ManifestUrl => typeof(SoftwareUpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == "SoftwareUpdateManifest")?.Value ?? ("https://raw.githubusercontent.com/" + Repository + "/main/update.json");
    private static string StatePath => Path.Combine(PortableData.Settings, "software-update.json");
    private static string DownloadRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeGuoP", "Updates");
    private static readonly HttpClient CheckClient = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly HttpClient DownloadClient = new() { Timeout = TimeSpan.FromMinutes(20) };
    private static readonly object Gate = new();
    private static readonly object StateGate = new();
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);
    private static Task<State>? inFlight;
    private static bool startupStarted;

    static SoftwareUpdateService()
    {
        CheckClient.DefaultRequestHeaders.UserAgent.ParseAdd("YeGuo-P/1.0");
        CheckClient.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        DownloadClient.DefaultRequestHeaders.UserAgent.ParseAdd("YeGuo-P/1.0");
    }

    internal static State Read()
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) ?? new(); }
        catch { return new(); }
    }

    private static void Save(State state)
    {
        lock (StateGate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            string temp = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(state));
                File.Move(temp, StatePath, true);
            }
            finally { try { File.Delete(temp); } catch { } }
        }
    }

    internal static bool IsAvailable(State state) =>
        state.Latest != null && Compare(state.Latest, Version) > 0;

    internal static bool CanDownload(State state) =>
        IsAvailable(state) &&
        !string.IsNullOrWhiteSpace(state.DownloadUrl) &&
        state.AssetSize > 0 &&
        state.AssetDigest != null &&
        Regex.IsMatch(state.AssetDigest, @"^sha256:[0-9a-fA-F]{64}$");

    internal static bool IsPrepared(State state) =>
        state.DownloadedPath != null &&
        string.Equals(state.DownloadedDigest, state.AssetDigest, StringComparison.OrdinalIgnoreCase) &&
        File.Exists(state.DownloadedPath) &&
        (state.AssetSize <= 0 || new FileInfo(state.DownloadedPath).Length == state.AssetSize);

    internal static bool ShouldCheck(State state, DateTimeOffset now) =>
        state.Attempt > state.Success && state.Attempt <= now
            ? now - state.Attempt >= TimeSpan.FromHours(1)
            : state.Success > now || now - state.Success >= TimeSpan.FromHours(24);

    internal static Task<State> CheckAsync(bool manual)
    {
        lock (Gate)
        {
            if (inFlight is { IsCompleted: false }) return inFlight;
            var state = Read();
            if (!manual && (startupStarted || !ShouldCheck(state, DateTimeOffset.UtcNow)))
                return Task.FromResult(state);
            if (!manual) startupStarted = true;
            return inFlight = Task.Run(() => FetchAsync(state));
        }
    }

    private static async Task<State> FetchAsync(State prior)
    {
        var state = prior with { Attempt = DateTimeOffset.UtcNow, Error = null };
        try
        {
            Save(state);
            if (!Regex.IsMatch(Repository, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
                throw new InvalidOperationException("未设置更新仓库。");

            string manifestUrl = ManifestUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var request = new HttpRequestMessage(HttpMethod.Get, manifestUrl);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true
            };
            using var response = await CheckClient.SendAsync(request, HttpCompletionOption.ResponseContentRead);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"更新清单请求失败：HTTP {(int)response.StatusCode} ({response.ReasonPhrase})");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out var schema) || schema.GetInt32() != 1)
                throw new InvalidDataException("更新清单版本不受支持。");
            if (!root.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("更新清单缺少 releases 列表。");

            string? latest = null;
            string? downloadUrl = null;
            string? digest = null;
            long size = 0;
            string? releaseUrl = null;
            bool preview = Version.Contains('-');

            foreach (var release in releases.EnumerateArray())
            {
                if (release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean() && !preview) continue;
                string tag = release.GetProperty("tagName").GetString() ?? "";
                string candidate = tag.TrimStart('v', 'V');
                if (!Parse(candidate, out _, out _) || (!preview && candidate.Contains('-'))) continue;
                if (latest != null && Compare(candidate, latest) <= 0) continue;

                latest = candidate;
                releaseUrl = release.TryGetProperty("htmlUrl", out var html) ? html.GetString() : null;
                downloadUrl = null;
                digest = null;
                size = 0;

                if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        if (!string.Equals(asset.GetProperty("name").GetString(), "YeGuo-P-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!string.Equals(asset.GetProperty("state").GetString(), "uploaded", StringComparison.OrdinalIgnoreCase))
                            continue;
                        downloadUrl = asset.TryGetProperty("browserDownloadUrl", out var url) ? url.GetString() : null;
                        digest = asset.TryGetProperty("digest", out var dg) ? dg.GetString() : null;
                        size = asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
                        break;
                    }
                }
            }
            bool sameRelease = string.Equals(latest, prior.Latest, StringComparison.OrdinalIgnoreCase);
            bool sameAsset = sameRelease &&
                string.Equals(digest, prior.AssetDigest, StringComparison.OrdinalIgnoreCase) &&
                size == prior.AssetSize;
            state = state with
            {
                Success = DateTimeOffset.UtcNow,
                Latest = latest,
                ReleaseUrl = releaseUrl ?? ("https://github.com/" + Repository + "/releases"),
                DownloadUrl = downloadUrl,
                AssetDigest = digest,
                AssetSize = size,
                DownloadedPath = sameAsset ? prior.DownloadedPath : null,
                DownloadedDigest = sameAsset ? prior.DownloadedDigest : null,
                DownloadError = sameAsset ? prior.DownloadError : null
            };
            if (!CanDownload(state))
                state = state with { DownloadedPath = null, DownloadedDigest = null };
            Save(state);
            return state;
        }
        catch (Exception ex)
        {
            state = state with { Error = ex.GetBaseException().Message };
            try { Save(state); } catch { }
            return state;
        }
    }

    internal static async Task<State> DownloadAsync(State state, IProgress<DownloadProgress>? progress = null)
    {
        await DownloadGate.WaitAsync();
        try
        {
            var saved = Read();
            if (saved.Latest == state.Latest) state = saved;
            if (IsPrepared(state)) return state;
            if (!CanDownload(state))
                return state with { DownloadError = "此 Release 尚未提供可校验的 Windows x64 安装包。" };

            Directory.CreateDirectory(DownloadRoot);
            string destination = Path.Combine(DownloadRoot, "YeGuo-P-" + state.Latest + "-win-x64.zip");
            string partial = destination + ".download";
            string expected = state.AssetDigest!["sha256:".Length..].ToLowerInvariant();

            Exception? last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (File.Exists(partial)) File.Delete(partial);
                    using var response = await DownloadClient.GetAsync(
                        state.DownloadUrl!, HttpCompletionOption.ResponseHeadersRead);
                    response.EnsureSuccessStatusCode();
                    long total = response.Content.Headers.ContentLength ?? state.AssetSize;
                    await using var input = await response.Content.ReadAsStreamAsync();
                    await using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    byte[] buffer = new byte[1024 * 1024];
                    long received = 0;
                    int count;
                    while ((count = await input.ReadAsync(buffer)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, count));
                        received += count;
                        progress?.Report(new(received, total));
                    }
                    await output.FlushAsync();
                    if (state.AssetSize > 0 && received != state.AssetSize)
                        throw new IOException($"下载大小不匹配：{received}/{state.AssetSize}");
                    output.Close();

                    await using var verify = File.OpenRead(partial);
                    string actual = Convert.ToHexString(await SHA256.HashDataAsync(verify)).ToLowerInvariant();
                    if (!CryptographicOperations.FixedTimeEquals(
                        Convert.FromHexString(actual), Convert.FromHexString(expected)))
                        throw new InvalidDataException("更新包 SHA-256 校验失败。");

                    File.Move(partial, destination, true);
                    state = state with { DownloadedPath = destination, DownloadedDigest = state.AssetDigest, DownloadError = null };
                    Save(state);
                    progress?.Report(new(new FileInfo(destination).Length, state.AssetSize));
                    return state;
                }
                catch (Exception ex)
                {
                    last = ex;
                    try { if (File.Exists(partial)) File.Delete(partial); } catch { }
                    if (attempt < 2) await Task.Delay(TimeSpan.FromSeconds(2 + attempt * 3));
                }
            }

            state = state with { DownloadedPath = null, DownloadError = last?.GetBaseException().Message ?? "下载失败。" };
            Save(state);
            return state;
        }
        finally { DownloadGate.Release(); }
    }

    internal static int LaunchInstaller(State state)
    {
        if (!IsPrepared(state)) throw new InvalidOperationException("更新包尚未下载完成。");
        if (!CanDownload(state)) throw new InvalidOperationException("更新包缺少有效的 SHA-256，拒绝安装。");

        string sourceScript = Path.Combine(AppContext.BaseDirectory, "UpdateInstaller.ps1");
        if (!File.Exists(sourceScript)) throw new FileNotFoundException("缺少自动更新安装器。", sourceScript);

        string launcherRoot = Path.Combine(Path.GetTempPath(), "YeGuoP-Update-Launcher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(launcherRoot);
        string script = Path.Combine(launcherRoot, "UpdateInstaller.ps1");
        File.Copy(sourceScript, script, false);

        string installRoot = Path.GetFullPath(AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string executable = Path.Combine(installRoot, "YeGuo.P.exe");
        string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        var info = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = launcherRoot
        };
        foreach (string arg in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
            "-InstallRoot", installRoot,
            "-ArchivePath", state.DownloadedPath!,
            "-ExpectedSha256", state.AssetDigest!["sha256:".Length..],
            "-RestartExecutable", executable,
            "-LauncherRoot", launcherRoot
        }) info.ArgumentList.Add(arg);

        try
        {
            var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动自动更新安装器。");
            return process.Id;
        }
        catch
        {
            try { Directory.Delete(launcherRoot, true); } catch { }
            throw;
        }
    }

    private static bool Parse(string value, out System.Version numeric, out string suffix)
    {
        numeric = new System.Version(0, 0, 0);
        suffix = "";
        var match = Regex.Match(value, @"^([0-9]+\.[0-9]+\.[0-9]+)(?:-([0-9A-Za-z.-]+))?$");
        if (!match.Success || !System.Version.TryParse(match.Groups[1].Value, out var parsed)) return false;
        numeric = parsed; suffix = match.Groups[2].Value; return true;
    }

    internal static int Compare(string left, string right)
    {
        if (!Parse(left, out var a, out var x) || !Parse(right, out var b, out var y)) return 0;
        int result = a.CompareTo(b); if (result != 0) return result;
        if (x == y) return 0;
        if (x.Length == 0) return 1; if (y.Length == 0) return -1;
        var xs = x.Split('.'); var ys = y.Split('.');
        for (int i = 0; i < Math.Min(xs.Length, ys.Length); i++)
        {
            bool nx = long.TryParse(xs[i], out long n), ny = long.TryParse(ys[i], out long m);
            result = nx && ny ? n.CompareTo(m) : nx != ny ? (nx ? -1 : 1) : string.CompareOrdinal(xs[i], ys[i]);
            if (result != 0) return result;
        }
        return xs.Length.CompareTo(ys.Length);
    }
}
