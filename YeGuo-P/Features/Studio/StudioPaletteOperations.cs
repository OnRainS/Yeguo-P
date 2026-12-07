using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using System.Text.Json;
using Avalonia.Controls;
namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private readonly List<MenuItem> _studioRemapMenus = new();
    private readonly List<(MenuItem Item, int Mode)> _studioSelectorMenuItems = new();

    private static StudioColorSpectrum.SelectorMode StudioSelectorMode(int mode) => mode switch
    {
        2 => StudioColorSpectrum.SelectorMode.RgbWheel,
        3 => StudioColorSpectrum.SelectorMode.RybWheel,
        4 => StudioColorSpectrum.SelectorMode.TintShadeTone,
        _ => StudioColorSpectrum.SelectorMode.Spectrum
    };

    private void ApplyStudioColorMode(int mode)
    {
        StudioSpectrum.SelectedSelectorMode = StudioSelectorMode(mode);
        StudioSpectrum.UseRybHueWheel = mode == 3;
        foreach (var (item, value) in _studioSelectorMenuItems)
            item.Icon = value == mode ? new TextBlock { Text = "✓" } : null;
    }

    private void SyncStudioColorMode(JsonElement root)
    {
        var values = root.GetProperty("settings");
        if (values.TryGetProperty("color-selector", out var selector))
            ApplyStudioColorMode(selector.GetInt32());
        if (values.TryGetProperty("color-wheel-discrete", out var discrete))
            StudioSpectrum.DiscreteWheel = discrete.GetInt32() != 0;
        if (values.TryGetProperty("color-wheel-harmony", out var harmony))
            StudioSpectrum.SelectedHarmony = (StudioColorSpectrum.HarmonyMode)Math.Clamp(harmony.GetInt32(), 0, 7);
    }

    private async Task SelectStudioColorModeAsync(int mode)
    {
        if (await StudioCommandAsync("setting", $"color-selector={mode}"))
        {
            ApplyStudioColorMode(mode);
            StudioQuickColorExpander.IsExpanded = true;
            await PollStudioAsync();
        }
    }
    private async void StudioSpectrum_Mode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && int.TryParse(tag, out int mode))
            await SelectStudioColorModeAsync(mode);
    }

    private async Task<bool> SelectStudioPaletteRangeAsync(int first, int last)
    {
        int count = _studioUiState.PaletteColors.Count;
        if (count < 1) return false;
        first = Math.Clamp(first, 0, count - 1);
        last = Math.Clamp(last, 0, count - 1);
        if (!await StudioCommandAsync("palette-range", $"{first} {last}")) return false;
        _studioUiState.PaletteAnchor = first;
        await PollStudioAsync();
        return true;
    }

    private async Task<bool> PromptStudioPaletteRangeAsync()
    {
        int count = _studioUiState.PaletteColors.Count;
        if (count < 2) { SetStudioStatusMessage("调色板至少需要两个颜色。"); return false; }
        var start = new NumericUpDown { Minimum = 1, Maximum = count, Value = Math.Clamp(_studioUiState.SelectedPaletteIndex + 1, 1, count - 1), FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        var end = new NumericUpDown { Minimum = 1, Maximum = count, Value = Math.Min(count, (int)(start.Value ?? 1) + 4), FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        var window = new Window { Title = "选择色段", Width = 370, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogUiStyles.Apply(window);
        var ok = new Button { Content = "选择", IsDefault = true, Background = Brush("#252A34"), Foreground = Brushes.White };
        var cancel = new Button { Content = "取消", IsCancel = true };
        void Validate() => ok.IsEnabled = start.Value != null && end.Value != null && start.Value != end.Value;
        start.ValueChanged += (_, _) => Validate();
        end.ValueChanged += (_, _) => Validate();
        cancel.Click += (_, _) => window.Close(false);
        ok.Click += (_, _) => window.Close(true);
        window.Content = new StackPanel { Margin = new Thickness(20), Spacing = 10, Children = {
            new TextBlock { Text = "选择两个端点及其间的所有颜色。也可以在色板中单击起点、按住 Shift 点击终点。", TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "起始色号" }, start, new TextBlock { Text = "结束色号" }, end,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } }
        }};
        Validate();
        if (!await window.ShowDialog<bool>(this)) return false;
        return await SelectStudioPaletteRangeAsync((int)start.Value!.Value - 1, (int)end.Value!.Value - 1);
    }

    private async Task ShowStudioPaletteSizeAsync()
    {
        int count = _studioUiState.PaletteColors.Count;
        if (count == 0) { SetStudioStatusMessage("请先打开绘图工程。"); return; }
        int limit = _studioUiState.PaletteLimit;
        var number = new NumericUpDown { Minimum = 1, Maximum = limit, Value = Math.Min(count, limit), FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        var window = new Window { Title = "调色板大小", Width = 380, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogUiStyles.Apply(window);
        var cancel = new Button { Content = "取消", IsCancel = true };
        var ok = new Button { Content = "确定", IsDefault = true, Background = Brush("#252A34"), Foreground = Brushes.White };
        var info = new TextBlock { FontSize = 12, Foreground = Brush("#64748B"), TextWrapping = TextWrapping.Wrap };
        void Update() {
            ok.IsEnabled = number.Value is >= 1 && number.Value <= limit;
            info.Text = number.Value < count ? "缩小会移除末尾颜色，支持撤销。" : $"当前 {count} 色；可设置 1–{limit} 色。";
        }
        number.ValueChanged += (_, _) => Update();
        cancel.Click += (_, _) => window.Close(false);
        ok.Click += (_, _) => window.Close(true);
        window.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = {
            new TextBlock { Text = "颜色数量", FontSize = 16, FontWeight = FontWeight.SemiBold }, number, info,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } }
        }};
        Update();
        if (!await window.ShowDialog<bool>(this) || number.Value == null || number.Value == count) return;
        if (await StudioCommandAsync("palette-size", ((int)number.Value.Value).ToString(CultureInfo.InvariantCulture)))
        {
            await PollStudioAsync();
            SetStudioStatusMessage($"调色板已调整为 {(int)number.Value.Value} 色。");
        }
    }
    private void AddStudioPaletteOperations(ContextMenu menu, bool wrap = true)
    {
        var operations = new MenuItem { Header = "色段操作" };
        ItemsControl target = wrap ? operations : menu;
        void Add(ItemsControl parent, string title, string arg)
        {
            var item = new MenuItem { Header = title };
            item.Click += async (_, e) =>
            {
                e.Handled = true;
                if (arg == "gradient" && (!_studioUiState.HasPaletteRange || _studioUiState.PaletteSelection.Count < 2))
                    if (!await PromptStudioPaletteRangeAsync()) return;
                if (await StudioCommandAsync("palette-operation", arg)) await PollStudioAsync();
            };
            parent.Items.Add(item);
        }
        var select = new MenuItem { Header = "选择色段…" };
        select.Click += async (_, e) => { e.Handled = true; await PromptStudioPaletteRangeAsync(); };
        target.Items.Add(select);
        Add(target, "生成渐变…", "gradient");
        Add(target, "反转颜色顺序", "reverse");
        var sort = new MenuItem { Header = "排序" };
        foreach (var (label, id) in new[] { ("色相",4),("饱和度",5),("明度",6),("亮度",8),("红色",0),("绿色",1),("蓝色",2),("透明度",3) })
        {
            var channel = new MenuItem { Header = label };
            Add(channel, "升序", id + " 1");
            Add(channel, "降序", id + " 0");
            sort.Items.Add(channel);
        }
        target.Items.Add(sort);
        var remap = new MenuItem { Header = "重映射像素索引（尽量保留原色）", IsEnabled = false };
        remap.Click += async (_, e) => { e.Handled = true; await StudioCommandAsync("palette-operation", "remap"); };
        target.Items.Add(remap);
        _studioRemapMenus.Add(remap);
        if (wrap) menu.Items.Insert(0, operations);
    }
    private void ApplyStudioPaletteOperationState()
    {
        foreach (var item in _studioRemapMenus)
            item.IsEnabled = _studioUiState.CanRemapPalette;
    }

    private void SyncStudioPaletteOperations(JsonElement root)
    {
        int size = root.GetProperty("paletteEntrySize").GetInt32();
        _studioUiState.PaletteSize = size <= 7 ? 24 : size <= 11 ? 32 : 48;
        _studioUiState.CanRemapPalette = root.GetProperty("canRemap").GetBoolean();
        ApplyStudioPaletteOperationState();
    }
}
