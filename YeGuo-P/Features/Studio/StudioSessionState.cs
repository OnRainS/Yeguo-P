using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

// One small pointer file, not a second copy of the user's art.
internal sealed record StudioSessionState(string[] Projects, string? ActiveProject)
{
    internal static int[] DocumentOrder(JsonElement state)
    {
        int[] ids = state.GetProperty("documents").EnumerateArray()
            .Select(d => d.GetProperty("id").GetInt32()).Where(id => id > 0).ToArray();
        if (!state.TryGetProperty("views", out var views) || views.ValueKind != JsonValueKind.Array)
            return ids;
        // Native document-list order need not match the visible tab order.
        return views.EnumerateArray().Select(v => v.GetProperty("documentId").GetInt32())
            .Where(ids.Contains).Concat(ids).Distinct().ToArray();
    }

    internal StudioSessionState Resolve(Func<string, string> resolve)
    {
        string? Existing(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            try
            {
                string path = resolve(value);
                return Path.IsPathFullyQualified(path) &&
                    (Path.GetExtension(path).ToLowerInvariant() is ".ase" or ".aseprite") &&
                    File.Exists(path) ? path : null;
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (NotSupportedException) { return null; }
        }
        string[] paths = (Projects ?? Array.Empty<string>()).Select(Existing).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string? active = Existing(ActiveProject);
        if (active == null || !paths.Contains(active, StringComparer.OrdinalIgnoreCase))
            active = paths.LastOrDefault();
        return new(paths, active);
    }
}
