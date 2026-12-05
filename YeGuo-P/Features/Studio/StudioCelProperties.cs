using System;
using System.Globalization;
using System.IO;
using System.Text;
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
    private bool _studioCelPropertiesDialogOpen;

    private async Task ShowStudioCelPropertiesAsync()
    {
        if (_studioCelPropertiesDialogOpen) return;
        var bridge = _studioBridge;
        if (bridge == null)
        {
            SetStudioStatusMessage("请先打开绘图工程。");
            return;
        }

        int originalOpacity;
        int selectedCount;
        int backgroundCount;
        bool opacityEnabled;
        bool userDataEnabled;
        string originalUserText = "";
        uint originalUserColor = 0;

        try
        {
            using var json = JsonDocument.Parse(
                LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
            JsonElement root = json.RootElement;
            if (!root.TryGetProperty("celProperties", out JsonElement state) ||
                state.ValueKind != JsonValueKind.Object)
            {
                SetStudioStatusMessage("当前图层不支持画格属性。");
                return;
            }

            originalOpacity = Math.Clamp(state.GetProperty("opacity").GetInt32(), 0, 255);
            selectedCount = Math.Max(0, state.GetProperty("count").GetInt32());
            backgroundCount = Math.Clamp(state.GetProperty("backgroundCount").GetInt32(), 0, selectedCount);
            opacityEnabled = state.GetProperty("opacityEnabled").GetBoolean();
            userDataEnabled = state.GetProperty("userDataEnabled").GetBoolean();

            if (root.TryGetProperty("celUserData", out JsonElement userData) &&
                userData.ValueKind == JsonValueKind.Object)
            {
                originalUserText = userData.TryGetProperty("text", out JsonElement text)
                    ? text.GetString() ?? "" : "";
                originalUserColor = userData.TryGetProperty("color", out JsonElement color)
                    ? color.GetUInt32() : 0u;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            SetStudioStatusMessage("读取画格属性失败：" + ex.Message);
            return;
        }

        if (!ReferenceEquals(_studioBridge, bridge)) return;

        _studioCelPropertiesDialogOpen = true;
        try
        {
            var dialog = new Window
            {
                Title = "画格属性",
                Width = 500,
                MinWidth = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            var opacity = new Slider
            {
                Minimum = 0,
                Maximum = 255,
                Value = originalOpacity,
                TickFrequency = 16,
                SmallChange = 1,
                LargeChange = 16,
                IsSnapToTickEnabled = false,
                IsEnabled = opacityEnabled,
                VerticalAlignment = VerticalAlignment.Center
            };
            var opacityValue = new TextBlock
            {
                Text = originalOpacity.ToString(CultureInfo.InvariantCulture),
                Width = 42,
                TextAlignment = Avalonia.Media.TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeight.SemiBold
            };
            opacity.ValueChanged += (_, e) =>
                opacityValue.Text = Math.Clamp((int)Math.Round(e.NewValue), 0, 255)
                    .ToString(CultureInfo.InvariantCulture);

            var opacityControl = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,48"),
                ColumnSpacing = 12
            };
            Grid.SetColumn(opacityValue, 1);
            opacityControl.Children.Add(opacity);
            opacityControl.Children.Add(opacityValue);

            var userText = new TextBox
            {
                Text = originalUserText,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 68,
                MaxLength = 16384,
                IsEnabled = userDataEnabled,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var colorText = new TextBox
            {
                Text = StudioUserDataColorToHex(originalUserColor),
                MaxLength = 9,
                Height = 34,
                MinHeight = 34,
                IsEnabled = userDataEnabled
            };
            var colorSwatch = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(8),
                BorderBrush = Brush("#D7DCE5"),
                BorderThickness = new Thickness(1),
                Background = Brush(StudioUserDataColorToHex(originalUserColor)[..7])
            };
            var colorError = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = Brush("#B42318"),
                IsVisible = false
            };
            void UpdateColorPreview()
            {
                if (TryParseStudioUserDataColor(colorText.Text ?? "", out uint parsed))
                {
                    colorSwatch.Background = Brush(StudioUserDataColorToHex(parsed)[..7]);
                    colorError.IsVisible = false;
                }
                else
                {
                    colorError.Text = "颜色请使用 #RRGGBB 或 #RRGGBBAA。";
                    colorError.IsVisible = true;
                }
            }
            colorText.TextChanged += (_, _) => UpdateColorPreview();

            var colorRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8
            };
            var chooseColor = new Button
            {
                Content = "选择颜色",
                MinWidth = 82,
                Height = 34,
                IsEnabled = userDataEnabled
            };
            chooseColor.Click += async (_, _) =>
            {
                uint initial = TryParseStudioUserDataColor(colorText.Text ?? "", out uint parsed)
                    ? parsed : originalUserColor;
                var initialColor = Color.FromArgb(
                    (byte)(initial >> 24),
                    (byte)(initial & 0xff),
                    (byte)((initial >> 8) & 0xff),
                    (byte)((initial >> 16) & 0xff));
                var picker = new ColorView
                {
                    Color = initialColor,
                    IsAlphaEnabled = true,
                    IsAlphaVisible = true,
                    IsColorSpectrumVisible = true,
                    IsColorSpectrumSliderVisible = true,
                    IsColorPaletteVisible = true,
                    IsColorPreviewVisible = true,
                    IsHexInputVisible = true,
                    IsColorModelVisible = true,
                    IsComponentSliderVisible = true,
                    IsComponentTextInputVisible = true,
                    Width = 430
                };
                var pickerWindow = new Window
                {
                    Title = "选择用户数据颜色",
                    Width = 470,
                    SizeToContent = SizeToContent.Height,
                    CanResize = false,
                    ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = Brush("#F4F5F7")
                };
                DialogUiStyles.Apply(pickerWindow);
                var pickerButtons = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8
                };
                var pickerCancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
                var pickerAccept = new Button
                {
                    Content = "确定",
                    MinWidth = 84,
                    Height = 34,
                    Background = Brush("#252A34"),
                    Foreground = Brush("#FFFFFF")
                };
                pickerCancel.Click += (_, _) => pickerWindow.Close(false);
                pickerAccept.Click += (_, _) => pickerWindow.Close(true);
                pickerButtons.Children.Add(pickerCancel);
                pickerButtons.Children.Add(pickerAccept);
                var pickerBody = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
                pickerBody.Children.Add(picker);
                pickerBody.Children.Add(pickerButtons);
                pickerWindow.Content = pickerBody;
                bool picked = await pickerWindow.ShowDialog<bool>(dialog);
                if (picked)
                {
                    Color chosen = picker.Color;
                    uint packed = (uint)(chosen.R | (chosen.G << 8) | (chosen.B << 16) | (chosen.A << 24));
                    colorText.Text = StudioUserDataColorToHex(packed);
                }
            };
            colorRow.Children.Add(colorSwatch);
            colorRow.Children.Add(colorText);
            colorRow.Children.Add(chooseColor);
            var colorBody = new StackPanel { Spacing = 4 };
            colorBody.Children.Add(colorRow);
            colorBody.Children.Add(colorError);

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("126,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
                ColumnSpacing = 12,
                RowSpacing = 12
            };
            void AddRow(string label, Control control, int row)
            {
                var title = new TextBlock
                {
                    Text = label,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(title, row);
                grid.Children.Add(title);
                Grid.SetRow(control, row);
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
            }
            AddRow("不透明度（0–255）", opacityControl, 0);
            AddRow("用户数据", userText, 1);
            AddRow("数据颜色", colorBody, 2);

            string rangeDescription = selectedCount switch
            {
                0 => "当前范围内没有画格可修改。",
                1 => "将修改当前画格。",
                _ => $"将修改选中范围内的 {selectedCount} 个画格；其中 {backgroundCount} 个背景画格不调整不透明度。"
            };
            var rangeNote = new TextBlock
            {
                Text = rangeDescription,
                FontSize = 11,
                Foreground = Brush("#667085"),
                TextWrapping = TextWrapping.Wrap
            };
            if (!opacityEnabled && selectedCount > 0)
                rangeNote.Text += " 当前范围均为背景画格，不透明度不可修改。";

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8
            };
            var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
            var apply = new Button
            {
                Content = "应用",
                MinWidth = 84,
                Height = 34,
                IsEnabled = selectedCount > 0,
                Background = Brush("#252A34"),
                Foreground = Brush("#FFFFFF")
            };
            cancel.Click += (_, _) => dialog.Close(false);
            apply.Click += (_, _) =>
            {
                if (userDataEnabled && !TryParseStudioUserDataColor(colorText.Text ?? "", out _))
                {
                    UpdateColorPreview();
                    return;
                }
                dialog.Close(true);
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(apply);

            var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
            body.Children.Add(new TextBlock
            {
                Text = "画格属性",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold
            });
            body.Children.Add(grid);
            body.Children.Add(rangeNote);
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

            userText.AttachedToVisualTree += (_, _) => userText.Focus();
            bool accepted = await dialog.ShowDialog<bool>(this);
            if (!accepted || !ReferenceEquals(_studioBridge, bridge)) return;

            int nextOpacity = opacityEnabled
                ? Math.Clamp((int)Math.Round(opacity.Value), 0, 255)
                : originalOpacity;
            string nextUserText = userDataEnabled ? userText.Text ?? "" : originalUserText;
            uint nextUserColor = originalUserColor;
            if (userDataEnabled && !TryParseStudioUserDataColor(colorText.Text ?? "", out nextUserColor))
            {
                SetStudioStatusMessage("用户数据颜色格式无效。");
                return;
            }

            bool updateUserData = userDataEnabled &&
                (nextUserText != originalUserText || nextUserColor != originalUserColor);
            string textHex = nextUserText.Length == 0
                ? "-"
                : Convert.ToHexString(Encoding.UTF8.GetBytes(nextUserText));
            string argument = string.Join(" ",
                nextOpacity.ToString(CultureInfo.InvariantCulture),
                updateUserData ? "1" : "0",
                nextUserColor.ToString(CultureInfo.InvariantCulture),
                textHex);

            bool applied = await StudioCommandAsync("cel-properties", argument);
            if (applied)
                SetStudioStatusMessage(selectedCount > 1
                    ? $"已更新选中范围内的画格属性（{selectedCount} 个画格）。"
                    : "画格属性已更新。");
        }
        catch (Exception ex)
        {
            SetStudioStatusMessage("画格属性窗口操作失败：" + ex.Message);
        }
        finally
        {
            _studioCelPropertiesDialogOpen = false;
        }
    }
}
