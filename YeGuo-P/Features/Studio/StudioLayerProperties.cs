using System;
using System.Globalization;
using System.Linq;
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
    private bool _studioLayerPropertiesDialogOpen;
    private static readonly string[] StudioLayerBlendModes =
    {
        "正常", "正片叠底", "滤色", "叠加",
        "变暗", "变亮", "颜色减淡", "颜色加深",
        "强光", "柔光", "差值", "排除",
        "色相", "饱和度", "颜色", "明度"
    };

    private JsonElement? CurrentStudioLayerState()
    {
        if (string.IsNullOrWhiteSpace(_studioInterfaceText)) return null;
        try
        {
            using JsonDocument json = JsonDocument.Parse(_studioInterfaceText);
            if (!json.RootElement.TryGetProperty("layers", out JsonElement layers)) return null;
            foreach (JsonElement layer in layers.EnumerateArray())
                if (layer.TryGetProperty("active", out JsonElement active) && active.GetBoolean())
                    return layer.Clone();
        }
        catch (JsonException) { }
        return null;
    }

    private static string StudioUserDataColorToHex(uint color)
    {
        byte r = (byte)(color & 0xff);
        byte g = (byte)((color >> 8) & 0xff);
        byte b = (byte)((color >> 16) & 0xff);
        byte a = (byte)((color >> 24) & 0xff);
        return $"#{r:X2}{g:X2}{b:X2}{a:X2}";
    }

    private static bool TryParseStudioUserDataColor(string value, out uint color)
    {
        color = 0;
        string text = value.Trim();
        if (text.StartsWith('#')) text = text[1..];
        if (text.Length == 6) text += "FF";
        if (text.Length != 8 || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
            return false;

        byte r = (byte)(rgba >> 24);
        byte g = (byte)(rgba >> 16);
        byte b = (byte)(rgba >> 8);
        byte a = (byte)rgba;
        color = (uint)(r | (g << 8) | (b << 16) | (a << 24));
        return true;
    }

    private async Task ShowStudioLayerPropertiesAsync()
    {
        if (_studioLayerPropertiesDialogOpen) return;
        JsonElement? state = CurrentStudioLayerState();
        if (state is null)
        {
            LibreSpriteStatus.Text = "请先选择一个图层。";
            return;
        }

        JsonElement layer = state.Value;
        string originalName = layer.GetProperty("name").GetString() ?? "";
        int originalOpacity = layer.GetProperty("opacity").GetInt32();
        int originalBlend = Math.Clamp(layer.GetProperty("blend").GetInt32(), 0, StudioLayerBlendModes.Length - 1);
        string originalUserText = layer.TryGetProperty("userDataText", out JsonElement dataText)
            ? dataText.GetString() ?? "" : "";
        uint originalUserColor = layer.TryGetProperty("userDataColor", out JsonElement dataColor)
            ? dataColor.GetUInt32() : 0u;

        _studioLayerPropertiesDialogOpen = true;
        try
        {
            var dialog = new Window
            {
                Title = "图层属性",
                Width = 480,
                MinWidth = 400,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            var name = new TextBox
            {
                Text = originalName,
                MaxLength = 256,
                Height = 34,
                MinHeight = 34,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var blend = new ComboBox
            {
                ItemsSource = StudioLayerBlendModes,
                SelectedIndex = originalBlend,
                Height = 34,
                MinHeight = 34,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var opacity = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 255,
                Value = originalOpacity,
                Height = 34,
                MinHeight = 34,
                FormatString = "0",
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var userText = new TextBox
            {
                Text = originalUserText,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 68,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var colorText = new TextBox
            {
                Text = StudioUserDataColorToHex(originalUserColor),
                MaxLength = 9,
                Height = 34,
                MinHeight = 34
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

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("120,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"),
                ColumnSpacing = 12,
                RowSpacing = 10
            };
            void AddRow(string label, Control control, int row)
            {
                var text = new TextBlock
                {
                    Text = label,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(text, row);
                grid.Children.Add(text);
                Grid.SetRow(control, row);
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
            }
            AddRow("名称", name, 0);
            AddRow("混合模式", blend, 1);
            AddRow("不透明度（0–255）", opacity, 2);
            AddRow("用户数据", userText, 3);

            var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            colorRow.Children.Add(colorSwatch);
            colorRow.Children.Add(colorText);
            var colorBody = new StackPanel { Spacing = 4 };
            colorBody.Children.Add(colorRow);
            colorBody.Children.Add(colorError);
            AddRow("用户数据颜色", colorBody, 4);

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
                Background = Brush("#252A34"),
                Foreground = Brush("#FFFFFF")
            };
            cancel.Click += (_, _) => dialog.Close(false);
            apply.Click += (_, _) =>
            {
                if (!TryParseStudioUserDataColor(colorText.Text ?? "", out _))
                {
                    UpdateColorPreview();
                    return;
                }
                dialog.Close(true);
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(apply);

            var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
            body.Children.Add(new TextBlock { Text = "图层属性", FontSize = 18, FontWeight = FontWeight.SemiBold });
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

            name.AttachedToVisualTree += (_, _) => name.Focus();
            bool accepted = await dialog.ShowDialog<bool>(this);
            if (!accepted) return;
            if (!TryParseStudioUserDataColor(colorText.Text ?? "", out uint userColor)) return;

            string finalName = name.Text ?? "";
            string finalUserText = userText.Text ?? "";
            int finalOpacity = (int)(opacity.Value ?? originalOpacity);
            int finalBlend = Math.Clamp(blend.SelectedIndex, 0, StudioLayerBlendModes.Length - 1);
            string nameHex = finalName.Length == 0 ? "-" : Convert.ToHexString(Encoding.UTF8.GetBytes(finalName));
            string textHex = finalUserText.Length == 0 ? "-" : Convert.ToHexString(Encoding.UTF8.GetBytes(finalUserText));
            string argument = string.Join(" ",
                finalBlend.ToString(CultureInfo.InvariantCulture),
                finalOpacity.ToString(CultureInfo.InvariantCulture),
                userColor.ToString(CultureInfo.InvariantCulture),
                nameHex,
                textHex);

            try
            {
                await StudioCommandAsync("layer-properties", argument);
                LibreSpriteStatus.Text = "图层属性已更新。";
            }
            catch (Exception ex)
            {
                SetStudioStatusMessage("图层属性更新失败：" + ex.Message);
            }
        }
        finally { _studioLayerPropertiesDialogOpen = false; }
    }
}
