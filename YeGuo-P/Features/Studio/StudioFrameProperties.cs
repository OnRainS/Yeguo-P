using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioFramePropertiesDialogOpen;

    private async Task ShowStudioFramePropertiesAsync()
    {
        if (_studioFramePropertiesDialogOpen) return;
        if (_studioBridge == null)
        {
            LibreSpriteStatus.Text = "请先打开绘图工程。";
            return;
        }

        int first = _studioUiState.Frame;
        int last = _studioUiState.Frame;
        if (_studioNativeRangeType == 2 && _studioSelectedFrameRange is { } selected)
        {
            first = selected.First;
            last = selected.Last;
        }
        first = Math.Clamp(first, 1, Math.Max(1, _studioUiState.FrameCount));
        last = Math.Clamp(last, first, Math.Max(first, _studioUiState.FrameCount));

        int duration = _studioUiState.FrameDurationMs;
        if (_studioUiState.Frames.Count >= first)
            duration = _studioUiState.Frames[first - 1].DurationMs;

        _studioFramePropertiesDialogOpen = true;
        try
        {
            var dialog = new Window
            {
                Title = "帧属性",
                Width = 420,
                MinWidth = 360,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            string frameLabel = first == last ? first.ToString(CultureInfo.InvariantCulture) : $"[{first}…{last}]";
            var durationInput = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 65535,
                Value = duration,
                FormatString = "0",
                Height = 34,
                MinHeight = 34,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("150,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                ColumnSpacing = 12,
                RowSpacing = 10
            };
            var frameTitle = new TextBlock { Text = "帧编号", VerticalAlignment = VerticalAlignment.Center };
            var frameValue = new TextBlock { Text = frameLabel, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
            var durationTitle = new TextBlock { Text = "持续时间（毫秒）", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(frameValue, 1);
            Grid.SetRow(durationTitle, 1);
            Grid.SetRow(durationInput, 1);
            Grid.SetColumn(durationInput, 1);
            grid.Children.Add(frameTitle);
            grid.Children.Add(frameValue);
            grid.Children.Add(durationTitle);
            grid.Children.Add(durationInput);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8
            };
            var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
            var confirm = new Button
            {
                Content = "确定",
                MinWidth = 84,
                Height = 34,
                Background = Brush("#252A34"),
                Foreground = Brush("#FFFFFF")
            };
            cancel.Click += (_, _) => dialog.Close(false);
            confirm.Click += (_, _) => dialog.Close(true);
            buttons.Children.Add(cancel);
            buttons.Children.Add(confirm);

            var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
            body.Children.Add(new TextBlock { Text = "帧属性", FontSize = 18, FontWeight = FontWeight.SemiBold });
            body.Children.Add(grid);
            body.Children.Add(buttons);
            dialog.Content = body;
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    dialog.Close(false);
                    e.Handled = true;
                }
            };

            bool accepted = await dialog.ShowDialog<bool>(this);
            if (!accepted) return;

            int nextDuration = Math.Clamp((int)(durationInput.Value ?? duration), 1, 65535);
            try
            {
                if (first == last && first == _studioUiState.Frame)
                    await StudioCommandAsync("frame-duration", nextDuration.ToString(CultureInfo.InvariantCulture));
                else
                    await StudioCommandAsync("frame-range-duration",
                        $"{first} {last} {nextDuration.ToString(CultureInfo.InvariantCulture)}");
                LibreSpriteStatus.Text = first == last
                    ? $"第 {first} 帧持续时间已设为 {nextDuration} 毫秒。"
                    : $"第 {first}–{last} 帧持续时间已设为 {nextDuration} 毫秒。";
            }
            catch (Exception ex)
            {
                SetStudioStatusMessage("帧属性更新失败：" + ex.Message);
            }
        }
        finally { _studioFramePropertiesDialogOpen = false; }
    }
}
