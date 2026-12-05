using System;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioSpriteSizeDialogOpen;
    private bool _studioCanvasSizeDialogOpen;

    private (int Width, int Height)? CurrentStudioSpriteSize()
    {
        if (string.IsNullOrWhiteSpace(_studioInterfaceText)) return null;
        try
        {
            using JsonDocument json = JsonDocument.Parse(_studioInterfaceText);
            if (!json.RootElement.TryGetProperty("sprite", out JsonElement sprite) ||
                sprite.ValueKind != JsonValueKind.Object) return null;
            return (sprite.GetProperty("width").GetInt32(), sprite.GetProperty("height").GetInt32());
        }
        catch (JsonException) { return null; }
    }

    private async Task ShowStudioSpriteSizeAsync()
    {
        if (_studioSpriteSizeDialogOpen) return;
        var current = CurrentStudioSpriteSize();
        if (current is null)
        {
            LibreSpriteStatus.Text = "请先打开绘图工程。";
            return;
        }

        int originalWidth = current.Value.Width;
        int originalHeight = current.Value.Height;
        _studioSpriteSizeDialogOpen = true;
        try
        {
            bool syncing = false;
            var dialog = new Window
            {
                Title = "精灵图尺寸",
                Width = 500,
                MinWidth = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            var widthPx = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = originalWidth, FormatString = "0", Height = 34 };
            var heightPx = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = originalHeight, FormatString = "0", Height = 34 };
            var widthPercent = new NumericUpDown { Minimum = 0.01m, Maximum = 6553500m, Value = 100, FormatString = "0.##", Height = 34 };
            var heightPercent = new NumericUpDown { Minimum = 0.01m, Maximum = 6553500m, Value = 100, FormatString = "0.##", Height = 34 };
            var lockRatio = new CheckBox { Content = "锁定比例", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            var method = new ComboBox
            {
                ItemsSource = new[] { "最近邻", "双线性", "像素保形" },
                SelectedIndex = 0,
                Height = 34,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            void FromWidthPixels()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    int width = Math.Max(1, (int)(widthPx.Value ?? originalWidth));
                    decimal percent = 100m * width / originalWidth;
                    widthPercent.Value = percent;
                    if (lockRatio.IsChecked == true)
                    {
                        heightPercent.Value = percent;
                        heightPx.Value = Math.Max(1, originalHeight * width / originalWidth);
                    }
                }
                finally { syncing = false; }
            }
            void FromHeightPixels()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    int height = Math.Max(1, (int)(heightPx.Value ?? originalHeight));
                    decimal percent = 100m * height / originalHeight;
                    heightPercent.Value = percent;
                    if (lockRatio.IsChecked == true)
                    {
                        widthPercent.Value = percent;
                        widthPx.Value = Math.Max(1, originalWidth * height / originalHeight);
                    }
                }
                finally { syncing = false; }
            }
            void FromWidthPercent()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    decimal percent = widthPercent.Value ?? 100;
                    int width = Math.Clamp((int)(originalWidth * percent / 100m), 1, 65535);
                    widthPx.Value = width;
                    if (lockRatio.IsChecked == true)
                    {
                        heightPercent.Value = percent;
                        heightPx.Value = Math.Clamp((int)(originalHeight * percent / 100m), 1, 65535);
                    }
                }
                finally { syncing = false; }
            }
            void FromHeightPercent()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    decimal percent = heightPercent.Value ?? 100;
                    int height = Math.Clamp((int)(originalHeight * percent / 100m), 1, 65535);
                    heightPx.Value = height;
                    if (lockRatio.IsChecked == true)
                    {
                        widthPercent.Value = percent;
                        widthPx.Value = Math.Clamp((int)(originalWidth * percent / 100m), 1, 65535);
                    }
                }
                finally { syncing = false; }
            }

            widthPx.ValueChanged += (_, _) => FromWidthPixels();
            heightPx.ValueChanged += (_, _) => FromHeightPixels();
            widthPercent.ValueChanged += (_, _) => FromWidthPercent();
            heightPercent.ValueChanged += (_, _) => FromHeightPercent();
            lockRatio.Click += (_, _) => { if (lockRatio.IsChecked == true) FromWidthPixels(); };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("120,*,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"),
                ColumnSpacing = 8,
                RowSpacing = 8
            };
            void AddLabel(string text, int row)
            {
                var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(label, row);
                grid.Children.Add(label);
            }
            void Add(Control control, int row, int column)
            {
                Grid.SetRow(control, row);
                Grid.SetColumn(control, column);
                grid.Children.Add(control);
            }
            AddLabel("像素", 0);
            Add(new TextBlock { Text = "宽度", Foreground = Brush("#727B8A") }, 0, 1);
            Add(new TextBlock { Text = "高度", Foreground = Brush("#727B8A") }, 0, 2);
            AddLabel("尺寸", 1); Add(widthPx, 1, 1); Add(heightPx, 1, 2);
            AddLabel("百分比", 2); Add(widthPercent, 2, 1); Add(heightPercent, 2, 2);
            AddLabel("比例", 3); Add(lockRatio, 3, 1);
            AddLabel("插值方法", 4); Grid.SetColumnSpan(method, 2); Add(method, 4, 1);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
            var confirm = new Button { Content = "确定", MinWidth = 84, Height = 34, Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
            cancel.Click += (_, _) => dialog.Close(false);
            confirm.Click += (_, _) => dialog.Close(true);
            buttons.Children.Add(cancel);
            buttons.Children.Add(confirm);

            var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
            body.Children.Add(new TextBlock { Text = "精灵图尺寸", FontSize = 18, FontWeight = FontWeight.SemiBold });
            body.Children.Add(grid);
            body.Children.Add(buttons);
            dialog.Content = body;
            dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(false); e.Handled = true; } };

            if (!await dialog.ShowDialog<bool>(this)) return;
            int width = Math.Clamp((int)(widthPx.Value ?? originalWidth), 1, 65535);
            int height = Math.Clamp((int)(heightPx.Value ?? originalHeight), 1, 65535);
            int resizeMethod = Math.Clamp(method.SelectedIndex, 0, 2);
            try
            {
                await StudioCommandAsync("sprite-size", $"{width} {height} {resizeMethod}");
                LibreSpriteStatus.Text = $"精灵图尺寸已调整为 {width} × {height}。";
            }
            catch (Exception ex) { SetStudioStatusMessage("调整精灵图尺寸失败：" + ex.Message); }
        }
        finally { _studioSpriteSizeDialogOpen = false; }
    }

    private async Task ShowStudioCanvasSizeAsync()
    {
        if (_studioCanvasSizeDialogOpen) return;
        var current = CurrentStudioSpriteSize();
        if (current is null)
        {
            LibreSpriteStatus.Text = "请先打开绘图工程。";
            return;
        }

        int originalWidth = current.Value.Width;
        int originalHeight = current.Value.Height;
        _studioCanvasSizeDialogOpen = true;
        try
        {
            bool syncing = false;
            int anchor = 4;
            var dialog = new Window
            {
                Title = "画布尺寸",
                Width = 540,
                MinWidth = 460,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            var width = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = originalWidth, FormatString = "0", Height = 34 };
            var height = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = originalHeight, FormatString = "0", Height = 34 };
            var left = new NumericUpDown { Minimum = -65535, Maximum = 65535, Value = 0, FormatString = "0", Height = 34 };
            var top = new NumericUpDown { Minimum = -65535, Maximum = 65535, Value = 0, FormatString = "0", Height = 34 };
            var right = new NumericUpDown { Minimum = -65535, Maximum = 65535, Value = 0, FormatString = "0", Height = 34 };
            var bottom = new NumericUpDown { Minimum = -65535, Maximum = 65535, Value = 0, FormatString = "0", Height = 34 };
            Button[] anchorButtons = new Button[9];

            void ApplyAnchor()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    int dw = (int)(width.Value ?? originalWidth) - originalWidth;
                    int dh = (int)(height.Value ?? originalHeight) - originalHeight;
                    int col = anchor % 3;
                    int row = anchor / 3;
                    int l = col == 0 ? 0 : col == 1 ? dw / 2 : dw;
                    int r = dw - l;
                    int t;
                    int b;
                    if (row == 0) { t = 0; b = dh; }
                    else if (row == 1)
                    {
                        b = dh / 2;
                        t = dh - b;
                    }
                    else { t = dh; b = 0; }
                    left.Value = l; right.Value = r; top.Value = t; bottom.Value = b;
                }
                finally { syncing = false; }
            }
            void BordersChanged()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    width.Value = Math.Clamp(originalWidth + (int)(left.Value ?? 0) + (int)(right.Value ?? 0), 1, 65535);
                    height.Value = Math.Clamp(originalHeight + (int)(top.Value ?? 0) + (int)(bottom.Value ?? 0), 1, 65535);
                }
                finally { syncing = false; }
            }

            width.ValueChanged += (_, _) => ApplyAnchor();
            height.ValueChanged += (_, _) => ApplyAnchor();
            left.ValueChanged += (_, _) => BordersChanged();
            right.ValueChanged += (_, _) => BordersChanged();
            top.ValueChanged += (_, _) => BordersChanged();
            bottom.ValueChanged += (_, _) => BordersChanged();

            var anchors = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"),
                RowSpacing = 4,
                ColumnSpacing = 4
            };
            string[] anchorText = { "↖", "↑", "↗", "←", "●", "→", "↙", "↓", "↘" };
            for (int i = 0; i < 9; i++)
            {
                int index = i;
                var button = new Button { Content = anchorText[i], Width = 38, Height = 34, Padding = new Thickness(0) };
                button.Click += (_, _) =>
                {
                    anchor = index;
                    foreach (Button item in anchorButtons)
                    {
                        item.Background = Brush("#FFFFFF");
                        item.Foreground = Brush("#303642");
                    }
                    button.Background = Brush("#252A34");
                    button.Foreground = Brush("#FFFFFF");
                    ApplyAnchor();
                };
                anchorButtons[i] = button;
                Grid.SetRow(button, i / 3);
                Grid.SetColumn(button, i % 3);
                anchors.Children.Add(button);
            }
            anchorButtons[4].Background = Brush("#252A34");
            anchorButtons[4].Foreground = Brush("#FFFFFF");

            var sizeGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 8 };
            var widthLabel = new TextBlock { Text = "宽度", VerticalAlignment = VerticalAlignment.Center };
            var heightLabel = new TextBlock { Text = "高度", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(heightLabel, 1); Grid.SetRow(height, 1); Grid.SetColumn(width, 1); Grid.SetColumn(height, 1); Grid.SetColumn(anchors, 2); Grid.SetRowSpan(anchors, 2);
            sizeGrid.Children.Add(widthLabel); sizeGrid.Children.Add(width); sizeGrid.Children.Add(heightLabel); sizeGrid.Children.Add(height); sizeGrid.Children.Add(anchors);

            var borderGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*,60,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 };
            void AddMargin(string labelText, Control control, int row, int col)
            {
                var label = new TextBlock { Text = labelText, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(label, row); Grid.SetColumn(label, col);
                Grid.SetRow(control, row); Grid.SetColumn(control, col + 1);
                borderGrid.Children.Add(label); borderGrid.Children.Add(control);
            }
            AddMargin("左", left, 0, 0); AddMargin("上", top, 0, 2);
            AddMargin("右", right, 1, 0); AddMargin("下", bottom, 1, 2);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
            var confirm = new Button { Content = "确定", MinWidth = 84, Height = 34, Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
            cancel.Click += (_, _) => dialog.Close(false);
            confirm.Click += (_, _) => dialog.Close(true);
            buttons.Children.Add(cancel); buttons.Children.Add(confirm);

            var body = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
            body.Children.Add(new TextBlock { Text = "画布尺寸", FontSize = 18, FontWeight = FontWeight.SemiBold });
            body.Children.Add(new TextBlock { Text = "尺寸", FontWeight = FontWeight.SemiBold });
            body.Children.Add(sizeGrid);
            body.Children.Add(new TextBlock { Text = "边距（负数表示裁剪）", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
            body.Children.Add(borderGrid);
            body.Children.Add(buttons);
            dialog.Content = body;
            dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(false); e.Handled = true; } };

            if (!await dialog.ShowDialog<bool>(this)) return;
            int l = (int)(left.Value ?? 0), r = (int)(right.Value ?? 0), t = (int)(top.Value ?? 0), b = (int)(bottom.Value ?? 0);
            try
            {
                await StudioCommandAsync("canvas-size", $"{l} {r} {t} {b}");
                LibreSpriteStatus.Text = $"画布尺寸已调整为 {(int)(width.Value ?? originalWidth)} × {(int)(height.Value ?? originalHeight)}。";
            }
            catch (Exception ex) { SetStudioStatusMessage("调整画布尺寸失败：" + ex.Message); }
        }
        finally { _studioCanvasSizeDialogOpen = false; }
    }
}
