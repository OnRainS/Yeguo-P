using System;
using System.Collections.Generic;
using System.Globalization;

namespace YeGuo.UI.Prototype;

internal sealed class MotionFrameStep
{
    public int frame { get; set; } = 1;
    public int duration { get; set; } = 100;
}

internal static class MotionFrameSelector
{
    public static int SelectFrame(IReadOnlyList<MotionFrameStep>? steps, long elapsedMilliseconds)
    {
        if (steps == null || steps.Count == 0) return 1;

        long total = 0;
        foreach (var step in steps)
            total += Math.Max(100, step.duration);

        if (total <= 0) return Math.Max(1, steps[0].frame);
        long position = ((elapsedMilliseconds % total) + total) % total;

        foreach (var step in steps)
        {
            int duration = Math.Max(100, step.duration);
            if (position < duration) return Math.Max(1, step.frame);
            position -= duration;
        }

        return Math.Max(1, steps[steps.Count - 1].frame);
    }

    // Explicit frame count comes from the decoded strip, not motionName.
    // Default timings are conservative when the official timing table is absent.
    public static IReadOnlyList<MotionFrameStep> PreviewSteps(string? motion, IReadOnlyList<int> frames,
        IReadOnlyList<MotionFrameStep>? known, bool authored)
    {
        var result = new List<MotionFrameStep>();
        if (known != null && known.Count > 0)
        {
            foreach (var step in known)
                if (System.Linq.Enumerable.Contains(frames, step.frame))
                    result.Add(new MotionFrameStep { frame = step.frame,
                        duration = authored ? Math.Clamp(step.duration, 100, 60000) :
                            Math.Clamp((int)(step.duration * 1.25), 150, 60000) });
            if (result.Count > 0 && System.Linq.Enumerable.All(frames,
                f => System.Linq.Enumerable.Any(result, step => step.frame == f))) return result;
            result.Clear();
        }
        int[]? durations = motion?.ToLowerInvariant() switch
        {
            "blink4" => new[] { 10000, 400, 600, 400 },
            "blink40" => new[] { 5000, 200, 3000, 200 },
            "blink6" => new[] { 2000, 300, 300, 300, 5000, 10000 },
            "blink8" => new[] { 600, 600, 600, 600, 600, 600, 600, 600 },
            "hat4" => new[] { 600, 400, 400, 400 },
            "hat4s2" => new[] { 300, 300, 200, 300 },
            _ => null
        };
        for (int i = 0; i < frames.Count; i++)
            result.Add(new MotionFrameStep { frame = frames[i],
                duration = durations != null && durations.Length == frames.Count ?
                    (authored ? durations[i] : (int)(durations[i] * 1.25)) : 400 });
        return result;
    }

    public static string GetFrameFileName(int frame) =>
        (Math.Max(1, frame) - 1).ToString("00", CultureInfo.InvariantCulture) + ".png";
}
