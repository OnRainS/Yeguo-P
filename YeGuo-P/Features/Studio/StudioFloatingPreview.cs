using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    // The actual preview controls is moved, never duplicated. This preserves
    // native preview playback, try-on controls, image sources, zoom and pointer handlers.
    private Window? _studioFloatingPreviewWindow;
    private Grid? _studioPreviewDockHost;
    private Grid? _studioPreviewFloatingHost;
    private Button? _studioFloatingNativeButton;
    private Button? _studioFloatingTryOnButton;
    private bool _studioOwnerIsClosing;
    private double _studioFloatingPreviewWidth = 320;
    private double _studioFloatingPreviewHeight = 384;
    private PixelPoint? _studioFloatingPreviewPosition;

    private bool IsStudioPreviewFloating => _studioFloatingPreviewWindow != null;
    private bool StudioInspectorAuxiliaryOpen => _studioUiState.InspectorTab is "layers" or "colors" or "properties";

    private void StudioFloatPreview_Click(object? sender, RoutedEventArgs e)
    {
        if (!_studioUiState.StudioMode)
            return;
        // A deliberate user toggle always wins over automatic first-document behavior.
        if (IsStudioPreviewFloating)
        {
            DockStudioPreview();
            return;
        }
        FloatStudioPreview();
    }

    private void FloatStudioPreview()
    {
        if (!_studioUiState.StudioMode || IsStudioPreviewFloating)
            return;
        if (StudioTryOnPreviewGrid.Parent is not Grid dockHost || StudioNativePreviewView.Parent != dockHost)
            return;

        _studioUiState.FloatingPreviewMode = _studioUiState.InspectorTab == "preview" ? "preview" : "native-preview";
        _studioPreviewDockHost = dockHost;

        var floatingHost = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 8
        };
        _studioPreviewFloatingHost = floatingHost;

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _studioFloatingNativeButton = new Button { Content = "画布预览", MinHeight = 32, Padding = new Thickness(8, 0) };
        _studioFloatingTryOnButton = new Button { Content = "人物试穿", MinHeight = 32, Padding = new Thickness(8, 0) };
        _studioFloatingNativeButton.Click += (_, _) => SelectStudioInspector("native-preview");
        _studioFloatingTryOnButton.Click += (_, _) => SelectStudioInspector("preview");
        modes.Children.Add(_studioFloatingNativeButton);
        modes.Children.Add(_studioFloatingTryOnButton);
        header.Children.Add(modes);

        var dockButton = new Button
        {
            Content = "停靠 ↙",
            MinHeight = 32,
            Padding = new Thickness(8, 0),
        };
        ToolTip.SetTip(dockButton, "将预览窗口放回 YeGuo 右侧面板");
        dockButton.Click += (_, _) => DockStudioPreview();
        Grid.SetColumn(dockButton, 1);
        header.Children.Add(dockButton);
        floatingHost.Children.Add(header);

        foreach (var preview in new Control[] { StudioNativePreviewView, StudioTryOnPreviewGrid })
        {
            dockHost.Children.Remove(preview);
            Grid.SetRow(preview, 1);
            floatingHost.Children.Add(preview);
        }
        StudioTryOnPreviewGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        PreviewStageBorder.Height = double.NaN;
        // The corner controls overlay the stage; keep the actor centered in the full viewport.
        ActorViewport.SizeChanged += FloatingActorViewport_SizeChanged;

        var floatingWindow = new Window
        {
            Title = "YeGuo P · 预览",
            Width = _studioFloatingPreviewWidth,
            Height = _studioFloatingPreviewHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            MinWidth = 320,
            MinHeight = 320,
            CanResize = true,
            WindowDecorations = Avalonia.Controls.WindowDecorations.Full,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.Parse("#F4F5F7")),
            Content = new Border
            {
                Padding = new Thickness(8),
                Background = new SolidColorBrush(Color.Parse("#FFFFFF")),
                CornerRadius = new CornerRadius(16),
                Child = floatingHost
            }
        };
        DialogUiStyles.Apply(floatingWindow, compactButtons: true);
        // LibreSprite keeps its Preview window out of the editing focus area.
        // Do not center this dialog over a small sprite at 100% zoom.
        // Keep the floating preview in the unused right-hand canvas area, not
        // over the tool rail. The native toolbar stays reachable while previewing.
        double toolRailReservation = StudioCanvasWorkspace.IsVisible && !_studioUiState.ToolbarOnLeft
            ? Math.Max(56, StudioCanvasWorkspace.ColumnDefinitions[4].ActualWidth) + 8
            : 0;
        double previewLeft = Math.Max(8,
            ClientSize.Width - _studioFloatingPreviewWidth - 24 - toolRailReservation);
        double previewTopOffset = Math.Min(168, Math.Max(88, ClientSize.Height * 0.2));
        int previewTop = Position.Y + (int)Math.Round(previewTopOffset * RenderScaling);
        if (_studioFloatingPreviewPosition is null)
        {
            // Fit the default preview between the tool-options row and timeline.
            // On shorter windows, shrink it instead of covering playback controls.
            double availableHeight = ClientSize.Height - previewTopOffset - 24;
            if (StudioTimelineShell.IsVisible)
            {
                PixelPoint timelineTop = StudioTimelineShell.PointToScreen(new Point(0, 0));
                availableHeight = (timelineTop.Y - previewTop - 12 * RenderScaling) / RenderScaling;
            }
            floatingWindow.Height = Math.Max(320, Math.Min(_studioFloatingPreviewHeight, availableHeight));
            // LibreSprite anchors Preview to the bottom-right of the canvas.
            // Keep it above the timeline, never centered over the sprite.
            int bottomY = StudioTimelineShell.IsVisible
                ? StudioTimelineShell.PointToScreen(new Point(0, 0)).Y
                : Position.Y + (int)Math.Round((ClientSize.Height - 48) * RenderScaling);
            previewTop = Math.Max(previewTop,
                bottomY - (int)Math.Round((floatingWindow.Height + 44) * RenderScaling));
        }
        floatingWindow.Position = _studioFloatingPreviewPosition ?? new PixelPoint(
            Position.X + (int)Math.Round(previewLeft * RenderScaling), previewTop);
        _studioFloatingPreviewWindow = floatingWindow;
        floatingWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_studioFloatingPreviewWindow, floatingWindow))
                DockStudioPreviewCore(closeWindow: false);
        };
        floatingWindow.SizeChanged += (_, _) =>
        {
            if (IsStudioPreviewFloating)
            {
                UpdatePreviewStageMetrics();
            }
        };

        SelectStudioInspector(_studioUiState.FloatingPreviewMode);
        ApplyStudioPanelLayout(true);
        InspectorPanel.IsVisible = StudioInspectorAuxiliaryOpen && !_studioUiState.StudioFocus;
        floatingWindow.Show(this);
        UpdateStudioFloatingPreviewControls();
        UpdatePreviewStageMetrics();
    }

    private void FloatingActorViewport_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (IsStudioPreviewFloating && StudioTryOnPreviewGrid.IsVisible)
            UpdatePreviewStageMetrics();
    }

    private void DockStudioPreview() => DockStudioPreviewCore(closeWindow: true);

    private void DockStudioPreviewCore(bool closeWindow)
    {
        Window? window = _studioFloatingPreviewWindow;
        if (window == null)
            return;
        _studioFloatingPreviewWindow = null;
        ActorViewport.SizeChanged -= FloatingActorViewport_SizeChanged;

        StudioTryOnPreviewGrid.RowDefinitions[0].Height = GridLength.Auto;
        StudioNativePreviewView.Height = double.NaN;
        _studioFloatingPreviewWidth = Math.Max(320, window.Width);
        _studioFloatingPreviewHeight = Math.Max(320, window.Height);
        _studioFloatingPreviewPosition = window.Position;

        if (!_studioOwnerIsClosing)
        {
            foreach (var preview in new Control[] { StudioNativePreviewView, StudioTryOnPreviewGrid })
            {
                _studioPreviewFloatingHost?.Children.Remove(preview);
                if (_studioPreviewDockHost != null && !_studioPreviewDockHost.Children.Contains(preview))
                {
                    Grid.SetRow(preview, 1);
                    _studioPreviewDockHost.Children.Add(preview);
                }
            }
        }
        _studioPreviewFloatingHost = null;
        _studioPreviewDockHost = null;
        _studioFloatingNativeButton = null;
        _studioFloatingTryOnButton = null;

        if (closeWindow)
        {
            window.Content = null;
            window.Close();
        }
        if (_studioOwnerIsClosing)
            return;

        if (_studioUiState.StudioMode)
        {
            SelectStudioInspector(StudioInspectorAuxiliaryOpen
                ? _studioUiState.InspectorTab
                : _studioUiState.FloatingPreviewMode);
            ApplyStudioPanelLayout(true);
            InspectorPanel.IsVisible = !_studioUiState.StudioFocus;
        }
        UpdatePreviewStageMetrics();
    }

    private void CloseStudioPreviewForShutdown()
    {
        _studioOwnerIsClosing = true;
        _studioFloatingPreviewWindow?.Close();
        _studioFloatingPreviewWindow = null;
    }

    private void UpdateStudioFloatingPreviewControls()
    {
        bool floating = IsStudioPreviewFloating;
        StudioFloatPreviewButton.Content = floating ? "停靠 ↙" : "浮动 ↗";
        StudioPreviewToggleButton.Content = "▣";
        ToolTip.SetTip(StudioPreviewToggleButton, floating ? "停靠预览窗口" : "打开独立预览窗口");
        Avalonia.Automation.AutomationProperties.SetName(StudioPreviewToggleButton, floating ? "停靠预览窗口" : "打开预览窗口");
        StudioFloatPreviewButton.IsVisible = _studioUiState.StudioMode && !floating;
        if (_studioFloatingNativeButton != null)
        {
            bool selected = _studioUiState.FloatingPreviewMode == "native-preview";
            _studioFloatingNativeButton.Background = Brush(selected ? "#252A34" : "#FFFFFF");
            _studioFloatingNativeButton.Foreground = Brush(selected ? "#FFFFFF" : "#303642");
        }
        if (_studioFloatingTryOnButton != null)
        {
            bool selected = _studioUiState.FloatingPreviewMode == "preview";
            _studioFloatingTryOnButton.Background = Brush(selected ? "#252A34" : "#FFFFFF");
            _studioFloatingTryOnButton.Foreground = Brush(selected ? "#FFFFFF" : "#303642");
        }
    }
}
