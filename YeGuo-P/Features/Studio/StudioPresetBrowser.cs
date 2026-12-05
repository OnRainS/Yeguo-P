using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private StudioPalettePreset[]? _studioAllPresets;
    private StudioPalettePreset[] _studioShownPresets = Array.Empty<StudioPalettePreset>();
    private string _studioUserPaletteDirectory = "";

    private void SyncStudioUserPaletteDirectory(JsonElement root)
    {
        string directory = root.TryGetProperty("userPaletteDir", out var value)
            ? value.GetString() ?? ""
            : "";
        if (string.Equals(directory, _studioUserPaletteDirectory, StringComparison.OrdinalIgnoreCase)) return;
        _studioUserPaletteDirectory = directory;
        _studioAllPresets = null;
        InitializeStudioPresets();
    }

    private void InitializeStudioPresets()
    {
        if (_studioAllPresets != null) return;
        string builtIn = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "data", "palettes");
        var bundled = StudioPalettePresets.Load(builtIn, builtIn: true);
        var custom = string.IsNullOrWhiteSpace(_studioUserPaletteDirectory)
            ? Array.Empty<StudioPalettePreset>()
            : StudioPalettePresets.LoadUser(_studioUserPaletteDirectory);
        _studioAllPresets = bundled.Concat(custom)
            .OrderBy(x => x.IsBuiltIn ? 0 : 1)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        StudioPresetExpander.Header = $"调色板资源库 · 内置 {bundled.Length} / 自定义 {custom.Length}";
        FilterStudioPresets();
    }

    private void ReloadStudioPresetLibrary()
    {
        _studioAllPresets = null;
        InitializeStudioPresets();
    }

    private void FilterStudioPresets()
    {
        if (_studioAllPresets == null) return;
        string search = (StudioPresetSearch.Text ?? "").Trim();
        _studioShownPresets = _studioAllPresets.Where(x =>
            x.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            x.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        StudioPresetPicker.ItemsSource = _studioShownPresets.Select(x =>
            $"{(x.IsBuiltIn ? "内置" : "我的")} · {x.Name}" +
            (x.Colors.Length > 0 ? $" · {x.Colors.Length} 色" : "")).ToArray();
        StudioPresetPicker.SelectedIndex = _studioShownPresets.Length > 0 ? 0 : -1;
        RefreshStudioPresetPreview();
    }

    private async Task ApplyStudioPalettePresetAsync(StudioPalettePreset preset)
    {
        if (preset.IsBuiltIn)
            await StudioCommandAsync("palette-preset", preset.Id);
        else if (!string.IsNullOrWhiteSpace(preset.SourcePath))
            await StudioCommandAsync("palette-load", Convert.ToHexString(Encoding.UTF8.GetBytes(preset.SourcePath)));
    }

    private void OpenStudioPresetMenu(Button anchor)
    {
        InitializeStudioPresets();
        var menu = new ContextMenu();
        var builtIn = new MenuItem { Header = "内置调色板" };
        var custom = new MenuItem { Header = "我的调色板" };
        foreach (var preset in _studioAllPresets ?? Array.Empty<StudioPalettePreset>())
        {
            var item = new MenuItem
            {
                Header = $"{preset.Name}" + (preset.Colors.Length > 0 ? $" · {preset.Colors.Length} 色" : "")
            };
            item.Click += async (_, e) =>
            {
                e.Handled = true;
                menu.Close();
                await ApplyStudioPalettePresetAsync(preset);
            };
            (preset.IsBuiltIn ? builtIn : custom).Items.Add(item);
        }
        menu.Items.Add(builtIn);
        menu.Items.Add(custom);
        menu.Items.Add(new Separator());

        var saveCurrent = new MenuItem
        {
            Header = "保存当前到我的调色板",
            IsEnabled = !string.IsNullOrWhiteSpace(_studioUserPaletteDirectory)
        };
        saveCurrent.Click += (_, e) =>
        {
            e.Handled = true;
            menu.Close();
            StudioPresetSave_Click(null, new RoutedEventArgs());
        };
        menu.Items.Add(saveCurrent);

        var import = new MenuItem
        {
            Header = "导入到我的调色板",
            IsEnabled = !string.IsNullOrWhiteSpace(_studioUserPaletteDirectory)
        };
        import.Click += (_, e) =>
        {
            e.Handled = true;
            menu.Close();
            StudioPresetImport_Click(null, new RoutedEventArgs());
        };
        menu.Items.Add(import);

        if (custom.Items.Count > 0)
        {
            var delete = new MenuItem { Header = "删除我的调色板" };
            foreach (var preset in (_studioAllPresets ?? Array.Empty<StudioPalettePreset>()).Where(x => !x.IsBuiltIn))
            {
                var item = new MenuItem { Header = preset.Name };
                item.Click += async (_, e) =>
                {
                    e.Handled = true;
                    menu.Close();
                    if (string.IsNullOrWhiteSpace(preset.SourcePath)) return;
                    if (!await ConfirmDiyAsync("删除调色板", $"确认删除“{preset.Name}”？")) return;
                    try
                    {
                        File.Delete(preset.SourcePath);
                        ReloadStudioPresetLibrary();
                        SetStudioStatusMessage("已删除调色板：" + preset.Name);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        SetStudioStatusMessage("删除调色板失败：" + ex.Message);
                    }
                };
                delete.Items.Add(item);
            }
            menu.Items.Add(delete);
        }

        var folder = new MenuItem
        {
            Header = "打开我的调色板目录",
            IsEnabled = !string.IsNullOrWhiteSpace(_studioUserPaletteDirectory)
        };
        folder.Click += (_, e) =>
        {
            e.Handled = true;
            menu.Close();
            StudioPresetFolder_Click(null, new RoutedEventArgs());
        };
        menu.Items.Add(folder);

        anchor.ContextMenu = menu;
        menu.Open(anchor);
    }

    private void StudioPresetSearch_Changed(object? sender, TextChangedEventArgs e) => FilterStudioPresets();
    private void StudioPresetPicker_Changed(object? sender, SelectionChangedEventArgs e) => RefreshStudioPresetPreview();

    private void RefreshStudioPresetPreview()
    {
        StudioPresetPreview.Children.Clear();
        int index = StudioPresetPicker.SelectedIndex;
        bool selected = index >= 0 && index < _studioShownPresets.Length;
        StudioPresetApply.IsEnabled = selected;
        StudioPresetDelete.IsEnabled = selected && !_studioShownPresets[index].IsBuiltIn;
        StudioPresetFolder.IsEnabled = !string.IsNullOrWhiteSpace(_studioUserPaletteDirectory);
        if (!selected)
        {
            StudioPresetDescription.Text = "没有匹配的调色板。";
            return;
        }

        var preset = _studioShownPresets[index];
        foreach (string color in preset.Colors)
        {
            var swatch = new Border { Width = 16, Height = 16, Background = Brush(color) };
            ToolTip.SetTip(swatch, color);
            StudioPresetPreview.Children.Add(swatch);
        }
        string source = preset.IsBuiltIn ? "内置" : "我的调色板";
        string preview = preset.Colors.Length > 0 ? $"{preset.Colors.Length} 色" : "由原生内核读取";
        StudioPresetDescription.Text = $"{source} · {preset.Name} · {preview}；应用支持撤销。";
    }

    private async void StudioPresetApply_Click(object? sender, RoutedEventArgs e)
    {
        int index = StudioPresetPicker.SelectedIndex;
        if (index < 0 || index >= _studioShownPresets.Length) return;
        await ApplyStudioPalettePresetAsync(_studioShownPresets[index]);
    }

    private async void StudioPresetSave_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioBridge == null || string.IsNullOrWhiteSpace(_studioUserPaletteDirectory))
        {
            SetStudioStatusMessage("原生调色板资源目录尚未准备好。");
            return;
        }

        var dialog = new Window
        {
            Title = "保存到我的调色板",
            Width = 400,
            Height = 230,
            MinWidth = 360,
            MinHeight = 210,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        DialogUiStyles.Apply(dialog);
        var name = new TextBox { PlaceholderText = "输入调色板名称", Height = 36 };
        var cancel = new Button { Content = "取消", MinWidth = 88 };
        var save = new Button { Content = "保存", MinWidth = 88 };
        cancel.Click += (_, _) => dialog.Close(false);
        save.Click += (_, _) => dialog.Close(true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "名称" });
        panel.Children.Add(name);
        panel.Children.Add(new TextBlock { Text = "将使用 LibreSprite 原生调色板格式保存到用户资源目录。", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        panel.Children.Add(buttons);
        dialog.Content = panel;
        if (!await dialog.ShowDialog<bool>(this)) return;

        string clean = (name.Text ?? "").Trim();
        foreach (char invalid in Path.GetInvalidFileNameChars()) clean = clean.Replace(invalid, '_');
        if (string.IsNullOrWhiteSpace(clean))
        {
            SetStudioStatusMessage("调色板名称不能为空。");
            return;
        }

        Directory.CreateDirectory(_studioUserPaletteDirectory);
        string path = Path.Combine(_studioUserPaletteDirectory, clean + ".gpl");
        if (File.Exists(path) && !await ConfirmDiyAsync("覆盖调色板", $"“{clean}”已存在，是否覆盖？")) return;
        if (await StudioCommandAsync("palette-save", Convert.ToHexString(Encoding.UTF8.GetBytes(path))))
        {
            ReloadStudioPresetLibrary();
            SetStudioStatusMessage("已保存到我的调色板：" + clean);
        }
    }

    private async void StudioPresetImport_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_studioUserPaletteDirectory)) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入到我的调色板",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("调色板文件") { Patterns = new[] { "*.gpl", "*.ase", "*.pal", "*.col" } }
            }
        });
        string? source = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(source)) return;
        Directory.CreateDirectory(_studioUserPaletteDirectory);
        string target = Path.Combine(_studioUserPaletteDirectory, Path.GetFileName(source));
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(target) && !await ConfirmDiyAsync("覆盖调色板", $"“{Path.GetFileName(source)}”已存在，是否覆盖？")) return;
            File.Copy(source, target, overwrite: true);
        }
        ReloadStudioPresetLibrary();
        SetStudioStatusMessage("已导入到我的调色板：" + Path.GetFileNameWithoutExtension(target));
    }

    private async void StudioPresetDelete_Click(object? sender, RoutedEventArgs e)
    {
        int index = StudioPresetPicker.SelectedIndex;
        if (index < 0 || index >= _studioShownPresets.Length) return;
        var preset = _studioShownPresets[index];
        if (preset.IsBuiltIn || string.IsNullOrWhiteSpace(preset.SourcePath)) return;
        if (!await ConfirmDiyAsync("删除调色板", $"确认删除“{preset.Name}”？")) return;
        try
        {
            File.Delete(preset.SourcePath);
            ReloadStudioPresetLibrary();
            SetStudioStatusMessage("已删除调色板：" + preset.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStudioStatusMessage("删除调色板失败：" + ex.Message);
        }
    }

    private void StudioPresetFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_studioUserPaletteDirectory)) return;
        Directory.CreateDirectory(_studioUserPaletteDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_studioUserPaletteDirectory}\"") { UseShellExecute = true });
    }
}
