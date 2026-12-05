using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace YeGuo.UI.Prototype;

internal static class ResourceStartupChecker
{
    // Normal launches: no network request within 24 hours of a confirmed version.
    // Full audit: at most weekly if the official manifest is unchanged.
    internal static readonly TimeSpan FullAuditInterval = TimeSpan.FromDays(7);
    internal static readonly TimeSpan FailureRetryInterval = TimeSpan.FromHours(1);

    public static bool CanReuseFullAudit(OfficialResourceSnapshot? snapshot, bool downloadResources,
        string statePath, DateTime utcNow)
    {
        if (snapshot == null) return false;
        try
        {
            var state = JObject.Parse(File.ReadAllText(statePath));
            var checkedAt = state.Value<DateTime?>("checkedAt")?.ToUniversalTime();
            if (state.Value<string>("manifest") != snapshot.ManifestName ||
                state.Value<int?>("uniqueCostumes") != snapshot.Count ||
                state.Value<int?>("failed") != 0 || state.Value<bool?>("fullAudit") == false ||
                !checkedAt.HasValue || checkedAt.Value > utcNow ||
                utcNow - checkedAt.Value >= FullAuditInterval ||
                state.Value<bool?>("checkOnly") is not bool checkOnly) return false;
            // Turning on automatic downloads must not suppress a known repair.
            if (downloadResources && checkOnly &&
                ((state.Value<int?>("missing") ?? 1) > 0 ||
                 (state.Value<int?>("outdated") ?? 1) > 0 ||
                 (state.Value<int?>("preview") ?? 1) > 0)) return false;
            return true;
        }
        catch { return false; }
    }

    public static bool ShouldCheck(bool enabled, bool downloadResources, OfficialResourceSnapshot? snapshot,
        string statePath, string failurePath, DateTime utcNow)
    {
        if (!enabled) return false;
        if (snapshot?.IsFresh(utcNow) == true && CanReuseFullAudit(snapshot, downloadResources, statePath, utcNow))
            return false;

        // Network failures should not trigger a new request on every launch.
        // The manual check and missing-resource request are never throttled.
        try
        {
            if (File.Exists(failurePath))
            {
                var failedAt = File.GetLastWriteTimeUtc(failurePath);
                if (failedAt <= utcNow && utcNow - failedAt < FailureRetryInterval) return false;
            }
            // Partial audit/download errors also get a retry cooldown.
            if (File.Exists(statePath))
            {
                var state = JObject.Parse(File.ReadAllText(statePath));
                var checkedAt = state.Value<DateTime?>("checkedAt")?.ToUniversalTime();
                if (state.Value<int?>("failed") > 0 && checkedAt.HasValue &&
                    checkedAt.Value <= utcNow && utcNow - checkedAt.Value < FailureRetryInterval) return false;
            }
        }
        catch { }
        return true;
    }
}
