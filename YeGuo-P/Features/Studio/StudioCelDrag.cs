using System;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    // Selection belongs to the native LibreSprite Timeline::range(), not to
    // this view. We retain its last published coordinates only for dragging.
    private (int L0, int F0, int L1, int F1)? _studioNativeCelRange;
    private int _studioNativeRangeType; // 1=cels, 2=frames, 3=layers (LibreSprite DocumentRange)
    private (int Layer, int Frame)? _studioCelPressed;
    private (int Layer, int Frame)? _studioCelDrop;
    private Button? _studioCelCapturedButton;
    private Point _studioCelDownPoint;
    private Point _studioCelDownScrollPoint;
    private bool _studioCelDragStarted;
    private bool _studioCelDragSelects;
    private bool _studioCelDragUsesRange;
    private bool _studioCelShiftHeld;
    private Task _studioRightCelSelection = Task.CompletedTask;
    private DateTime _studioCelLastAutoScrollUtc = DateTime.MinValue;
    private (int Layer, int Frame)? _studioRightCelTarget;

    private void UpdateStudioNativeCelRange(JsonElement root)
    {
        _studioNativeRangeType = root.TryGetProperty("rangeType", out var kind) ? kind.GetInt32() : 0;
        if (root.TryGetProperty("range", out JsonElement range) &&
            range.ValueKind == JsonValueKind.Array && range.GetArrayLength() == 4)
        {
            int l0 = range[0].GetInt32(), f0 = range[1].GetInt32();
            int l1 = range[2].GetInt32(), f1 = range[3].GetInt32();
            _studioNativeCelRange = (Math.Min(l0, l1), Math.Min(f0, f1),
                Math.Max(l0, l1), Math.Max(f0, f1));
        }
        else
            _studioNativeCelRange = null;
    }

    private void PaintStudioNativeCelRange()
    {
        foreach (var entry in _studioCelButtons)
        {
            // A frame-range highlights frame headers only; the cel grid must
            // never present a kFrames selection as if it were kCels.
            bool selected = StudioInteractionLogic.IsCelInRange(
                entry.Key.Layer, entry.Key.Frame,
                _studioNativeRangeType, _studioNativeCelRange);
            bool active = entry.Key.Layer == _studioMatrixActiveLayer &&
                entry.Key.Frame == _studioUiState.MatrixCurrentFrame;
            entry.Value.Background = Brush(selected ? "#BFD6F5" :
                active ? "#C7D9F1" : entry.Key.Layer % 2 == 0 ? "#F0F3F7" : "#FFFFFF");
            entry.Value.BorderBrush = Brush(selected ? "#699BDB" : "#E4E8EE");
            entry.Value.BorderThickness = new Thickness(selected ? 1 : 0);
        }
    }

    private (int Layer, int Frame)? StudioCelAt(Point point)
    {
        foreach (var entry in _studioCelButtons)
        {
            if (entry.Value.Bounds.Contains(point))
                return entry.Key;
        }
        return null;
    }

    private void StudioCelDrag_Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Button button ||
            button.Tag is not ValueTuple<int, int, int> coordinate)
            return;

        var (layer, frame, kind) = coordinate;
        var point = e.GetCurrentPoint(button);
        if (point.Properties.IsRightButtonPressed)
        {
            _studioRangeLayer = layer;
            _studioRangeFrame = frame;
            _studioRightCelTarget = (layer, frame);
            _studioRightCelSelection = StudioCommandAsync("cel-range",
                $"{layer} {frame} {layer} {frame}");
            e.Handled = true; // Defer menu opening until the native selection is set.
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
            return;

        _studioCelPressed = (layer, frame);
        _studioCelDrop = (layer, frame);
        _studioCelDownPoint = e.GetPosition(StudioCelMatrix);
        _studioCelDownScrollPoint = e.GetPosition(StudioMatrixScroll);
        _studioCelCapturedButton = button;
        _studioCelDragStarted = false;
        _studioCelShiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _studioCelDragUsesRange = !_studioCelShiftHeld && _studioNativeRangeType == 1 &&
            _studioNativeCelRange is { } r &&
            layer >= r.L0 && layer <= r.L1 && frame >= r.F0 && frame <= r.F1 &&
            (r.L0 != r.L1 || r.F0 != r.F1);
        _studioCelDragSelects = _studioCelShiftHeld || (kind == 0 && !_studioCelDragUsesRange);
        if (!_studioCelShiftHeld || _studioRangeLayer < 0)
        {
            _studioRangeLayer = layer;
            _studioRangeFrame = frame;
        }

        e.Pointer.Capture(button);
        e.Handled = true;
    }

    private void StudioCelAutoScroll(PointerEventArgs e)
    {
        // LibreSprite scrolls Timeline near the edges during a captured drag.
        // Advance one small step per pointer move; do not create a background timer.
        if ((DateTime.UtcNow - _studioCelLastAutoScrollUtc).TotalMilliseconds < 35)
            return;
        var scroll = StudioMatrixScroll;
        if (scroll.Viewport.Width <= 0 || scroll.Viewport.Height <= 0)
            return;
        Point point = e.GetPosition(scroll);
        // A horizontal drag can start near the bottom edge of a short timeline.
        // Do not scroll vertically unless the pointer actually moved vertically.
        // Use viewport coordinates (not scrolling content coordinates) for this.
        Vector travel = point - _studioCelDownScrollPoint;
        const double edge = 28, step = 24, threshold = 10;
        double dx = travel.X < -threshold && point.X < edge ? -step
            : travel.X > threshold && point.X > scroll.Viewport.Width - edge ? step : 0;
        double dy = travel.Y < -threshold && point.Y < edge ? -step
            : travel.Y > threshold && point.Y > scroll.Viewport.Height - edge ? step : 0;
        if (dx == 0 && dy == 0)
            return;
        var target = new Vector(
            Math.Clamp(scroll.Offset.X + dx, 0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width)),
            Math.Clamp(scroll.Offset.Y + dy, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        if (target != scroll.Offset)
        {
            scroll.Offset = target;
            _studioCelLastAutoScrollUtc = DateTime.UtcNow;
        }
    }

    private void PaintStudioCelDragTarget((int Layer, int Frame)? target)
    {
        PaintStudioNativeCelRange();
        if (target is not { } end)
            return;
        if (_studioCelDragSelects && _studioCelPressed is { } source)
        {
            int l0 = _studioCelShiftHeld ? _studioRangeLayer : source.Layer;
            int f0 = _studioCelShiftHeld ? _studioRangeFrame : source.Frame;
            foreach (var entry in _studioCelButtons)
            {
                if (entry.Key.Layer < Math.Min(l0, end.Layer) ||
                    entry.Key.Layer > Math.Max(l0, end.Layer) ||
                    entry.Key.Frame < Math.Min(f0, end.Frame) ||
                    entry.Key.Frame > Math.Max(f0, end.Frame))
                    continue;
                entry.Value.Background = Brush("#D7E8FA");
                entry.Value.BorderBrush = Brush("#3865A5");
            }
        }
        else if (_studioCelButtons.TryGetValue(end, out var button))
        {
            button.BorderBrush = Brush("#3865A5");
            button.BorderThickness = new Thickness(3);
        }
    }

    private void StudioCelDrag_Moved(object? sender, PointerEventArgs e)
    {
        if (sender is not Button button || _studioCelCapturedButton != button ||
            _studioCelPressed == null || e.Pointer.Captured != button)
            return;

        Point current = e.GetPosition(StudioCelMatrix);
        Vector travel = current - _studioCelDownPoint;
        if (!_studioCelDragStarted && travel.Length < 6)
            return;
        _studioCelDragStarted = true;
        StudioCelAutoScroll(e);
        current = e.GetPosition(StudioCelMatrix);
        var destination = StudioCelAt(current);
        if (destination == _studioCelDrop)
            return;

        _studioCelDrop = destination;
        PaintStudioCelDragTarget(destination);
        e.Handled = true;
    }

    private async void StudioCelDrag_Released(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is not Button button)
            return;

        if (e.InitialPressMouseButton == MouseButton.Right &&
            button.Tag is ValueTuple<int, int, int> right &&
            _studioRightCelTarget == (right.Item1, right.Item2))
        {
            _studioRightCelTarget = null;
            e.Handled = true;
            await _studioRightCelSelection;
            // Keep LibreSprite's previously migrated cel context menu.
            if (_studioCelButtons.TryGetValue((right.Item1, right.Item2), out var anchor))
                _studioCelMenu?.Open(anchor);
            return;
        }

        if (_studioCelCapturedButton != button ||
            _studioCelPressed is not { } source || e.Pointer.Captured != button)
            return;

        // A release outside the visible matrix cancels instead of applying
        // the last valid hover position to an unintended destination.
        var releaseTarget = StudioCelAt(e.GetPosition(StudioCelMatrix));
        var target = releaseTarget ?? source;
        bool dragged = _studioCelDragStarted;
        bool selects = _studioCelDragSelects;
        bool useRange = _studioCelDragUsesRange;
        bool shift = _studioCelShiftHeld;
        _studioCelCapturedButton = null;
        _studioCelPressed = _studioCelDrop = null;
        _studioCelDragStarted = _studioCelDragSelects = _studioCelDragUsesRange = false;
        button.Opacity = 1;
        e.Pointer.Capture(null);
        PaintStudioNativeCelRange();
        e.Handled = true;

        if (dragged && releaseTarget == null)
        {
            SetStudioStatusMessage("拖动在时间轴外结束，已取消画格移动。");
            return;
        }

        if (!dragged || selects)
        {
            int startLayer = shift ? _studioRangeLayer : source.Layer;
            int startFrame = shift ? _studioRangeFrame : source.Frame;
            await StudioCommandAsync("cel-range",
                $"{startLayer} {startFrame} {target.Layer} {target.Frame}");
            return;
        }

        if (target == source)
            return;

        var nativeRange = _studioNativeCelRange;
        var rectangle = useRange && nativeRange.HasValue
            ? nativeRange.Value
            : (L0: source.Layer, F0: source.Frame, L1: source.Layer, F1: source.Frame);
        int deltaLayer = target.Layer - source.Layer;
        int deltaFrame = target.Frame - source.Frame;
        int newLayer = rectangle.L0 + deltaLayer;
        int newFrame = rectangle.F0 + deltaFrame;
        bool copy = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        // No partial moves outside existing layers/frames.
        if (newLayer < 0 || newFrame < 1 ||
            newLayer + rectangle.L1 - rectangle.L0 >= _studioUiState.MatrixLayerCount ||
            newFrame + rectangle.F1 - rectangle.F0 > _studioUiState.MatrixFrameCount)
        {
            SetStudioStatusMessage("目标范围超出图层或帧边界，未移动画格。");
            return;
        }

        bool succeeded = await StudioCommandAsync("cel-grid-transfer",
            string.Join(" ", rectangle.L0, rectangle.F0, rectangle.L1, rectangle.F1,
                newLayer, newFrame, copy ? 1 : 0));
        if (succeeded)
        {
            SetStudioStatusMessage(copy
                ? "已按 LibreSprite 原版规则复制画格范围（可撤销）。"
                : "已按 LibreSprite 原版规则移动画格范围（可撤销）。");
        }
    }

    private void StudioCelDrag_CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _studioCelCapturedButton = null;
        _studioCelPressed = _studioCelDrop = null;
        _studioCelDragStarted = _studioCelDragSelects = _studioCelDragUsesRange = false;
        PaintStudioNativeCelRange();
    }

}
