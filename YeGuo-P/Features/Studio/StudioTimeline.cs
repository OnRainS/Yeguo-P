using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private readonly Dictionary<string,(int Token,bool Enabled)> _studioNamedCommands = new(StringComparer.Ordinal);
    private readonly Dictionary<int,Button> _studioFrameButtons = new();
    private string _studioFrameSignature="";
    private bool _studioWasPlaying;
    private int _studioFrameDragSource, _studioFrameDragTarget;
    private Point _studioFrameDragStart;
    private bool _studioFrameDragging;
    private bool _studioFramePressedShift;
    private DateTime _studioFrameLastAutoScrollUtc = DateTime.MinValue;
    private int _studioFrameRangeAnchor;
    private (int First, int Last)? _studioSelectedFrameRange;
    private string _studioTagSignature = "";
    private int _studioTagDragIndex = -1, _studioTagDragFrom, _studioTagDragTo, _studioTagDragMode;
    private int _studioTagPreviewFrom, _studioTagPreviewTo;
    private Point _studioTagDragStart;
    private const double StudioFrameCellWidth = 72.0;
    private bool _studioSyncingTagScroll;
    private async Task RunStudioNamedCommandAsync(string id)
    {
        if (await TryRunStudioFilterCommandAsync(id)) return;
        if (TryRunYeGuoNativeNamedCommand(id)) return;
        if (id == "CloseFile") { await CloseStudioDocumentAsync(); return; }
        if (id == "CloseAllFiles") { await CloseStudioDocumentAsync(all: true); return; }
        if (id == "KeyboardShortcuts") { await ShowStudioShortcutEditorAsync(); return; }
        if (id == "Options") { await ShowStudioPreferencesAsync(); return; }
        if (id == "LayerProperties") { await ShowStudioLayerPropertiesAsync(); return; }
        if (id == "FrameProperties") { await ShowStudioFramePropertiesAsync(); return; }
        if (id == "PaletteEditor") { await ShowStudioPaletteEditorAsync(); return; }
        if (id == "PaletteSize") { await ShowStudioPaletteSizeAsync(); return; }
        if (id == "ColorQuantization") { await ShowStudioPaletteQuantizationAsync(); return; }
        if (id == "LoadPalette") { await LoadStudioPaletteFileAsync(); return; }
        if (id == "SavePalette") { await SaveStudioPaletteFileAsync(); return; }
        if (id == "SpriteSize") { await ShowStudioSpriteSizeAsync(); return; }
        if (id == "CanvasSize") { await ShowStudioCanvasSizeAsync(); return; }
        if (!_studioNamedCommands.TryGetValue(id,out var command) || !command.Enabled) {
            LibreSpriteStatus.Text="当前状态暂不能执行此操作，请检查所选图层或帧。"; return;
        }
        await StudioCommandAsync("menu",command.Token.ToString(CultureInfo.InvariantCulture));
    }
    private async void StudioNamedCommand_Click(object? sender,RoutedEventArgs e) => await RunStudioNamedCommandAsync((sender as Button)?.Tag?.ToString() ?? "");
    private async void StudioZoom_Click(object? sender,RoutedEventArgs e)
    {
        string value=(sender as Button)?.Tag?.ToString() ?? "100";
        await StudioCommandAsync("zoom",value);
    }
    private async void StudioLayerOpacity_Changed(object? sender,NumericUpDownValueChangedEventArgs e)
    {
        if (!_studioUiSync && _studioBridge!=null) await StudioCommandAsync("layer-opacity",((int)Math.Round((double)(e.NewValue ?? 100)*255/100)).ToString(CultureInfo.InvariantCulture));
    }
    private async void StudioFrameDuration_Changed(object? sender,NumericUpDownValueChangedEventArgs e)
    { if (!_studioUiSync && (_studioBridge!=null || _studioNativeDocument!=null)) await StudioCommandAsync("frame-duration",((int)(e.NewValue ?? 100)).ToString(CultureInfo.InvariantCulture)); }
    private int StudioFrameAtPoint(Point point)
    {
        foreach (var (index, button) in _studioFrameButtons)
            if (button.Bounds.Contains(point)) return index;
        return 0;
    }

    private void StudioFrameButton_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not int source ||
            !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            return;
        _studioFrameDragSource = _studioFrameDragTarget = source;
        _studioFrameDragStart = e.GetPosition(StudioFrameStrip);
        _studioFrameDragging = false;
        _studioFramePressedShift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        e.Pointer.Capture(button);
        SetStudioStatusMessage($"拖动移动整帧：第 {source} 帧；Ctrl 复制，Shift 选择范围。", 2000);
        e.Handled = true;
    }

    private void StudioFrameAutoScroll(PointerEventArgs e)
    {
        if ((DateTime.UtcNow - _studioFrameLastAutoScrollUtc).TotalMilliseconds < 35)
            return;
        var scroll = StudioFrameStripScroll;
        if (scroll.Viewport.Width <= 0) return;
        double x = e.GetPosition(scroll).X;
        double delta = x < 28 ? -24 : x > scroll.Viewport.Width - 28 ? 24 : 0;
        if (delta == 0) return;
        double target = Math.Clamp(scroll.Offset.X + delta, 0,
            Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width));
        if (target != scroll.Offset.X)
        {
            scroll.Offset = new Vector(target, scroll.Offset.Y);
            _studioFrameLastAutoScrollUtc = DateTime.UtcNow;
        }
    }

    private void StudioFrameButton_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_studioFrameDragSource <= 0 || sender is not Button button || e.Pointer.Captured != button)
            return;
        Point point = e.GetPosition(StudioFrameStrip);
        if (!_studioFrameDragging)
        {
            Vector delta = point - _studioFrameDragStart;
            if (delta.Length < 6) return;
            _studioFrameDragging = true;
            button.Opacity = 0.65;
        }
        StudioFrameAutoScroll(e);
        point = e.GetPosition(StudioFrameStrip);
        _studioFrameDragTarget = StudioFrameAtPoint(point);
        foreach (var (index, candidate) in _studioFrameButtons)
            candidate.BorderThickness = new Thickness(index == _studioFrameDragTarget ? 2 : 1);
        e.Handled = true;
    }

    private async void StudioFrameButton_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_studioFrameDragSource <= 0 || sender is not Button button || e.Pointer.Captured != button)
            return;
        int source = _studioFrameDragSource;
        int target = StudioFrameAtPoint(e.GetPosition(StudioFrameStrip));
        bool dragging = _studioFrameDragging;
        bool shift = _studioFramePressedShift;
        bool copy = (e.KeyModifiers & KeyModifiers.Control) != 0;
        _studioFrameDragSource = _studioFrameDragTarget = 0;
        _studioFrameDragging = _studioFramePressedShift = false;
        button.Opacity = 1;
        e.Pointer.Capture(null);
        foreach (var candidate in _studioFrameButtons.Values)
            candidate.BorderThickness = new Thickness(1);
        e.Handled = true;

        bool before = _studioFrameButtons.TryGetValue(target, out var buttonAtTarget) &&
            e.GetPosition(buttonAtTarget).X < buttonAtTarget.Bounds.Width / 2;
        var decision = StudioInteractionLogic.ResolveFrameRelease(
            source,
            target,
            _studioFrameRangeAnchor,
            shift,
            dragging,
            copy,
            _studioNativeRangeType,
            _studioSelectedFrameRange,
            before);

        switch (decision.Action)
        {
            case StudioInteractionLogic.FrameReleaseAction.Cancel:
                SetStudioStatusMessage("拖动在帧条外结束，已取消整帧移动。");
                return;

            case StudioInteractionLogic.FrameReleaseAction.SelectRange:
                _studioFrameRangeAnchor = decision.Anchor;
                await StudioCommandAsync("frame-range", $"{decision.First} {decision.Last}");
                return;

            case StudioInteractionLogic.FrameReleaseAction.NoOp:
                return;

            case StudioInteractionLogic.FrameReleaseAction.Transfer:
                bool succeeded = await StudioCommandAsync(
                    "frame-range-transfer",
                    $"{decision.First} {decision.Last} {decision.Target} " +
                    $"{(decision.Copy ? 1 : 0)} {(decision.Before ? 1 : 0)}");
                if (succeeded)
                {
                    _studioFrameRangeAnchor = decision.Anchor;
                    SetStudioStatusMessage(decision.Copy
                        ? $"已复制第 {decision.First}–{decision.Last} 帧。"
                        : $"已移动第 {decision.First}–{decision.Last} 帧。");
                }
                return;
        }
    }

    private void StudioFrameButton_CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _studioFrameDragSource = _studioFrameDragTarget = 0;
        _studioFrameDragging = _studioFramePressedShift = false;
        if (sender is Button button) button.Opacity = 1;
        foreach (var candidate in _studioFrameButtons.Values)
            candidate.BorderThickness = new Thickness(1);
    }
    private static int StudioTagFrameDelta(double pixels) =>
        StudioInteractionLogic.TagFrameDelta(pixels, StudioFrameCellWidth);

    private (int From, int To) StudioTagRangeForDelta(int delta) =>
        StudioInteractionLogic.MoveTagRange(
            _studioTagDragFrom, _studioTagDragTo, delta,
            _studioTagDragMode, _studioUiState.TagFrameCount);

    private void PositionStudioTagRow(Grid row, int from, int to)
    {
        var visibleRange = StudioInteractionLogic.VisibleTagRange(
            from, to, _studioUiState.TagPageStart, pageSize: 100);
        if (visibleRange is not { } visible)
        {
            row.IsVisible = false;
            return;
        }
        row.IsVisible = true;
        Canvas.SetLeft(row, (visible.From - _studioUiState.TagPageStart) * StudioFrameCellWidth);
        row.Width = Math.Max(StudioFrameCellWidth,
            (visible.To - visible.From + 1) * StudioFrameCellWidth);
    }

    private void StudioFrameStripScroll_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_studioSyncingTagScroll) return;
        _studioSyncingTagScroll = true;
        StudioTagStripScroll.Offset = new Vector(StudioFrameStripScroll.Offset.X, 0);
        _studioSyncingTagScroll = false;
    }

    private void StudioTagStripScroll_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_studioSyncingTagScroll) return;
        _studioSyncingTagScroll = true;
        StudioFrameStripScroll.Offset = new Vector(StudioTagStripScroll.Offset.X, StudioFrameStripScroll.Offset.Y);
        _studioSyncingTagScroll = false;
    }

    private void StudioTagPart_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || control.Tag is not ValueTuple<int, int, int, int> info) return;
        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed) return;
        (_studioTagDragIndex, _studioTagDragFrom, _studioTagDragTo, _studioTagDragMode) = info;
        _studioTagPreviewFrom = _studioTagDragFrom;
        _studioTagPreviewTo = _studioTagDragTo;
        _studioTagDragStart = e.GetPosition(StudioTagStrip);
        e.Pointer.Capture(control);
        control.Opacity = 0.7;
        SetStudioStatusMessage($"动画标签 {_studioTagDragFrom}–{_studioTagDragTo}：拖动调整范围。", 2000);
        e.Handled = true;
    }

    private void StudioTagPart_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_studioTagDragIndex < 0 || sender is not Control control || e.Pointer.Captured != control) return;
        int delta = StudioTagFrameDelta(e.GetPosition(StudioTagStrip).X - _studioTagDragStart.X);
        (_studioTagPreviewFrom, _studioTagPreviewTo) = StudioTagRangeForDelta(delta);
        if (control.Parent is Grid row) PositionStudioTagRow(row, _studioTagPreviewFrom, _studioTagPreviewTo);
        SetStudioStatusMessage($"动画标签范围：{_studioTagPreviewFrom}–{_studioTagPreviewTo}", 1200);
        e.Handled = true;
    }

    private async void StudioTagPart_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_studioTagDragIndex < 0 || sender is not Control control || e.Pointer.Captured != control) return;
        int index = _studioTagDragIndex, from = _studioTagPreviewFrom, to = _studioTagPreviewTo;
        e.Pointer.Capture(null);
        control.Opacity = 1;
        _studioTagDragIndex = -1;
        e.Handled = true;
        if (from == _studioTagDragFrom && to == _studioTagDragTo) return;
        bool succeeded = await StudioCommandAsync("tag-range", $"{index} {from} {to}");
        if (succeeded) SetStudioStatusMessage($"已调整动画标签范围：{from}–{to}。");
    }

    private Border StudioTagDragPart(string text, int index, int from, int to, int mode, bool center = false)
    {
        var part = new Border
        {
            Tag = (index, from, to, mode),
            Height = 28,
            MinWidth = center ? 0 : 24,
            Padding = new Thickness(center ? 8 : 4, 0),
            Background = Brush(center ? "#EEF2F7" : "#E2E8F0"),
            BorderBrush = Brush("#CBD5E1"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = new TextBlock
            {
                Text = text,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        part.AddHandler(PointerPressedEvent, StudioTagPart_PointerPressed, RoutingStrategies.Tunnel, true);
        part.AddHandler(PointerMovedEvent, StudioTagPart_PointerMoved, RoutingStrategies.Tunnel, true);
        part.AddHandler(PointerReleasedEvent, StudioTagPart_PointerReleased, RoutingStrategies.Tunnel, true);
        ToolTip.SetTip(part, mode < 0 ? "拖动调整标签起始帧" : mode > 0 ? "拖动调整标签结束帧" : "拖动整体平移动画标签范围");
        return part;
    }

    private void ApplyStudioTagsState()
    {
        StudioUiState state = _studioUiState;
        string signature = state.TagFrameCount + ":" + state.TagPageStart + ":" +
            string.Join("|", state.Tags.Select(tag => $"{tag.Index}:{tag.Name}:{tag.From}:{tag.To}"));
        if (signature == _studioTagSignature) return;

        StudioTagStrip.Children.Clear();
        StudioTagStrip.Width = Math.Min(100, Math.Max(1, state.TagFrameCount - state.TagPageStart + 1)) * StudioFrameCellWidth;
        foreach (StudioTagUiItem tag in state.Tags)
        {
            var row = new Grid
            {
                Height = 28,
                ColumnDefinitions = new ColumnDefinitions("24,*,24"),
                Background = Brush("#EEF2F7"),
                ClipToBounds = true
            };
            var left = StudioTagDragPart("‹", tag.Index, tag.From, tag.To, -1);
            var center = StudioTagDragPart($"{tag.Name} · {tag.From}–{tag.To}", tag.Index, tag.From, tag.To, 0, true);
            var right = StudioTagDragPart("›", tag.Index, tag.From, tag.To, 1);
            Grid.SetColumn(left, 0);
            Grid.SetColumn(center, 1);
            Grid.SetColumn(right, 2);
            row.Children.Add(left);
            row.Children.Add(center);
            row.Children.Add(right);
            PositionStudioTagRow(row, tag.From, tag.To);
            StudioTagStrip.Children.Add(row);
        }
        StudioTagStrip.IsVisible = state.Tags.Count > 0;
        StudioTagStripScroll.Offset = new Vector(StudioFrameStripScroll.Offset.X, 0);
        _studioTagSignature = signature;
    }

    private void SyncStudioTags(JsonElement root, int frameCount, int pageStart)
    {
        _studioUiState.TagFrameCount = frameCount;
        _studioUiState.TagPageStart = pageStart;
        _studioUiState.Tags.Clear();
        int index = 0;
        foreach (var tag in root.GetProperty("tags").EnumerateArray())
        {
            _studioUiState.Tags.Add(new StudioTagUiItem(
                index++,
                tag.GetProperty("name").GetString() ?? "标签",
                tag.GetProperty("from").GetInt32(),
                tag.GetProperty("to").GetInt32()));
        }
        ApplyStudioTagsState();
    }
    private void ApplyStudioTimelineState()
    {
        StudioUiState state = _studioUiState;
        StudioTimelineShell.IsVisible = state.TimelineVisible;
        StudioTimelineControls.IsVisible = state.TimelineVisible;
        StudioTimelineControls.IsEnabled = state.TimelineEnabled;
        StudioFrameNavigation.IsVisible = state.TimelineVisible;
        StudioFrameStripScroll.IsVisible = state.FrameStripVisible;
        StudioFramePreviewToggle.IsVisible = false;
        StudioFramePreviewToggle.Background = Brush(StudioFramePreviewToggle.IsChecked == true ? "#252A34" : "#FFFFFF");
        StudioFramePreviewToggle.Foreground = Brush(StudioFramePreviewToggle.IsChecked == true ? "#FFFFFF" : "#303642");
        StudioFrame.IsVisible = state.TimelineVisible;
        StudioFrameDuration.IsVisible = state.TimelineVisible;
        StudioFrameDurationUnit.IsVisible = state.TimelineVisible;
        StudioFrame.Maximum = Math.Max(1, state.FrameCount);
        StudioFrame.Value = Math.Clamp(state.Frame, 1, Math.Max(1, state.FrameCount));
        StudioZoomValue.Content = state.ZoomPercent + "%";
        if (_studioWasPlaying != state.Playing)
        {
            StudioPlayFrame.Content = StudioIcons.Image(state.Playing ? "part:ani_stop" : "part:ani_play", 20);
            _studioWasPlaying = state.Playing;
        }
        StudioPlayFrame.IsEnabled = state.CanPlay;
        StudioDeleteFrame.IsEnabled = state.CanDeleteFrame;
        StudioFirstFrame.IsEnabled = StudioPreviousFrame.IsEnabled = state.CanPreviousFrame;
        StudioLastFrame.IsEnabled = StudioNextFrame.IsEnabled = state.CanNextFrame;
        StudioFrameInfo.Text = state.FrameInfoText;
        StudioFrameDuration.Value = state.FrameDurationMs;
        ToolTip.SetTip(StudioPlayFrame, state.MultiFrame ? (state.Playing ? "停止动画 · Enter" : "播放动画 · Enter") : "添加第 2 帧后可播放动画");
        ToolTip.SetTip(StudioDeleteFrame, state.MultiFrame ? $"删除当前第 {state.Frame} 帧；删除后可用 Ctrl+Z 撤销" : "至少需要保留 1 帧");
        ToolTip.SetTip(StudioFrameInfo, state.MultiFrame ? "点击时间轴帧格直接选择；更多命令在右上角菜单。" : "当前为单帧素材；通过右上角菜单新建帧。");
    }

    private void ApplyStudioFrameStripState()
    {
        StudioUiState state = _studioUiState;
        string signature = state.FrameCount + ":" + state.FramePageStart;
        if (signature != _studioFrameSignature)
        {
            StudioFrameStrip.Children.Clear();
            _studioFrameButtons.Clear();
            foreach (StudioFrameUiItem item in state.Frames)
            {
                int target = item.Index;
                var button = new Button
                {
                    Tag = target,
                    Width = StudioFrameCellWidth,
                    MinWidth = StudioFrameCellWidth,
                    Height = 40,
                    MinHeight = 40,
                    Padding = new Thickness(8, 0)
                };
                button.AddHandler(PointerPressedEvent, StudioFrameButton_PointerPressed, RoutingStrategies.Tunnel, true);
                button.AddHandler(PointerMovedEvent, StudioFrameButton_PointerMoved, RoutingStrategies.Tunnel, true);
                button.AddHandler(PointerReleasedEvent, StudioFrameButton_PointerReleased, RoutingStrategies.Tunnel, true);
                button.PointerCaptureLost += StudioFrameButton_CaptureLost;
                _studioFrameButtons[target] = button;
                StudioFrameStrip.Children.Add(button);
            }
            if (state.FrameCount > 100)
                StudioFrameStrip.Children.Add(new TextBlock
                {
                    Text = $"显示 {state.FramePageStart}–{state.FramePageEnd} 帧；通过「帧」菜单跳转",
                    VerticalAlignment = VerticalAlignment.Center
                });
            _studioFrameSignature = signature;
        }

        foreach (StudioFrameUiItem item in state.Frames)
        {
            if (!_studioFrameButtons.TryGetValue(item.Index, out var button)) continue;
            var label = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            label.Children.Add(StudioIcons.Image(
                item.HasContent ? "part:timeline_keyframe_normal" : "part:timeline_empty_frame_normal", 24));
            label.Children.Add(new TextBlock
            {
                Text = item.Index.ToString(),
                VerticalAlignment = VerticalAlignment.Center
            });
            button.Content = label;
            ToolTip.SetTip(button,
                $"第 {item.Index} 帧 · {item.DurationMs} ms" +
                (item.HasContent ? " · 此图层有内容" : " · 此图层为空") +
                " · 拖动移动整帧，Ctrl 拖动复制整帧，Shift 选择范围");
            button.Background = Brush(item.IsCurrent ? "#E4EAF2" : item.IsSelected ? "#D7E8FA" : "#FFFFFF");
            button.BorderBrush = Brush(item.IsCurrent || item.IsSelected ? "#607089" : "#E1E5EC");
        }
    }

    private void SyncStudioTimeline(JsonElement root)
    {
        if (root.GetProperty("frames").GetInt32() == 0)
        {
            _studioUiState.TimelineVisible = false;
            _studioUiState.TimelineEnabled = false;
            _studioUiState.FrameStripVisible = false;
            ApplyStudioTimelineState();
            StudioFrameStrip.Children.Clear(); _studioFrameButtons.Clear(); _studioUiState.Frames.Clear();
            StudioTagStrip.Children.Clear(); StudioTagStrip.IsVisible = false;
            _studioFrameSignature = _studioTagSignature = "";
            _studioWasPlaying = false;
            _studioSelectedFrameRange = null;
            _studioFrameRangeAnchor = 0;
            return;
        }
        int count=Math.Max(1,root.GetProperty("frames").GetInt32()), frame=Math.Clamp(root.GetProperty("frame").GetInt32(),1,count);
        bool playing=root.GetProperty("playing").GetBoolean();
        bool multiFrame=count>1;
        _studioUiState.TimelineVisible = true;
        _studioUiState.TimelineEnabled = true;
        _studioUiState.FrameCount = count;
        _studioUiState.Frame = frame;
        _studioUiState.ZoomPercent = root.GetProperty("zoom").GetInt32();
        _studioUiState.Playing = playing;
        _studioUiState.MultiFrame = multiFrame;
        _studioUiState.FrameStripVisible = multiFrame && StudioFramePreviewToggle.IsChecked == true;
        _studioUiState.CanPlay = multiFrame && (IsYeGuoNativeCanvasMode || (_studioNamedCommands.TryGetValue("PlayAnimation",out var play) && play.Enabled));
        _studioUiState.CanDeleteFrame = multiFrame && (IsYeGuoNativeCanvasMode || (_studioNamedCommands.TryGetValue("RemoveFrame",out var removeFrame) && removeFrame.Enabled));
        _studioUiState.CanPreviousFrame = frame > 1;
        _studioUiState.CanNextFrame = frame < count;
        var durations=root.GetProperty("durations");
        int duration=durations.GetArrayLength()>=frame ? durations[frame-1].GetInt32() : 100;
        _studioNativeRangeType = root.TryGetProperty("rangeType", out var rangeKind) ? rangeKind.GetInt32() : 0;
        var selectedRange = root.TryGetProperty("range", out var rangeValue) ? rangeValue : default;
        _studioSelectedFrameRange = _studioNativeRangeType == 2 &&
            selectedRange.ValueKind == JsonValueKind.Array && selectedRange.GetArrayLength() == 4
            ? (Math.Min(selectedRange[1].GetInt32(), selectedRange[3].GetInt32()),
                Math.Max(selectedRange[1].GetInt32(), selectedRange[3].GetInt32())) : null;
        int selectedCels = selectedRange.ValueKind == JsonValueKind.Array && selectedRange.GetArrayLength() == 4
            ? Math.Max(0, selectedRange[2].GetInt32() - selectedRange[0].GetInt32() + 1)
                * Math.Max(0, selectedRange[3].GetInt32() - selectedRange[1].GetInt32() + 1)
            : 0;
        _studioUiState.FrameDurationMs = duration;
        _studioUiState.FrameInfoText = $"{frame} / {count} 帧" +
            (_studioSelectedFrameRange is { } selectedFrames && selectedFrames.Last > selectedFrames.First
                ? $" · 已选 {selectedFrames.Last - selectedFrames.First + 1} 帧"
                : selectedCels > 1 && _studioNativeRangeType == 1 ? $" · 已选 {selectedCels} 格" : "");
        ApplyStudioTimelineState();
        int start=((frame-1)/100)*100+1, end=Math.Min(count,start+99);
        SyncStudioTags(root, count, start);
        var cels=root.GetProperty("cels");
        _studioUiState.FramePageStart = start;
        _studioUiState.FramePageEnd = end;
        _studioUiState.Frames.Clear();
        for (int i=start;i<=end;i++)
        {
            bool content = cels.GetArrayLength() >= i && cels[i-1].GetBoolean();
            int frameDuration = durations.GetArrayLength() >= i ? durations[i-1].GetInt32() : 100;
            bool inSelection = _studioSelectedFrameRange is { } range &&
                               i >= range.First && i <= range.Last;
            _studioUiState.Frames.Add(new StudioFrameUiItem(
                i, content, frameDuration, i == frame, inSelection));
        }
        ApplyStudioFrameStripState();
    }
}
