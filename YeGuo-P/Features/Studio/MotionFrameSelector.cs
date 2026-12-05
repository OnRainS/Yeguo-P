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

    public static string GetFrameFileName(int frame) =>
        (Math.Max(1, frame) - 1).ToString("00", CultureInfo.InvariantCulture) + ".png";
}
