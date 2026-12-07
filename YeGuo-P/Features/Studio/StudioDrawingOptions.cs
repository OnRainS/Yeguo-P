using System;
using System.Globalization;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    // Keep the original LibreSprite brush sprite beside the normal ComboBox text;
    // Avalonia cannot reuse an Image control as the selection-presenter content.
    // Glyph bitmaps are shared through the original LibreSprite skin atlas.
    private void SyncStudioBrushShapeIcon()
    {
        int shape = Math.Clamp(StudioBrushShape.SelectedIndex, 0, 2);
        string name = shape switch { 1 => "brush_square", 2 => "brush_line", _ => "brush_circle" };
        var icon = StudioIcons.GetBitmap("part:" + name);
        StudioBrushShapeIcon.Source = icon;
    }
    private void StudioBrushShapeButton_Click(object? sender, RoutedEventArgs e)
    {
        // MenuItem.Icon used the Fluent check column and clipped the tiny 7x8
        // LibreSprite sprites. Use a single explicit 16px image + text row;
        // the selected state is a right-hand check rather than radio bubbles.
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        var names = new[] { "圆形", "方形", "线形" };
        var assets = new[] { "brush_circle", "brush_square", "brush_line" };
        for (int shape = 0; shape < names.Length; shape++)
        {
            int selectedShape = shape;
            var icon = new Image
            {
                Width = 16, Height = 16, Stretch = Avalonia.Media.Stretch.None,
                Source = StudioIcons.GetBitmap("part:" + assets[shape])
            };
            var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = names[shape], MinWidth = 74, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = "✓", IsVisible = StudioBrushShape.SelectedIndex == shape,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            var item = new MenuItem { Header = row };
            Avalonia.Automation.AutomationProperties.SetName(item, names[shape]);
            item.Click += (_, _) => StudioBrushShape.SelectedIndex = selectedShape;
            menu.Items.Add(item);
        }
        // Image brush pattern choices are real native preferences. Only show
        // the selection indicator; the default Fluent radio template added a
        // distracting column of empty grey circles in the submenu.
        var patternMenu = new MenuItem { Header = "图片笔刷图案" };
        var patterns = new[] { "按源图对齐", "按目标位置对齐", "连续绘制图案" };
        for (int pattern = 0; pattern < patterns.Length; pattern++)
        {
            int selectedPattern = pattern;
            var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = patterns[pattern], MinWidth = 116,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = "✓", IsVisible = _studioUiState.BrushPattern == pattern,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            var option = new MenuItem { Header = row };
            Avalonia.Automation.AutomationProperties.SetName(option, patterns[pattern]);
            option.Click += async (_, _) =>
            {
                if (_studioUiSync || _studioBridge == null) return;
                await StudioCommandAsync("setting", "brush-pattern=" + selectedPattern.ToString(CultureInfo.InvariantCulture));
            };
            patternMenu.Items.Add(option);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(patternMenu);
        StudioBrushShapeButton.ContextMenu = menu;
        menu.Open(StudioBrushShapeButton);
    }
    // Ink glyphs are also sourced from the original skin atlas.
    private void SyncStudioInkIcon()
    {
        int index = Math.Clamp(StudioInkType.SelectedIndex, 0, 4);
        string name = index switch
        {
            1 => "ink_alpha_compositing", 2 => "ink_copy_color",
            3 => "ink_lock_alpha", 4 => "ink_shading", _ => "ink_simple"
        };
        ToolTip.SetTip(StudioInkIcon, $"当前笔触：{(StudioInkType.SelectedItem as ComboBoxItem)?.Content} · 点击末尾 ⋯ 切换");
        StudioInkIcon.Source = StudioIcons.GetBitmap("part:" + name);
    }
    private void SyncStudioDrawingOptions(JsonElement root,string tool)
    {
        // Native ContextBar rules are translated once into framework-neutral state.
        bool isPaint = tool is "pencil" or "spray" or "paint_bucket" or "line" or "curve"
            or "rectangle" or "filled_rectangle" or "ellipse" or "filled_ellipse"
            or "contour" or "polygon";
        bool isEffect = tool is "eraser" or "blur" or "jumble";
        bool supportsSelection = tool is "rectangular_marquee" or "elliptical_marquee"
            or "lasso" or "polygonal_lasso" or "magic_wand";
        bool isFlood = tool is "paint_bucket" or "magic_wand";
        bool supportsOpacity = isPaint || isEffect;
        bool isFreehand = tool is "pencil" or "spray" or "eraser" or "blur" or "jumble" or "contour";

        JsonElement nativeSettings = root.GetProperty("settings");
        bool imageBrush = nativeSettings.TryGetProperty("image-brush", out var imageBrushValue) &&
                          imageBrushValue.GetBoolean();

        StudioUiState state = _studioUiState;
        state.MovingPixels = root.TryGetProperty("movingPixels", out var movingPixelsValue) &&
                             movingPixelsValue.GetBoolean();
        state.BrushSizeAvailable = supportsOpacity && !isFlood && !imageBrush;
        state.BrushTypeAvailable = supportsOpacity && (!isFlood || imageBrush);
        state.SupportsInk = isPaint;
        state.InkType = Math.Clamp(nativeSettings.GetProperty("ink").GetInt32(), 0, 4);
        state.ShadeIndices = root.TryGetProperty("shadeIndices", out var shadeValues) &&
                             shadeValues.ValueKind == JsonValueKind.Array
            ? string.Join(" ", shadeValues.EnumerateArray()
                .Select(x => x.GetInt32().ToString(CultureInfo.InvariantCulture)))
            : string.Empty;
        state.OpacityControlsVisible = tool is "eraser" or "blur" or "jumble" ||
                                       (state.SupportsInk && state.InkType is 1 or 3);
        state.AngledBrushVisible = state.BrushTypeAvailable && !imageBrush &&
                                   root.GetProperty("size").GetInt32() > 1 &&
                                   nativeSettings.GetProperty("brush-shape").GetInt32() is 1 or 2;
        state.SymmetryCapable = supportsOpacity || supportsSelection;
        state.SymmetryEnabled = nativeSettings.GetProperty("symmetry-enabled").GetInt32() != 0;
        state.SymmetryFlags = nativeSettings.GetProperty("symmetry-mode").GetInt32();
        if (nativeSettings.TryGetProperty("symmetry-x", out var axisX)) state.SymmetryX = axisX.GetInt32();
        if (nativeSettings.TryGetProperty("symmetry-y", out var axisY)) state.SymmetryY = axisY.GetInt32();
        state.EyedropperOptionsVisible = tool == "eyedropper";
        state.AutoLayerVisible = tool == "move";
        state.SelectionOptionsVisible = supportsSelection && !state.MovingPixels;
        state.EyeChannel = Math.Clamp(nativeSettings.GetProperty("eye-channel").GetInt32(), 0, 9);
        state.EyeSample = Math.Clamp(nativeSettings.GetProperty("eye-sample").GetInt32(), 0, 1);
        state.AutoLayer = nativeSettings.GetProperty("auto-layer").GetInt32() != 0;
        state.SelectionMode = Math.Clamp(nativeSettings.GetProperty("selection-mode").GetInt32(), 0, 2);
        state.SelectionOpaque = nativeSettings.GetProperty("selection-opaque").GetInt32() != 0;
        state.SelectionAutoOpaque = nativeSettings.GetProperty("selection-auto-opaque").GetInt32() != 0;
        // Older bridge builds do not emit or implement this option.
        // Do not let an unavailable tool setting abort document synchronization.
        state.SelectionTransparentColor = nativeSettings.TryGetProperty("selection-transparent-color", out var transparentColor) &&
            transparentColor.ValueKind == JsonValueKind.String ? transparentColor.GetString() ?? "" : "";
        state.SelectionPivot = nativeSettings.GetProperty("pivot-visible").GetInt32() != 0;
        state.PivotPosition = Math.Clamp(nativeSettings.GetProperty("pivot-position").GetInt32(), 0, 8);
        state.SprayOptionsVisible = tool == "spray";
        state.FloodOptionsVisible = isFlood;
        state.BrushPattern = Math.Clamp(nativeSettings.GetProperty("brush-pattern").GetInt32(), 0, 2);
        state.BrushShape = Math.Clamp(nativeSettings.GetProperty("brush-shape").GetInt32(), 0, 2);
        state.BrushAngle = Math.Clamp(nativeSettings.GetProperty("brush-angle").GetInt32(), 0, 180);
        state.SprayWidth = Math.Clamp(nativeSettings.GetProperty("spray-width").GetInt32(), 1, 128);
        state.SpraySpeed = Math.Clamp(nativeSettings.GetProperty("spray-speed").GetInt32(), 1, 100);
        state.FillReference = Math.Clamp(nativeSettings.GetProperty("fill-reference").GetInt32(), 0, 1);
        state.FillGrid = Math.Clamp(nativeSettings.GetProperty("fill-grid").GetInt32(), 0, 2);
        state.RotationAlgorithm = root.GetProperty("rotationAlgorithm").GetInt32() == 1 ? 1 : 0;
        state.TransformHasSelection = root.GetProperty("selection").GetBoolean();
        state.PixelPerfectVisible = isFreehand && supportsOpacity;
        state.PixelPerfect = root.GetProperty("pixelPerfect").GetBoolean();
        state.FillTolerance = root.GetProperty("tolerance").GetInt32();
        state.FillContiguous = root.GetProperty("contiguous").GetBoolean();
        state.PixelGrid = root.GetProperty("pixelGrid").GetBoolean();
        state.OnionSkin = root.GetProperty("onionSkin").GetBoolean();

        ApplyStudioDrawingOptionsState();
    }

    private void ApplyStudioDrawingOptionsState()
    {
        StudioUiState state = _studioUiState;

        StudioTransformOptions.IsVisible = state.MovingPixels;
        StudioBrushSizeLabel.IsVisible = state.BrushSizeAvailable;
        StudioBrushSize.IsVisible = state.BrushSizeAvailable;
        StudioBrushSizeControls.IsVisible = state.BrushSizeAvailable;
        StudioBrushControls.IsVisible = state.BrushSizeAvailable;
        StudioBrushExtraOptions.IsVisible = state.BrushTypeAvailable;
        StudioBrushShapeButton.IsVisible = state.BrushTypeAvailable;

        StudioInkPanel.IsVisible = state.SupportsInk;
        StudioInkMoreButton.IsVisible = false;
        StudioInkType.SelectedIndex = state.InkType;
        SyncStudioInkIcon();

        if (!StudioShadeIndices.IsFocused)
            StudioShadeIndices.Text = state.ShadeIndices;
        StudioShadeTopButton.IsVisible = state.SupportsInk && state.InkType == 4;
        ToolTip.SetTip(StudioShadeTopButton,
            state.ShadeIndices.Length > 0 ? "当前色阶：" + state.ShadeIndices : "明暗色阶");

        StudioOpacityControls.IsVisible = state.OpacityControlsVisible;
        StudioBrushAngleLabel.IsVisible = state.AngledBrushVisible;
        StudioBrushAngle.IsVisible = state.AngledBrushVisible;

        ApplyStudioOptionToggle(StudioSymmetryEnabled, state.SymmetryEnabled);
        StudioSymmetryEnabled.IsVisible = state.SymmetryCapable;
        StudioSymmetryOptions.IsVisible = state.SymmetryCapable && state.SymmetryEnabled;
        ToolTip.SetTip(StudioSymmetryEnabled, state.SymmetryEnabled ? "对称绘画已开启，点击关闭" : "对称绘画已关闭，点击开启");
        ToolTip.SetTip(StudioSymmetryAxisButton, $"当前对称轴：X = {state.SymmetryX}，Y = {state.SymmetryY} · 点击精确设置；也可拖动画布上的控制点");
        StudioSymmetryNone.IsChecked = state.SymmetryFlags == 0;
        StudioSymmetryHorizontal.IsChecked = (state.SymmetryFlags & 1) != 0;
        StudioSymmetryVertical.IsChecked = (state.SymmetryFlags & 2) != 0;
        StudioSymmetryDiagonal45.IsChecked = (state.SymmetryFlags & 4) != 0;
        StudioSymmetryDiagonal135.IsChecked = (state.SymmetryFlags & 8) != 0;
        StudioSymmetryRotate180.IsChecked = state.SymmetryFlags == 16;
        StudioSymmetryRotate90.IsChecked = state.SymmetryFlags == 32;

        StudioEyedropperOptions.IsVisible = state.EyedropperOptionsVisible;
        StudioAutoLayer.IsVisible = state.AutoLayerVisible;
        StudioSelectionOptions.IsVisible = state.SelectionOptionsVisible;
        StudioEyeChannel.SelectedIndex = state.EyeChannel;
        StudioEyeSample.SelectedIndex = state.EyeSample;
        ApplyStudioOptionToggle(StudioAutoLayer, state.AutoLayer);
        StudioSelectionMode.SelectedIndex = state.SelectionMode;
        StudioSelectionReplace.IsChecked = state.SelectionMode == 0;
        StudioSelectionAdd.IsChecked = state.SelectionMode == 1;
        StudioSelectionSubtract.IsChecked = state.SelectionMode == 2;
        SyncStudioSelectionModeIcons();
        ApplyStudioOptionToggle(StudioSelectionOpaque, state.SelectionOpaque);
        ApplyStudioOptionToggle(StudioSelectionAutoOpaque, state.SelectionAutoOpaque);
        StudioSelectionTransparentColor.IsVisible = state.SelectionOptionsVisible && !state.SelectionOpaque && state.SelectionTransparentColor.Length > 0;
        ToolTip.SetTip(StudioSelectionTransparentColor,
            state.SelectionTransparentColor.Length > 0
                ? "当前透明色：" + state.SelectionTransparentColor + " · 点击使用当前前景色"
                : "将当前前景色设为透明色");
        ApplyStudioOptionToggle(StudioSelectionPivot, state.SelectionPivot);
        StudioPivotPositionButton.Content = "轴心：" + StudioPivotPositionName(state.PivotPosition);
        ToolTip.SetTip(StudioPivotPositionButton,
            "当前轴心：" + StudioPivotPositionName(state.PivotPosition) + " · 点击选择九宫格位置");

        foreach (var contextToggle in new[]
                 {
                     StudioAutoLayer, StudioSelectionOpaque, StudioSelectionAutoOpaque,
                     StudioSelectionPivot, StudioSymmetryEnabled
                 })
        {
            contextToggle.Background = Brush(contextToggle.IsChecked == true ? "#DCEAFF" : "#FFFFFF");
            contextToggle.Foreground = Brush(contextToggle.IsChecked == true ? "#174E9B" : "#303642");
        }

        StudioSprayOptions.IsVisible = state.SprayOptionsVisible;
        StudioFloodExtraOptions.IsVisible = state.FloodOptionsVisible;
        StudioBrushShape.SelectedIndex = state.BrushShape;
        SyncStudioBrushShapeIcon();
        StudioBrushAngle.Value = state.BrushAngle;
        StudioSprayWidth.Value = state.SprayWidth;
        StudioSpraySpeed.Value = state.SpraySpeed;
        StudioFillReference.SelectedIndex = state.FillReference;
        StudioFillGrid.SelectedIndex = state.FillGrid;
        StudioTransformAlgorithm.SelectedIndex = state.RotationAlgorithm;
        StudioTransformHelp.Text = state.TransformHasSelection
            ? "拖动边框缩放、外侧旋转 · Enter 确认 · Ctrl+Z 撤销"
            : "先圈选要调整的素材，再拖动选区边框";

        StudioPixelPerfect.IsVisible = state.PixelPerfectVisible;
        StudioFillOptions.IsVisible = state.FloodOptionsVisible;
        ApplyStudioOptionToggle(StudioPixelPerfect, state.PixelPerfect);
        StudioFillTolerance.Value = state.FillTolerance;
        ApplyStudioOptionToggle(StudioFillContiguous, state.FillContiguous);
        ApplyStudioOptionToggle(StudioPixelGrid, state.PixelGrid);
        ApplyStudioOptionToggle(StudioOnionSkin, state.OnionSkin);
        foreach (var option in new[] { StudioFillContiguous, StudioPixelGrid, StudioOnionSkin })
        {
            option.Background = Brush(option.IsChecked == true ? "#DCEAFF" : "#FFFFFF");
            option.Foreground = Brush(option.IsChecked == true ? "#174E9B" : "#303642");
        }
    }
    private void StudioShadeTopButton_Click(object? sender, RoutedEventArgs e)
    {
        SelectStudioInspector("colors");
        StudioProjectPaletteExpander.IsExpanded = true;
        StudioShadeExpander.IsExpanded = true;
        Dispatcher.UIThread.Post(() =>
        {
            StudioShadeIndices.BringIntoView();
            StudioShadeIndices.Focus();
            StudioShadeIndices.SelectAll();
        }, DispatcherPriority.Loaded);
        e.Handled = true;
    }
    private async void StudioBackgroundHex_KeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Enter || _studioUiSync || _studioBridge is null)
            return;
        string color = (StudioBackgroundHex.Text ?? "").Trim();
        if (color.Length != 7 || color[0] != '#' ||
            !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            return;
        e.Handled = true;
        await StudioCommandAsync("background-color", color);
    }

    private static string StudioPivotPositionName(int position) => position switch
    {
        0 => "左上", 1 => "上", 2 => "右上",
        3 => "左", 4 => "中心", 5 => "右",
        6 => "左下", 7 => "下", 8 => "右下",
        _ => "中心"
    };

    private void StudioPivotPosition_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Button button || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            return;
        ShowStudioPivotPositionFlyout();
        e.Handled = true;
    }

    private void StudioPivotPosition_Click(object? sender, RoutedEventArgs e)
    {
        ShowStudioPivotPositionFlyout();
        e.Handled = true;
    }

    private void ShowStudioPivotPositionFlyout()
    {
        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        for (int i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }
        var flyout = new Flyout { Content = grid, Placement = PlacementMode.BottomEdgeAlignedLeft };
        for (int position = 0; position < 9; position++)
        {
            int selected = position;
            var button = new Button
            {
                Content = selected == _studioUiState.PivotPosition ? "●" : "○",
                Width = 34,
                Height = 34,
                MinHeight = 34,
                Padding = new Avalonia.Thickness(0),
                Tag = selected
            };
            ToolTip.SetTip(button, StudioPivotPositionName(selected));
            Grid.SetColumn(button, selected % 3);
            Grid.SetRow(button, selected / 3);
            button.Click += async (_, _) =>
            {
                _studioUiState.PivotPosition = selected;
                StudioPivotPositionButton.Content = "轴心：" + StudioPivotPositionName(selected);
                ToolTip.SetTip(StudioPivotPositionButton, "当前轴心：" + StudioPivotPositionName(selected) + " · 点击选择九宫格位置");
                flyout.Hide();
                await StudioCommandAsync("setting", "pivot-position=" + selected.ToString(CultureInfo.InvariantCulture));
            };
            grid.Children.Add(button);
        }
        flyout.ShowAt(StudioPivotPositionButton);
    }

    private async void StudioContextSetting_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_studioUiSync || _studioBridge == null || sender is not ComboBox setting ||
            setting.SelectedIndex < 0 || setting.Tag is not string id)
            return;
        if (id == "brush-shape") SyncStudioBrushShapeIcon();
        if (id == "ink") SyncStudioInkIcon();
        await StudioCommandAsync("setting",
            id + "=" + setting.SelectedIndex.ToString(CultureInfo.InvariantCulture));
    }

    private async void StudioSymmetryAxis_Click(object? sender, RoutedEventArgs e)
    {
        var bridge = _studioBridge;
        if (bridge == null) return;
        try
        {
            using var snapshot = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json")));
            var root = snapshot.RootElement;
            var sprite = root.GetProperty("sprite");
            if (sprite.ValueKind != JsonValueKind.Object) return;
            long documentId = root.GetProperty("documentId").GetInt64();
            int width = Math.Clamp(sprite.GetProperty("width").GetInt32(), 1, 4096);
            int height = Math.Clamp(sprite.GetProperty("height").GetInt32(), 1, 4096);
            var settings = root.GetProperty("settings");
            var x = new NumericUpDown { Minimum = 0, Maximum = width, Value = Math.Clamp(settings.GetProperty("symmetry-x").GetInt32(), 0, width), Increment = 1, FormatString = "0", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            var y = new NumericUpDown { Minimum = 0, Maximum = height, Value = Math.Clamp(settings.GetProperty("symmetry-y").GetInt32(), 0, height), Increment = 1, FormatString = "0", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            var window = new Window { Title = "对称轴位置", Width = 390, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            DialogUiStyles.Apply(window);
            var center = new Button { Content = "画布中心", Padding = new Avalonia.Thickness(12, 4) };
            var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Avalonia.Thickness(12, 4) };
            var apply = new Button { Content = "应用", IsDefault = true, Background = Brush("#252A34"), Foreground = Avalonia.Media.Brushes.White, Padding = new Avalonia.Thickness(14, 4) };
            var message = new TextBlock { Text = "", Foreground = Brush("#B45309"), TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
            bool applying = false;
            center.Click += (_, _) => { x.Value = width / 2; y.Value = height / 2; };
            cancel.Click += (_, _) => window.Close();
            window.Closing += (_, closing) => { if (applying) closing.Cancel = true; };
            bool StillCurrent()
            {
                if (!ReferenceEquals(bridge, _studioBridge)) return false;
                using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json")));
                return current.RootElement.GetProperty("documentId").GetInt64() == documentId;
            }
            apply.Click += async (_, _) =>
            {
                if (applying) return;
                if (x.Value == null || y.Value == null) return;
                int newX = Math.Clamp((int)x.Value.Value, 0, width);
                int newY = Math.Clamp((int)y.Value.Value, 0, height);
                applying = true;
                apply.IsEnabled = cancel.IsEnabled = center.IsEnabled = x.IsEnabled = y.IsEnabled = false;
                try
                {
                    if (!StillCurrent()) throw new InvalidOperationException("当前文档已改变，请重新打开轴位置设置。");
                    // Use the native document preferences; the canvas guide and drawing
                    // symmetry share these exact coordinates, not a second visual overlay.
                    await bridge.SendAsync("setting", $"symmetry-x={newX.ToString(CultureInfo.InvariantCulture)}");
                    if (!StillCurrent()) throw new InvalidOperationException("当前文档已改变，请重新检查轴位置。");
                    await bridge.SendAsync("setting", $"symmetry-y={newY.ToString(CultureInfo.InvariantCulture)}");
                    applying = false;
                    window.Close();
                    if (ReferenceEquals(_studioBridge, bridge)) SyncStudioToolContext(bridge);
                }
                catch (Exception ex)
                {
                    message.Text = "设置未完成：" + ex.Message;
                    message.IsVisible = true;
                }
                finally
                {
                    applying = false;
                    apply.IsEnabled = cancel.IsEnabled = center.IsEnabled = x.IsEnabled = y.IsEnabled = true;
                }
            };
            window.Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12, Children = {
                new TextBlock { Text = $"画布 {width} × {height} px。坐标从左上角起算；也可拖动画布对称线上的控制点。", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = "X · 竖直对称轴（左右镜像）" }, x,
                new TextBlock { Text = "Y · 水平对称轴（上下镜像）" }, y,
                new TextBlock { Text = "对角和旋转对称以 (X, Y) 为共同中心。", FontSize = 12, Foreground = Brush("#64748B"), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                message,
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Children = { center, cancel, apply } }
            }};
            await window.ShowDialog(this);
        }
        catch (Exception ex) { SetStudioStatusMessage("无法设置对称轴：" + ex.Message); }
    }

    private async void StudioSymmetryModeIcon_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioUiSync || _studioBridge == null || sender is not ToggleButton clicked ||
            clicked.Tag is not string text || !int.TryParse(text, out int flag)) return;
        int mode;
        if (flag == 0) mode = 0;
        else if (flag is 16 or 32) mode = _studioUiState.SymmetryFlags == flag ? 0 : flag;
        else mode = (_studioUiState.SymmetryFlags & 15) ^ flag;
        _studioUiState.SymmetryFlags = mode;
        StudioSymmetryNone.IsChecked = mode == 0;
        StudioSymmetryHorizontal.IsChecked = (mode & 1) != 0;
        StudioSymmetryVertical.IsChecked = (mode & 2) != 0;
        StudioSymmetryDiagonal45.IsChecked = (mode & 4) != 0;
        StudioSymmetryDiagonal135.IsChecked = (mode & 8) != 0;
        StudioSymmetryRotate180.IsChecked = mode == 16;
        StudioSymmetryRotate90.IsChecked = mode == 32;
        await StudioCommandAsync("setting", "symmetry-mode=" + mode.ToString(CultureInfo.InvariantCulture));
    }
    private void SyncStudioSelectionModeIcons()
    {
        StudioSelectionReplaceIcon.Source = StudioIcons.GetBitmap(StudioSelectionReplace.IsChecked == true
            ? "part:selection_replace_selected" : "part:selection_replace");
        StudioSelectionAddIcon.Source = StudioIcons.GetBitmap(StudioSelectionAdd.IsChecked == true
            ? "part:selection_add_selected" : "part:selection_add");
        StudioSelectionSubtractIcon.Source = StudioIcons.GetBitmap(StudioSelectionSubtract.IsChecked == true
            ? "part:selection_subtract_selected" : "part:selection_subtract");
    }

    private void StudioSelectionModeIcon_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioUiSync || _studioBridge == null || sender is not ToggleButton clicked ||
            clicked.Tag is not string text || !int.TryParse(text, out int mode)) return;
        // Exactly one original selection-mode icon is active at a time.
        StudioSelectionReplace.IsChecked = mode == 0;
        StudioSelectionAdd.IsChecked = mode == 1;
        StudioSelectionSubtract.IsChecked = mode == 2;
        SyncStudioSelectionModeIcons();
        StudioSelectionMode.SelectedIndex = mode;
    }
    private async void StudioContextNumber_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_studioUiSync || _studioBridge == null || sender is not NumericUpDown setting ||
            setting.Tag is not string id || e.NewValue is not decimal value)
            return;
        if (id == "brush-shape") SyncStudioBrushShapeIcon();

        await StudioCommandAsync("setting", id + "=" +
            ((int)value).ToString(CultureInfo.InvariantCulture));
    }

    // A pending command owns the control's latest local choice. Older snapshots
    // must not change that choice between a press and the next click.
    private readonly Dictionary<ToggleButton, int> _studioPendingToggles = new();

    private void UpdateStudioToggleAppearance(ToggleButton toggle, bool stateLabel = false)
    {
        if (toggle is CheckBox) return;
        bool enabled = toggle.IsChecked == true;
        if (stateLabel) toggle.Content = enabled ? "开启" : "关闭";
        toggle.Background = Brush(enabled ? "#DCEAFF" : "#FFFFFF");
        toggle.Foreground = Brush(enabled ? "#174E9B" : "#303642");
    }

    private void ApplyStudioOptionToggle(ToggleButton toggle, bool value, bool stateLabel = false)
    {
        if (!_studioPendingToggles.ContainsKey(toggle)) toggle.IsChecked = value;
        UpdateStudioToggleAppearance(toggle, stateLabel);
    }

    private async Task SendStudioToggleAsync(ToggleButton toggle, string command, string argument, bool stateLabel = false)
    {
        var bridge = _studioBridge;
        if (bridge == null || _studioUiSync) return;
        _studioPendingToggles.TryGetValue(toggle, out int count);
        _studioPendingToggles[toggle] = count + 1;
        UpdateStudioToggleAppearance(toggle, stateLabel);
        try { await StudioCommandAsync(command, argument); }
        finally
        {
            if (_studioPendingToggles.TryGetValue(toggle, out int remaining))
            {
                if (remaining > 1) _studioPendingToggles[toggle] = remaining - 1;
                else
                {
                    _studioPendingToggles.Remove(toggle);
                    if (ReferenceEquals(_studioBridge, bridge)) SyncStudioToolContext(bridge);
                }
            }
        }
    }
    private async void StudioContextToggle_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioUiSync || _studioBridge == null || sender is not ToggleButton setting ||
            setting.Tag is not string id)
            return;
        if (id == "brush-shape") SyncStudioBrushShapeIcon();

        await SendStudioToggleAsync(setting, "setting", id + "=" + (setting.IsChecked == true ? "1" : "0"));
    }

    private async void StudioDrawingOption_Click(object? sender,RoutedEventArgs e)
    {
        if (_studioUiSync || _studioBridge==null || sender is not ToggleButton option) return;
        await SendStudioToggleAsync(option, option.Tag?.ToString() ?? "", option.IsChecked == true ? "1" : "0");
    }
    private async void StudioTransformAlgorithm_Changed(object? sender,SelectionChangedEventArgs e)
    {
        if (!_studioUiSync && _studioBridge!=null && StudioTransformAlgorithm.SelectedIndex>=0)
            await StudioCommandAsync("rotation-algorithm",StudioTransformAlgorithm.SelectedIndex==1 ? "1" : "0");
    }
    private async void StudioFillTolerance_Changed(object? sender,NumericUpDownValueChangedEventArgs e)
    {
        if (!_studioUiSync && _studioBridge!=null)
            await StudioCommandAsync("tolerance",((int)(e.NewValue ?? 0)).ToString(CultureInfo.InvariantCulture));
    }
}
