using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using Avalonia.Platform.Storage;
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
            if ((item.Icon != null) != (value == mode)) item.Icon = value == mode ? new TextBlock { Text = "✓" } : null;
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

    private long _studioPaletteSelectionSerial;
    private bool _studioPaletteSelectionPending;
    private Task<bool> SelectStudioPaletteEntryAsync(int index) => SelectStudioPaletteAsync(index, index, true);
    private Task<bool> SelectStudioPaletteRangeAsync(int first, int last) => SelectStudioPaletteAsync(first, last, false);

    private async Task<bool> SelectStudioPaletteAsync(int first, int last, bool single)
    {
        var bridge = _studioBridge;
        var state = _studioUiState;
        int count = state.PaletteColors.Count;
        if (bridge == null || count < 1) return false;
        first = Math.Clamp(first, 0, count - 1);
        last = Math.Clamp(last, 0, count - 1);
        long serial = ++_studioPaletteSelectionSerial;
        _studioPaletteSelectionPending = true;
        state.PaletteAnchor = first;
        state.SelectedPaletteIndex = single ? first : last;
        state.PaletteSelection.Clear();
        for (int i = Math.Min(first,last); i <= Math.Max(first,last); i++) state.PaletteSelection.Add(i);
        state.HasPaletteRange = !single && first != last;
        state.PaletteRangeStart = Math.Min(first,last);
        state.PaletteRangeEnd = Math.Max(first,last);
        bool wasSync = _studioUiSync;
        _studioUiSync = true;
        try
        {
            ApplyStudioPaletteEditorState();
            if (single)
            {
                state.ForegroundHex = state.PaletteColors[first];
                ApplyStudioForegroundState();
            }
        }
        finally { _studioUiSync = wasSync; }
        try
        {
            return await StudioCommandAsync(single ? "palette-pick" : "palette-range",
                single ? first.ToString(CultureInfo.InvariantCulture) : $"{first} {last}");
        }
        finally
        {
            if (serial == _studioPaletteSelectionSerial)
            {
                _studioPaletteSelectionPending = false;
                if (ReferenceEquals(_studioBridge, bridge))
                {
                    // Read only authoritative palette state, not the timeline or preview export.
                    try
                    {
                        using var snapshot = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath,"interface.json")));
                        var previous = _studioUiSync; _studioUiSync = true;
                        try
                        {
                            SyncStudioPaletteEditor(snapshot.RootElement);
                            state.ForegroundHex = snapshot.RootElement.GetProperty("color").GetString() ?? "#000000";
                            ApplyStudioForegroundState();
                        }
                        finally { _studioUiSync = previous; }
                    }
                    catch (Exception ex) when (ex is System.IO.IOException or JsonException or InvalidOperationException) { }
                }
            }
        }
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
    private async Task LoadStudioPaletteFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开调色板", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("调色板文件") { Patterns = new[] { "*.ase", "*.aseprite", "*.gpl", "*.pal", "*.col", "*.png" } } }
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null && await StudioCommandAsync("palette-load", Convert.ToHexString(Encoding.UTF8.GetBytes(path))))
            await PollStudioAsync();
    }

    private async Task SaveStudioPaletteFileAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "保存调色板", SuggestedFileName = "Palette.ase", DefaultExtension = "ase",
            FileTypeChoices = new[] { new FilePickerFileType("ASE（保留透明度）") { Patterns = new[] { "*.ase" } },
                new FilePickerFileType("GIMP 调色板") { Patterns = new[] { "*.gpl" } },
                new FilePickerFileType("PAL 调色板") { Patterns = new[] { "*.pal" } } }
        });
        string? path = file?.TryGetLocalPath();
        if (path != null && await StudioCommandAsync("palette-save", Convert.ToHexString(Encoding.UTF8.GetBytes(path))))
            SetStudioStatusMessage("调色板已保存。");
    }

    private async Task ShowStudioPaletteQuantizationAsync()
    {
        int count = _studioUiState.PaletteColors.Count;
        if (count < 1) return;
        bool hasRange = _studioUiState.HasPaletteRange && _studioUiState.PaletteSelection.Count > 1;
        var mode = new ComboBox { ItemsSource = hasRange ? new[] { "新建调色板", "替换当前调色板", "填充所选色段" } : new[] { "新建调色板", "替换当前调色板" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var number = new NumericUpDown { Minimum = 1, Maximum = _studioUiState.PaletteLimit, Value = Math.Min(256, _studioUiState.PaletteLimit), HorizontalAlignment = HorizontalAlignment.Stretch, FormatString = "0" };
        var alpha = new CheckBox { Content = "保留透明通道", IsChecked = true };
        var window = new Window { Title = "从当前精灵图生成调色板", Width = 410, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogUiStyles.Apply(window);
        var ok = new Button { Content = "生成", IsDefault = true, Background = Brush("#252A34"), Foreground = Brushes.White };
        var cancel = new Button { Content = "取消", IsCancel = true };
        var quantity = new StackPanel { Spacing = 6, Children = { new TextBlock { Text = "颜色数量" }, number } };
        mode.SelectionChanged += (_, _) => quantity.IsVisible = mode.SelectedIndex == 0;
        ok.Click += (_, _) => window.Close(true);
        cancel.Click += (_, _) => window.Close(false);
        window.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = {
            new TextBlock { Text = "从工程实际像素提取颜色，支持撤销。", TextWrapping = TextWrapping.Wrap },
            mode, quantity, alpha,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } }
        }};
        if (!await window.ShowDialog<bool>(this)) return;
        int first = hasRange ? _studioUiState.PaletteRangeStart + 1 : 1;
        int last = hasRange ? _studioUiState.PaletteRangeEnd + 1 : 1;
        if (await StudioCommandAsync("color-quantization", $"{mode.SelectedIndex} {(int)(number.Value ?? 256)} {(alpha.IsChecked == true ? 1 : 0)} {Math.Min(first,last)} {Math.Max(first,last)}"))
            await PollStudioAsync();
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
