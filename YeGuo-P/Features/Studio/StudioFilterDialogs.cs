using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private static readonly string[] StudioFilterTargets =
    {
        "全部通道", "RGB 与灰度", "红色", "绿色", "蓝色", "透明通道", "灰度"
    };

    private static readonly string[] StudioTiledModes =
    {
        "不平铺", "水平平铺", "垂直平铺", "水平与垂直平铺"
    };

    private async Task<bool> TryRunStudioFilterCommandAsync(string id)
    {
        string? kind = id switch
        {
            "Despeckle" => "despeckle",
            "ConvolutionMatrix" => "convolution-matrix",
            "ColorCurve" => "color-curve",
            "InvertColor" => "invert-color",
            _ => null
        };
        if (kind == null) return false;
        await ShowStudioFilterDialogAsync(kind);
        return true;
    }

    private async Task ShowStudioFilterDialogAsync(string kind, int first = 0, int second = 0)
    {
        if (_studioBridge == null)
        {
            SetStudioStatusMessage("当前绘图内核尚未连接，无法应用滤镜。");
            return;
        }

        switch (kind)
        {
            case "despeckle":
                await ShowStudioDespeckleDialogAsync(first > 0 ? first : 3, second > 0 ? second : 3);
                break;
            case "convolution-matrix":
                await ShowStudioConvolutionDialogAsync();
                break;
            case "color-curve":
                await ShowStudioColorCurveDialogAsync();
                break;
            case "invert-color":
                await ShowStudioInvertDialogAsync();
                break;
        }
    }

    private Window CreateStudioFilterWindow(string title, double width = 480)
    {
        var dialog = new Window
        {
            Title = title,
            Width = width,
            MinWidth = Math.Min(width, 380),
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Background = Brush("#F4F5F7")
        };
        DialogUiStyles.Apply(dialog);
        return dialog;
    }

    private static ComboBox StudioFilterTargetCombo(int selected = 1, bool includeDefault = false)
    {
        string[] labels = includeDefault
            ? new[] { "使用预设默认通道" }.Concat(StudioFilterTargets).ToArray()
            : StudioFilterTargets;
        return new ComboBox
        {
            ItemsSource = labels,
            SelectedIndex = includeDefault ? 0 : Math.Clamp(selected, 0, StudioFilterTargets.Length - 1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32
        };
    }

    private static ComboBox StudioTiledModeCombo(int selected = 0) =>
        new()
        {
            ItemsSource = StudioTiledModes,
            SelectedIndex = Math.Clamp(selected, 0, StudioTiledModes.Length - 1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32
        };

    private static Grid StudioLabeledRow(string label, Control control)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("140,*"),
            ColumnSpacing = 12
        };
        row.Children.Add(new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    private async Task<bool> ShowStudioFilterDialogCoreAsync(
        Window dialog, StackPanel content, string confirmText = "应用")
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
        var ok = new Button
        {
            Content = confirmText,
            MinWidth = 84,
            Height = 34,
            Background = Brush("#252A34"),
            Foreground = Brush("#FFFFFF")
        };
        cancel.Click += (_, _) => dialog.Close(false);
        ok.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        content.Children.Add(buttons);
        dialog.Content = content;
        return await dialog.ShowDialog<bool>(this);
    }

    private async Task ShowStudioDespeckleDialogAsync(int initialWidth, int initialHeight)
    {
        var dialog = CreateStudioFilterWindow("去杂点（中值滤镜）");
        var width = new NumericUpDown { Minimum = 1, Maximum = 31, Value = Math.Clamp(initialWidth, 1, 31), FormatString = "0" };
        var height = new NumericUpDown { Minimum = 1, Maximum = 31, Value = Math.Clamp(initialHeight, 1, 31), FormatString = "0" };
        var tiled = StudioTiledModeCombo();
        var target = StudioFilterTargetCombo(1);
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        content.Children.Add(new TextBlock { Text = "去杂点", FontSize = 19, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = "使用 LibreSprite 原生中值滤镜去除孤立像素。",
            Foreground = Brush("#596273"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(StudioLabeledRow("宽度", width));
        content.Children.Add(StudioLabeledRow("高度", height));
        content.Children.Add(StudioLabeledRow("边缘处理", tiled));
        content.Children.Add(StudioLabeledRow("作用通道", target));
        if (!await ShowStudioFilterDialogCoreAsync(dialog, content)) return;

        await StudioCommandAsync("filter-despeckle",
            $"{(int)(width.Value ?? 3)} {(int)(height.Value ?? 3)} {tiled.SelectedIndex} {target.SelectedIndex}");
    }

    private async Task ShowStudioInvertDialogAsync()
    {
        var dialog = CreateStudioFilterWindow("颜色反相", 430);
        var target = StudioFilterTargetCombo(1);
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        content.Children.Add(new TextBlock { Text = "颜色反相", FontSize = 19, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = "对当前图层或选区的指定通道执行 LibreSprite 原生反相滤镜。",
            Foreground = Brush("#596273"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(StudioLabeledRow("作用通道", target));
        if (!await ShowStudioFilterDialogCoreAsync(dialog, content)) return;
        await StudioCommandAsync("filter-invert", target.SelectedIndex.ToString(CultureInfo.InvariantCulture));
    }

    private async Task ShowStudioColorCurveDialogAsync()
    {
        var dialog = CreateStudioFilterWindow("颜色曲线", 540);
        dialog.CanResize = true;
        dialog.MinHeight = 520;
        var editor = new StudioCurveEditor
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var target = StudioFilterTargetCombo(1);
        var reset = new Button { Content = "恢复线性", Height = 32, HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => editor.SetPoints(new[] { new Point(0, 0), new Point(255, 255) });

        var content = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        content.Children.Add(new TextBlock { Text = "颜色曲线", FontSize = 19, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = "左键添加或拖动控制点；右键删除中间控制点。",
            Foreground = Brush("#596273")
        });
        content.Children.Add(editor);
        content.Children.Add(reset);
        content.Children.Add(StudioLabeledRow("作用通道", target));
        if (!await ShowStudioFilterDialogCoreAsync(dialog, content)) return;

        string pointsHex = Convert.ToHexString(Encoding.UTF8.GetBytes(editor.ToPointString()));
        await StudioCommandAsync("filter-color-curve",
            pointsHex + " " + target.SelectedIndex.ToString(CultureInfo.InvariantCulture));
    }

    private async Task ShowStudioConvolutionDialogAsync()
    {
        var presets = LoadStudioConvolutionPresets();
        if (presets.Count == 0)
        {
            SetStudioStatusMessage("没有找到 LibreSprite 卷积矩阵预设。");
            return;
        }

        var dialog = CreateStudioFilterWindow("卷积矩阵", 520);
        var preset = new ComboBox
        {
            ItemsSource = presets.Select(x => x.DisplayName).ToArray(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32
        };
        var tiled = StudioTiledModeCombo();
        var target = StudioFilterTargetCombo(includeDefault: true);
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        content.Children.Add(new TextBlock { Text = "卷积矩阵", FontSize = 19, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = "预设来自 LibreSprite 自带卷积矩阵库；计算仍由原生滤镜完成。",
            Foreground = Brush("#596273"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(StudioLabeledRow("矩阵预设", preset));
        content.Children.Add(StudioLabeledRow("边缘处理", tiled));
        content.Children.Add(StudioLabeledRow("作用通道", target));
        if (!await ShowStudioFilterDialogCoreAsync(dialog, content)) return;

        int selected = Math.Clamp(preset.SelectedIndex, 0, presets.Count - 1);
        string nameHex = Convert.ToHexString(Encoding.UTF8.GetBytes(presets[selected].Name));
        int targetCode = target.SelectedIndex <= 0 ? -1 : target.SelectedIndex - 1;
        await StudioCommandAsync("filter-convolution",
            $"{nameHex} {tiled.SelectedIndex} {targetCode}");
    }

    private sealed record StudioConvolutionPreset(string Name, string DisplayName);

    private static List<StudioConvolutionPreset> LoadStudioConvolutionPresets()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "data", "convmatr.def");
        if (!File.Exists(path)) return new List<StudioConvolutionPreset>();

        string source;
        try { source = File.ReadAllText(path); }
        catch (IOException) { return new List<StudioConvolutionPreset>(); }
        catch (UnauthorizedAccessException) { return new List<StudioConvolutionPreset>(); }

        var result = new List<StudioConvolutionPreset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(source,
                     @"(?m)^\s*([A-Za-z][A-Za-z0-9._-]*)\s+\d+\s+\d+\s+\d+\s+\d+"))
        {
            string name = match.Groups[1].Value;
            if (seen.Add(name))
                result.Add(new StudioConvolutionPreset(name, StudioConvolutionName(name)));
        }
        return result;
    }

    private static string StudioConvolutionName(string name)
    {
        if (name == "brightness") return "提高亮度";
        if (name == "contrast") return "增强对比度";
        if (name == "negative") return "负片";
        if (name.StartsWith("blur-", StringComparison.Ordinal))
            return "模糊 · " + name["blur-".Length..]
                .Replace("-hard", "（硬边）")
                .Replace("-left", "（向左）")
                .Replace("-top", "（向上）");
        if (name.StartsWith("sharpen-", StringComparison.Ordinal))
            return "锐化 · " + name["sharpen-".Length..];
        if (name == "edges-find") return "边缘检测";
        if (name == "edges-find-horizontal") return "水平边缘检测";
        if (name == "edges-find-vertical") return "垂直边缘检测";
        if (name == "misc-contour") return "轮廓";
        if (name == "misc-texturize") return "纹理化";
        if (name == "misc-emboss") return "浮雕";
        if (name == "misc-marmolize") return "大理石纹";
        if (name == "misc-rock") return "岩石纹理";
        if (name == "misc-rock-edges") return "岩石边缘";
        if (name.StartsWith("drunk-", StringComparison.Ordinal))
            return "随机抖动 · " + name["drunk-".Length..]
                .Replace("_x", "（交叉）")
                .Replace("_o", "（环形）");
        return name
            .Replace("brightness", "亮度")
            .Replace("contrast", "对比度")
            .Replace("negative", "负片")
            .Replace("blur", "模糊")
            .Replace("sharpen", "锐化")
            .Replace("edges", "边缘")
            .Replace("find", "检测")
            .Replace("horizontal", "水平")
            .Replace("vertical", "垂直")
            .Replace("misc", "效果")
            .Replace("contour", "轮廓")
            .Replace("texturize", "纹理化")
            .Replace("emboss", "浮雕")
            .Replace("marmolize", "大理石")
            .Replace("rock", "岩石")
            .Replace("drunk", "随机抖动")
            .Replace("left", "向左")
            .Replace("right", "向右")
            .Replace("top", "向上")
            .Replace("bottom", "向下")
            .Replace("hard", "硬边")
            .Replace("soft", "柔和")
            .Replace("_x", "（交叉）")
            .Replace("_o", "（环形）")
            .Replace("x", "×")
            .Replace("-", " · ");
    }
}
