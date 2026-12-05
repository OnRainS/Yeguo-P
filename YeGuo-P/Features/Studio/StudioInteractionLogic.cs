namespace YeGuo.UI.Prototype;

/// <summary>
/// UI-framework-neutral calculations used by timeline and tag interactions.
/// Pointer capture and visual feedback stay in the current UI adapter.
/// </summary>
internal static class StudioInteractionLogic
{
    internal enum FrameReleaseAction
    {
        Cancel,
        SelectRange,
        NoOp,
        Transfer
    }

    internal readonly record struct FrameReleaseDecision(
        FrameReleaseAction Action,
        int First,
        int Last,
        int Anchor,
        int Target,
        bool Copy,
        bool Before);

    /// <summary>
    /// Resolves a frame-strip release without depending on Avalonia input or controls.
    /// The caller remains responsible for pointer capture, hit-testing and bridge commands.
    /// </summary>
    internal static FrameReleaseDecision ResolveFrameRelease(
        int source,
        int target,
        int anchor,
        bool shift,
        bool dragging,
        bool copy,
        int rangeType,
        (int First, int Last)? selectedRange,
        bool before)
    {
        if (dragging && target <= 0)
            return new(FrameReleaseAction.Cancel, 0, 0, anchor, target, copy, before);

        if (!dragging || shift)
        {
            var range = SelectFrameRange(source, target, anchor, shift, dragging);
            return new(
                FrameReleaseAction.SelectRange,
                range.First,
                range.Last,
                range.Anchor,
                target,
                copy,
                before);
        }

        if (target == source && !copy)
            return new(FrameReleaseAction.NoOp, 0, 0, anchor, target, copy, before);

        var transferRange = TransferFrameRange(
            source,
            rangeType,
            rangeType == 2 ? selectedRange : null);

        return new(
            FrameReleaseAction.Transfer,
            transferRange.First,
            transferRange.Last,
            transferRange.First,
            target,
            copy,
            before);
    }

    internal static int TagFrameDelta(double pixels, double cellWidth) =>
        cellWidth <= 0 ? 0 :
        (int)System.Math.Round(pixels / cellWidth, System.MidpointRounding.AwayFromZero);

    internal static (int From, int To)? VisibleTagRange(
        int from, int to, int pageStart, int pageSize)
    {
        pageStart = System.Math.Max(1, pageStart);
        pageSize = System.Math.Max(1, pageSize);
        int visibleFrom = System.Math.Max(from, pageStart);
        int visibleTo = System.Math.Min(to, pageStart + pageSize - 1);
        return visibleTo < visibleFrom ? null : (visibleFrom, visibleTo);
    }

    internal static (int From, int To) MoveTagRange(
        int from, int to, int delta, int mode, int frameCount)
    {
        frameCount = System.Math.Max(1, frameCount);
        from = System.Math.Clamp(from, 1, frameCount);
        to = System.Math.Clamp(to, from, frameCount);

        if (mode < 0)
            from = System.Math.Clamp(from + delta, 1, to);
        else if (mode > 0)
            to = System.Math.Clamp(to + delta, from, frameCount);
        else
        {
            int length = to - from;
            from = System.Math.Clamp(from + delta, 1, System.Math.Max(1, frameCount - length));
            to = from + length;
        }
        return (from, to);
    }

    internal static (int First, int Last, int Anchor) SelectFrameRange(
        int source, int target, int anchor, bool shift, bool dragging)
    {
        int effectiveAnchor = shift && anchor > 0 ? anchor : source;
        int end = dragging && target > 0 ? target : source;
        return (
            System.Math.Min(effectiveAnchor, end),
            System.Math.Max(effectiveAnchor, end),
            shift ? effectiveAnchor : source);
    }

    internal static (int First, int Last) TransferFrameRange(
        int source, int rangeType, (int First, int Last)? selected)
    {
        if (rangeType == 2 && selected is { } range &&
            source >= range.First && source <= range.Last)
            return (range.First, range.Last);
        return (source, source);
    }

    internal static bool IsCelInRange(
        int layer, int frame, int rangeType,
        (int L0, int F0, int L1, int F1)? range)
        => rangeType == 1 && range is { } value &&
           layer >= value.L0 && layer <= value.L1 &&
           frame >= value.F0 && frame <= value.F1;
}
