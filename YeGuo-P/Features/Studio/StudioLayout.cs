using System;
using System.Linq;
using Avalonia.Controls;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{

    private const double DefaultStudioToolRailWidth = 56;
    private double _studioToolButtonSize = 44;
    private readonly System.Collections.Generic.List<Button> _studioToolChoiceButtons = new();

    private Image SizedStudioToolIcon(string id)
    {
        var icon = StudioIcons.Image(id, 16);
        double scale = Math.Max(20, Math.Round(_studioToolButtonSize * .68)) / Math.Max(icon.Width, icon.Height);
        icon.Width *= scale; icon.Height *= scale;
        return icon;
    }

    private void ResizeStudioToolbar(double width)
    {
        double size = Math.Clamp(Math.Floor(width - 12), 28, 108);
        if (Math.Abs(size - _studioToolButtonSize) < .5) return;
        _studioToolButtonSize = size;
        foreach (Button button in StudioTools.Children.OfType<Button>())
        {
            button.Width = button.Height = button.MinHeight = size;
            if (button.Tag is string id) button.Content = StudioToolGlyph(id, _studioGroupedToolButtons.Contains(button));
        }
        foreach (Button button in _studioToolChoiceButtons)
        {
            button.Width = button.Height = button.MinHeight = size;
            if (button.Tag is string id) button.Content = SizedStudioToolIcon("tool:" + id);
        }
        StudioPreviewToggleButton.Width = StudioPreviewToggleButton.Height = StudioPreviewToggleButton.MinHeight = size;
        StudioPreviewToggleButton.Content = SizedStudioToolIcon("tool:minieditor");
    }

    // LibreSprite's AlternateToolbar moves the same native tool collection
    // between the two side placeholders; only the Avalonia layout host changes.
    private void ApplyStudioToolbarSide(bool left)
    {
        _studioUiState.ToolbarOnLeft = left;
        var leftDefinition = StudioCanvasWorkspace.ColumnDefinitions[2];
        var rightDefinition = StudioCanvasWorkspace.ColumnDefinitions[4];
        var toolDefinition = left ? leftDefinition : rightDefinition;
        var canvasDefinition = left ? rightDefinition : leftDefinition;

        toolDefinition.MaxWidth = 120;
        toolDefinition.MinWidth = 40;
        toolDefinition.Width = new GridLength(DefaultStudioToolRailWidth);

        canvasDefinition.MaxWidth = double.PositiveInfinity;
        canvasDefinition.MinWidth = 160;
        canvasDefinition.Width = new GridLength(1, GridUnitType.Star);

        Grid.SetColumn(StudioToolRail, left ? 2 : 4);
        Grid.SetColumn(StudioEditorFrame, left ? 4 : 2);
        ResizeStudioToolbar(DefaultStudioToolRailWidth);
        ToolTip.SetTip(StudioToolSplitter, left
            ? "调整左侧工具栏宽度；右键恢复默认"
            : "调整右侧工具栏宽度；右键恢复默认");
    }
    private bool _applyingStudioLayout;
    private bool _studioPaletteLayoutInitialized;

    private void ApplyStudioPaletteDock(bool collapsed)
    {
        _studioUiState.PaletteCollapsed = collapsed;
        StudioWorkRows.ColumnDefinitions[0].Width = new GridLength(collapsed ? 40 : 128);
        StudioWorkRows.ColumnDefinitions[1].Width = new GridLength(8);
        StudioPaletteHeader.Width = collapsed ? 40 : 128;
        StudioToolOptionsGrid.ColumnDefinitions[0].Width = new GridLength(collapsed ? 40 : 128);
        StudioPaletteEditTop.IsVisible = !collapsed;
        StudioPaletteSortTop.IsVisible = !collapsed;
        StudioPalettePresetsTop.IsVisible = !collapsed;
        StudioPaletteOptionsTop.IsVisible = !collapsed;
        StudioPaletteHeaderGrid.ColumnDefinitions = new ColumnDefinitions(collapsed ? "*,24" : "22,22,22,22,*,24");
        Grid.SetColumn(StudioPaletteDockToggle, collapsed ? 1 : 5);
        StudioPaletteDockContent.IsVisible = !collapsed;
        StudioQuickColorShell.IsVisible = !collapsed && _studioUiState.StudioMode && _studioBridge != null;
        StudioPaletteDockToggle.Content = collapsed ? "▶" : "◀";
        StudioPaletteDockToggle.Padding = new Avalonia.Thickness(0);
    }

    private void StudioPaletteDockToggle_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => ApplyStudioPaletteDock(!_studioUiState.PaletteCollapsed);

    private void InitializeStudioLayout()
    {
        SizeChanged += (_, _) => UpdateStudioCompactLayout();
        StudioToolRail.SizeChanged += (_, _) => { if (StudioToolRail.Bounds.Width > 0) ResizeStudioToolbar(StudioToolRail.Bounds.Width); };
        MainColumns.ColumnDefinitions[2].PropertyChanged += (_, e) => {
            if (!_applyingStudioLayout && _studioUiState.StudioMode && !_studioUiState.StudioFocus && e.Property == ColumnDefinition.WidthProperty) {
                var width = MainColumns.ColumnDefinitions[2].Width;
                if (width.IsAbsolute && width.Value >= 280) _studioUiState.InspectorWidth = width.Value;
            }
        };
        AddLayoutReset(StudioInspectorSplitter, () => {
            _studioUiState.InspectorWidth = 320;
            MainColumns.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            ApplyStudioPanelLayout(true);
        });
        AddLayoutReset(StudioPaletteSplitter, () => ApplyStudioPaletteDock(false));
        StudioWorkRows.ColumnDefinitions[0].PropertyChanged += (_, e) =>
        {
            if (!_studioUiState.StudioMode || e.Property != ColumnDefinition.WidthProperty) return;
            var width = StudioWorkRows.ColumnDefinitions[0].Width;
            if (!width.IsAbsolute) return;
            bool collapsed = width.Value < 112;
            _studioUiState.PaletteCollapsed = collapsed;
            StudioPaletteHeader.Width = width.Value;
            StudioToolOptionsGrid.ColumnDefinitions[0].Width = width;
            StudioPaletteEditTop.IsVisible = StudioPaletteSortTop.IsVisible = StudioPalettePresetsTop.IsVisible = StudioPaletteOptionsTop.IsVisible = !collapsed;
            StudioPaletteHeaderGrid.ColumnDefinitions = new ColumnDefinitions(collapsed ? "*,24" : "22,22,22,22,*,24");
            Grid.SetColumn(StudioPaletteDockToggle, collapsed ? 1 : 5);
            StudioPaletteDockContent.IsVisible = !collapsed;
        StudioQuickColorShell.IsVisible = !collapsed && _studioUiState.StudioMode && _studioBridge != null;
            StudioPaletteDockToggle.Content = collapsed ? "▶" : "◀";
        };
        AddLayoutReset(StudioToolSplitter, () => ApplyStudioToolbarSide(_studioUiState.ToolbarOnLeft));
        AddLayoutReset(StudioTimelineSplitter, () => {
            StudioWorkRows.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
            _studioUiState.TimelineUserSized = false;
            _studioUiState.TimelineHeight = DefaultStudioTimelineHeight();
            StudioWorkRows.RowDefinitions[3].Height = new GridLength(_studioUiState.TimelineExpanded ? _studioUiState.TimelineHeight : 32);
            ClampStudioTimeline();
        });
        StudioTimelineShell.PropertyChanged += (_, e) => {
            if (e.Property != IsVisibleProperty) return;
            var row = StudioWorkRows.RowDefinitions[3];
            if (StudioTimelineShell.IsVisible) {
                row.MinHeight = _studioUiState.TimelineExpanded ? MinimumStudioTimelineHeight() : 32;
                row.Height = new GridLength(_studioUiState.TimelineExpanded ? _studioUiState.TimelineHeight : 32);
                ClampStudioTimeline();
            } else {
                if (_studioUiState.TimelineExpanded && row.Height.IsAbsolute && row.Height.Value >= MinimumStudioTimelineHeight()) _studioUiState.TimelineHeight = row.Height.Value;
                row.MinHeight = 0;
                row.Height = new GridLength(0);
            }
        };
        StudioTimelineSplitter.PointerReleased += (_, e) =>
        {
            if (!_studioUiState.StudioMode || !_studioUiState.TimelineExpanded || !StudioTimelineShell.IsVisible ||
                e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left) return;
            var height = StudioWorkRows.RowDefinitions[3].Height;
            if (height.IsAbsolute && height.Value >= MinimumStudioTimelineHeight())
            {
                _studioUiState.TimelineUserSized = true;
                _studioUiState.TimelineHeight = height.Value;
            }
        };
        StudioWorkRows.SizeChanged += (_, _) =>
        {
            ApplyResponsiveStudioTimeline();
            ClampStudioTimeline();
        };
        MainColumns.SizeChanged += (_, _) => {
            if (_studioUiState.StudioMode) ApplyStudioPanelLayout(true);
        };
    }

    private double MinimumStudioTimelineHeight()
    {
        double available = StudioWorkRows.Bounds.Height > 0 ? StudioWorkRows.Bounds.Height : Bounds.Height - 128;
        double viewportMinimum = available < 560 ? 112 : available < 720 ? 128 : 152;
        // Native timeline grows only enough to show its compact transport, frame header,
        // and up to seven layer rows. Larger documents keep scrolling instead of
        // stealing more canvas space.
        if (_studioUiState.MatrixLayerCount <= 0) return viewportMinimum;
        double contentMinimum = 20 + 24 + Math.Min(_studioUiState.MatrixLayerCount, 7) * 24;
        return Math.Max(viewportMinimum, contentMinimum);
    }

    private double DefaultStudioTimelineHeight()
    {
        double available = Math.Max(0, Bounds.Height - 128);
        double minimum = MinimumStudioTimelineHeight();
        return Math.Clamp(8 * Math.Round(available * 0.16 / 8), minimum, 224);
    }

    private void ApplyResponsiveStudioTimeline()
    {
        if (!_studioUiState.StudioMode || _studioUiState.TimelineUserSized)
            return;

        _studioUiState.TimelineHeight = DefaultStudioTimelineHeight();
        if (!_studioUiState.TimelineExpanded || !StudioTimelineShell.IsVisible)
            return;
        var row = StudioWorkRows.RowDefinitions[3];
        if (!row.Height.IsAbsolute || Math.Abs(row.Height.Value - _studioUiState.TimelineHeight) >= 4)
            row.Height = new GridLength(_studioUiState.TimelineHeight);
        ClampStudioTimeline();
    }

    private void StudioFrameCollapse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => SetStudioTimelineExpanded(!_studioUiState.TimelineExpanded);

    private void StudioTimelineRestore_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_studioBridge == null && _studioNativeDocument == null) return;
        SetStudioTimelineExpanded(true);
        if (_studioUiState.TimelineVisible) StudioTimelineShell.IsVisible = true;
        _studioInterfaceText = _studioMatrixSignature = "";
        _ = PollStudioAsync();
    }

    private void SetStudioTimelineExpanded(bool expanded)
    {
        var row = StudioWorkRows.RowDefinitions[3];
        if (_studioUiState.TimelineExpanded && row.Height.IsAbsolute && row.Height.Value >= MinimumStudioTimelineHeight())
            _studioUiState.TimelineHeight = row.Height.Value;
        _studioUiState.TimelineExpanded = expanded;
        StudioFrameBody.IsVisible = _studioUiState.TimelineExpanded;
        StudioTimelineSplitter.IsEnabled = _studioUiState.TimelineExpanded;
        StudioFrameCollapseButton.Content = _studioUiState.TimelineExpanded ? "⌃" : "⌄";
        ToolTip.SetTip(StudioFrameCollapseButton, _studioUiState.TimelineExpanded ? "收起时间轴" : "展开时间轴");
        Avalonia.Automation.AutomationProperties.SetName(StudioFrameCollapseButton, _studioUiState.TimelineExpanded ? "收起时间轴" : "展开时间轴");
        StudioTimelineShell.MinHeight = _studioUiState.TimelineExpanded ? MinimumStudioTimelineHeight() : 32;
        row.MinHeight = StudioTimelineShell.IsVisible ? StudioTimelineShell.MinHeight : 0;
        row.Height = new GridLength(StudioTimelineShell.IsVisible ? (_studioUiState.TimelineExpanded ? _studioUiState.TimelineHeight : 32) : 0);
        ClampStudioTimeline();
        if (_studioUiState.TimelineExpanded) {
            _studioInterfaceText = _studioMatrixSignature = "";
            _ = PollStudioAsync();
        }
    }

    private static void AddLayoutReset(GridSplitter divider, Action reset)
    {
        var item = new MenuItem { Header = "恢复区域默认尺寸" };
        item.Click += (_, _) => reset();
        var menu = new ContextMenu();
        menu.Items.Add(item);
        divider.ContextMenu = menu;
    }

    private void ClampStudioTimeline()
    {
        if (!StudioTimelineShell.IsVisible || StudioWorkRows.Bounds.Height <= 0) return;
        var row = StudioWorkRows.RowDefinitions[3];
        double maximum = Math.Max(_studioUiState.TimelineExpanded ? MinimumStudioTimelineHeight() : 32, StudioWorkRows.Bounds.Height - StudioWorkRows.RowDefinitions[0].ActualHeight - 136 - StudioWorkRows.RowDefinitions[4].ActualHeight);
        if (row.Height.IsAbsolute && row.Height.Value > maximum) row.Height = new GridLength(maximum);
    }

    private void ApplyStudioPanelLayout(bool studio)
    {
        _applyingStudioLayout = true;
        try {
            bool visible = studio && StudioDocumentTabs.Children.Count > 0 && !_studioUiState.StudioFocus && (!IsStudioPreviewFloating || StudioInspectorAuxiliaryOpen);
            double availableWidth = Math.Max(0, MainColumns.Bounds.Width);
            // Keep the editor and inspector inside the available width on compact windows.
            double editorMinWidth = availableWidth > 1120 ? 480 : availableWidth > 880 ? 400 : 336;
            MainColumns.ColumnDefinitions[0].MinWidth = studio ? editorMinWidth : 0;
            var inspector = MainColumns.ColumnDefinitions[2];
            double inspectorMinWidth = availableWidth > 880 ? 296 : 280;
            inspector.MinWidth = visible ? inspectorMinWidth : 0;
            inspector.MaxWidth = visible
                ? Math.Max(inspectorMinWidth, Math.Min(560, availableWidth - editorMinWidth - 16))
                : double.PositiveInfinity;
            double inspectorWidth = Math.Clamp(_studioUiState.InspectorWidth, inspector.MinWidth, inspector.MaxWidth);
            inspector.Width = new GridLength(studio ? (visible ? inspectorWidth : 0) : 296);
            MainColumns.ColumnDefinitions[1].Width = new GridLength(studio ? (visible ? 16 : 0) : 24);
            StudioInspectorSplitter.IsVisible = visible;
        } finally { _applyingStudioLayout = false; }
    }
}
