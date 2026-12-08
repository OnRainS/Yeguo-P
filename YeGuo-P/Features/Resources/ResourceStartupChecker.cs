using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace YeGuo.UI.Prototype;

internal static class ResourceStartupChecker
{
    // Every launch confirms the official version; reuse recent unchanged full audits.
    // Full audit: at most weekly if the official manifest is unchanged.
    internal static readonly TimeSpan FullAuditInterval = TimeSpan.FromDays(7);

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

}
