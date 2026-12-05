using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

internal static class SoftwareUpdateService
{
    internal sealed record State(DateTimeOffset Attempt = default, DateTimeOffset Success = default,
        string? Latest = null, string? Error = null, string? ReleaseUrl = null);
    private static readonly string VersionString = typeof(SoftwareUpdateService).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.1.0-preview";
    internal static string Version => VersionString;
    internal static string Repository => typeof(SoftwareUpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == "SoftwareUpdateRepository")?.Value ?? "";
    private static string StatePath => Path.Combine(PortableData.Settings, "software-update.json");
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly object Gate = new();
    private static Task<State>? inFlight;
    private static bool startupStarted;
    static SoftwareUpdateService() { Client.DefaultRequestHeaders.UserAgent.ParseAdd("YeGuo-P/1.0"); }
    internal static State Read()
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) ?? new(); }
        catch { return new(); }
    }
    private static void Save(State state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        string temp = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(state)); File.Move(temp, StatePath, true); }
        finally { try { File.Delete(temp); } catch { } }
    }
    internal static bool IsAvailable(State state) => state.Latest != null &&
        Compare(state.Latest, Version) > 0;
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
            using var response = await Client.GetAsync("https://api.github.com/repos/" + Repository + "/releases?per_page=30");
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            string? latest = null;
            bool preview = Version.Contains('-');
            foreach (var release in document.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean()) continue;
                if (!preview && release.GetProperty("prerelease").GetBoolean()) continue;
                string tag = release.GetProperty("tag_name").GetString() ?? "";
                string candidate = tag.TrimStart('v', 'V');
                if (!Parse(candidate, out _, out _) || (!preview && candidate.Contains('-'))) continue;
                if (latest == null || Compare(candidate, latest) > 0) latest = candidate;
            }
            state = state with { Success = DateTimeOffset.UtcNow, Latest = latest,
                ReleaseUrl = "https://github.com/" + Repository + "/releases" };
            Save(state);
            return state;
        }
        catch (Exception ex)
        {
            state = state with { Error = ex.Message };
            try { Save(state); } catch { }
            return state;
        }
    }
    private static bool Parse(string value, out System.Version numeric, out string suffix)
    {
        numeric = new System.Version(0,0,0);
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
