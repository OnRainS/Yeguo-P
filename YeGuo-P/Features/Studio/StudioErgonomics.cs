using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private readonly HashSet<long> _studioViewedDocuments = new();
    private int _studioViewChangeSerial;

    private static Control StudioToolGlyph(string tool, bool hasGroup)
    {
        // Keep the original 16px LibreSprite glyph centered in the 28px hit target.
        var glyph = new Grid { Width = 28, Height = 28 };
        var icon = StudioIcons.Image("tool:" + tool, 16);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        glyph.Children.Add(icon);
        if (hasGroup) glyph.Children.Add(new Avalonia.Controls.Shapes.Path {
            Data = Avalonia.Media.Geometry.Parse("M 0,4 L 4,4 L 4,0 Z"), Fill = Avalonia.Media.Brushes.DimGray, Width = 4, Height = 4,
            Stretch = Avalonia.Media.Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Margin = new Thickness(0, 0, 1, 1)
        });
        return glyph;
    }

    private void StudioToolGroup_Click(object? sender, RoutedEventArgs e)
    {
        if (StudioToolGroupButton.Tag is not string tool || !_studioToolButtons.TryGetValue(tool, out var button)) return;
        StudioToolGroupButton.ContextMenu?.Close();
        var menu = new ContextMenu();
        foreach (var entry in _studioToolButtons) {
            if (!ReferenceEquals(entry.Value, button)) continue;
            string id = entry.Key;
            var item = new MenuItem { Header = StudioToolLabel(id), Icon = StudioIcons.Image("tool:" + id, 16) };
            item.Click += async (_, _) => await StudioCommandAsync("tool", id);
            menu.Items.Add(item);
        }
        StudioToolGroupButton.ContextMenu = menu;
        menu.Open(StudioToolGroupButton);
    }

    private void StudioFramePreview_Click(object? sender, RoutedEventArgs e)
    {
        _studioInterfaceText = "";
        _ = PollStudioAsync();
    }

    private void QueueStudioInitialView(LibreSpriteBridge bridge, JsonElement root)
    {
        long id = root.GetProperty("documentId").GetInt64();
        if (id <= 0 || !_studioViewedDocuments.Add(id)) return;
        int serial = _studioViewChangeSerial;
        Dispatcher.UIThread.Post(async () => {
            try {
                // Let the inspector and timeline complete layout and the native host resize.
                await Task.Delay(180);
                if (_studioBridge != bridge) return;
                using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
                if (current.RootElement.GetProperty("documentId").GetInt64() != id) {
                    _studioViewedDocuments.Remove(id);
                    return;
                }
                if (serial != _studioViewChangeSerial || !StudioCanvasWorkspace.IsVisible) return;
                await FitStudioViewportAsync(bridge);
            } catch (Exception ex) {
                if (_studioBridge == bridge) SetStudioStatusMessage("视图调整未完成：" + ex.Message);
            }
        }, DispatcherPriority.Background);
    }

    private async Task FitStudioViewportAsync(LibreSpriteBridge bridge)
    {
        using var state = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
        var root = state.RootElement;
        long id = root.GetProperty("documentId").GetInt64();
        // The native fit uses the engine UI viewport, which may be smaller than the
        // hosted canvas. Use the actual host size and whole pixel multiples instead.
        var sprite = root.GetProperty("sprite");
        int width = sprite.GetProperty("width").GetInt32(), height = sprite.GetProperty("height").GetInt32();
        if (width <= 0 || height <= 0) return;
        double fit = Math.Min((StudioEditorSlot.Bounds.Width * RenderScaling - 32) / width,
                              (StudioEditorSlot.Bounds.Height * RenderScaling - 32) / height);
        double scale = fit >= 1 ? Math.Min(64, Math.Floor(fit)) : fit >= .5 ? .5 : fit >= .25 ? .25 : .125;
        // Native fit centers the sprite; the numeric zoom then keeps that center.
        await bridge.SendAsync("zoom", "fit");
        if (_studioBridge != bridge) return;
        using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
        if (current.RootElement.GetProperty("documentId").GetInt64() != id) return;
        await bridge.SendAsync("zoom", (scale * 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_studioBridge == bridge)
            await bridge.SendAsync("view-center");
    }

    private void UpdateStudioCompactLayout()
    {
        if (Bounds.Height <= 0 || Bounds.Width <= 0) return;
        // Do not auto-collapse the native-style eight-column palette when resizing.
        // LibreSprite keeps the color bar accessible; collapsing is an explicit user action.
        bool compactWidth = Bounds.Width < 1040;
        if (compactWidth != _studioUiState.CompactWidth) {
            _studioUiState.CompactWidth = compactWidth;
            if (_studioUiState.StudioMode) {
                AppHeaderRows.ColumnDefinitions[0].Width = new GridLength(compactWidth ? 136 : 160);
                StudioWindowCaption.IsVisible = false;
                StudioToolName.MinWidth = compactWidth ? 64 : 72;
                StudioBrushSize.Width = compactWidth ? 72 : 88;
                StudioInkOpacity.Width = compactWidth ? 72 : 88;
                StudioToolGroupButton.Content = compactWidth ? "同组 ▾" : "同组工具 ▾";
                StudioFrameCommandRow.ColumnSpacing = compactWidth ? 4 : 8;
                StudioFrameNavigation.Spacing = compactWidth ? 4 : 8;
                StudioFrame.Width = compactWidth ? 64 : 80;
                StudioAddFrame.Content = compactWidth ? "＋" : "加帧";
                StudioAddFrame.Width = compactWidth ? 32 : double.NaN;
                StudioAddFrame.Padding = compactWidth ? new Thickness(0) : new Thickness(8, 0);
                StudioDeleteFrame.Content = compactWidth ? "−" : "删除帧";
                StudioDeleteFrame.Width = compactWidth ? 32 : double.NaN;
                StudioDeleteFrame.Padding = compactWidth ? new Thickness(0) : new Thickness(8, 0);
                StudioFrameInfo.MinWidth = compactWidth ? 48 : 72;
                StudioFrameDurationPanel.ColumnSpacing = compactWidth ? 4 : 8;
                StudioFrameDurationPanel.ColumnDefinitions[1].Width = new GridLength(compactWidth ? 64 : 80);
            }
        }
        // LibreSprite keeps the lower color selector visible at every window height.
        // Never collapse it automatically when resizing; only user action changes it.
    }

    private void ResetStudioPanelSizes()
    {
        _studioUiState.InspectorWidth = 320;
        MainColumns.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        ApplyStudioToolbarSide(_studioUiState.ToolbarOnLeft);
        ApplyStudioPaletteDock(false);
        _studioUiState.TimelineExpanded = true;
        _studioUiState.TimelineUserSized = false;
        _studioUiState.TimelineHeight = DefaultStudioTimelineHeight();
        StudioFrameBody.IsVisible = true;
        StudioTimelineSplitter.IsEnabled = true;
        StudioFrameCollapseButton.Content = "⌃";
        ToolTip.SetTip(StudioFrameCollapseButton, "收起时间轴");
        Avalonia.Automation.AutomationProperties.SetName(StudioFrameCollapseButton, "收起时间轴");
        // Restore the responsive timeline size rather than the old fixed 352px default.
        double timelineMinimum = MinimumStudioTimelineHeight();
        StudioTimelineShell.MinHeight = timelineMinimum;
        StudioWorkRows.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
        StudioWorkRows.RowDefinitions[3].MinHeight = StudioTimelineShell.IsVisible ? timelineMinimum : 0;
        StudioWorkRows.RowDefinitions[3].Height = new GridLength(StudioTimelineShell.IsVisible ? _studioUiState.TimelineHeight : 0);
        ClampStudioTimeline();
        StudioFramePreviewToggle.IsChecked = false;
        StudioQuickColorExpander.IsExpanded = true;
        _studioInterfaceText = _studioMatrixSignature = "";
    }
}
