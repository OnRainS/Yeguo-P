using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private int _studioPaletteDragSource = -1;
    private int _studioPaletteDropBefore = -1;
    private Point _studioPaletteDragStart;
    private bool _studioPaletteDragging;
    private Button? _studioPaletteCapturedButton;

    private void StudioPaletteDrag_Pressed(Button button, int index, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(button);
        if (!point.Properties.IsLeftButtonPressed ||
            e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            return;

        _studioPaletteDragSource = index;
        _studioPaletteDropBefore = index;
        _studioPaletteDragStart = e.GetPosition(StudioPalette);
        _studioPaletteDragging = false;
        _studioPaletteCapturedButton = button;
        e.Pointer.Capture(button);
        e.Handled = true;
    }

    private void StudioPaletteDrag_Moved(object? sender, PointerEventArgs e)
    {
        if (_studioPaletteCapturedButton is null ||
            e.Pointer.Captured != _studioPaletteCapturedButton ||
            _studioPaletteDragSource < 0)
            return;

        Point point = e.GetPosition(StudioPalette);
        if (!_studioPaletteDragging)
        {
            Vector delta = point - _studioPaletteDragStart;
            if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5)
                return;
            _studioPaletteDragging = true;
            _studioPaletteCapturedButton.Opacity = 0.65;
        }

        _studioPaletteDropBefore = StudioPaletteDropIndex(point);
        PaintStudioPaletteDropTarget(_studioPaletteDropBefore);
        e.Handled = true;
    }

    private async void StudioPaletteDrag_Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_studioPaletteCapturedButton is null ||
            e.Pointer.Captured != _studioPaletteCapturedButton ||
            _studioPaletteDragSource < 0)
            return;

        int source = _studioPaletteDragSource;
        bool dragging = _studioPaletteDragging;
        int before = _studioPaletteDropBefore < 0 ? source : _studioPaletteDropBefore;
        bool copy = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        e.Pointer.Capture(null);
        ClearStudioPaletteDragVisuals();
        e.Handled = true;

        if (!dragging)
        {
            _studioUiState.SelectedPaletteIndex = source;
            _studioUiState.PaletteAnchor = source;
            _studioUiSync = true;
            try { StudioPaletteIndex.Value = source + 1; }
            finally { _studioUiSync = false; }
            await StudioCommandAsync("palette-pick", source.ToString(CultureInfo.InvariantCulture));
            await PollStudioAsync();
            return;
        }

        int first = source, last = source;
        if (_studioUiState.HasPaletteRange &&
            source >= _studioUiState.PaletteRangeStart &&
            source <= _studioUiState.PaletteRangeEnd)
        {
            first = Math.Min(_studioUiState.PaletteRangeStart, _studioUiState.PaletteRangeEnd);
            last = Math.Max(_studioUiState.PaletteRangeStart, _studioUiState.PaletteRangeEnd);
        }

        bool succeeded = await StudioCommandAsync(
            "palette-drop",
            $"{first} {last} {before} {(copy ? 1 : 0)}");
        if (succeeded)
            SetStudioStatusMessage(copy
                ? $"已复制调色板颜色 {first + 1}–{last + 1}。"
                : $"已移动调色板颜色 {first + 1}–{last + 1}。", 2500);
    }

    private void StudioPaletteDrag_CaptureLost(object? sender, PointerCaptureLostEventArgs e) =>
        ClearStudioPaletteDragVisuals();

    private int StudioPaletteDropIndex(Point point)
    {
        var buttons = StudioPalette.Children.OfType<Button>()
            .Where(button => button.Tag is int)
            .OrderBy(button => (int)button.Tag!)
            .ToArray();
        if (buttons.Length == 0) return 0;

        foreach (Button button in buttons)
        {
            Rect bounds = button.Bounds;
            if (!bounds.Contains(point)) continue;
            int index = (int)button.Tag!;
            return point.X >= bounds.X + bounds.Width / 2
                ? Math.Min(index + 1, _studioUiState.PaletteColors.Count)
                : index;
        }

        Button first = buttons[0];
        Button last = buttons[^1];
        if (point.Y < first.Bounds.Y ||
            (point.Y <= first.Bounds.Bottom && point.X < first.Bounds.X))
            return 0;
        if (point.Y > last.Bounds.Bottom ||
            (point.Y >= last.Bounds.Y && point.X > last.Bounds.Right))
            return _studioUiState.PaletteColors.Count;

        // Gaps between wrapped cells choose the nearest insertion boundary.
        return buttons
            .Select(button => new
            {
                Index = (int)button.Tag!,
                Distance = Math.Abs(point.Y - (button.Bounds.Y + button.Bounds.Height / 2)) * 4 +
                           Math.Abs(point.X - (button.Bounds.X + button.Bounds.Width / 2))
            })
            .OrderBy(item => item.Distance)
            .Select(item => item.Index)
            .First();
    }

    private void PaintStudioPaletteDropTarget(int before)
    {
        foreach (Button button in StudioPalette.Children.OfType<Button>())
        {
            if (button.Tag is not int index) continue;
            bool target = index == before || (before == _studioUiState.PaletteColors.Count &&
                                               index == _studioUiState.PaletteColors.Count - 1);
            if (target)
            {
                button.BorderBrush = Brush("#607089");
                button.BorderThickness = new Thickness(2);
            }
        }
    }

    private void ClearStudioPaletteDragVisuals()
    {
        if (_studioPaletteCapturedButton != null)
            _studioPaletteCapturedButton.Opacity = 1;
        _studioPaletteCapturedButton = null;
        _studioPaletteDragSource = -1;
        _studioPaletteDropBefore = -1;
        _studioPaletteDragging = false;
        ApplyStudioPaletteEditorState();
    }
}
