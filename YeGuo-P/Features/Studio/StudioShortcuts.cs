using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioShortcutDialogOpen;

    private sealed record StudioShortcutEntry(int Index, string Type, string Target, string Text, string[] Shortcuts);

    private static string StudioShortcutTypeLabel(string type) => type switch
    {
        "command" => "命令",
        "tool" => "工具",
        "quicktool" => "临时工具",
        "action" => "动作",
        _ => "快捷键"
    };

    private static bool IsModifierOnlyKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
            Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    private static string NormalizeShortcutGesture(Key key, KeyModifiers modifiers)
    {
        if (IsModifierOnlyKey(key) || key == Key.None) return "";
        try { return new KeyGesture(key, modifiers).ToString(); }
        catch { return ""; }
    }

    private List<StudioShortcutEntry> ReadStudioShortcutEntries()
    {
        if (string.IsNullOrWhiteSpace(_studioInterfaceText)) return new();
        try
        {
            using JsonDocument json = JsonDocument.Parse(_studioInterfaceText);
            if (!json.RootElement.TryGetProperty("shortcuts", out JsonElement shortcuts) ||
                shortcuts.ValueKind != JsonValueKind.Array) return new();

            return shortcuts.EnumerateArray().Select(item =>
            {
                int index = item.GetProperty("index").GetInt32();
                string type = item.GetProperty("type").GetString() ?? "";
                string target = item.GetProperty("target").GetString() ?? "";
                string text = item.GetProperty("text").GetString() ?? target;
                string[] active = item.TryGetProperty("shortcuts", out JsonElement activeElement) &&
                                  activeElement.ValueKind == JsonValueKind.Array
                    ? activeElement.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
                    : Array.Empty<string>();
                return new StudioShortcutEntry(index, type, target, text, active);
            }).ToList();
        }
        catch (JsonException) { return new(); }
    }

    private async Task<string?> CaptureStudioShortcutAsync(string current)
    {
        var dialog = new Window
        {
            Title = "设置快捷键",
            Width = 420,
            MinWidth = 360,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("#F4F5F7")
        };
        DialogUiStyles.Apply(dialog);

        string captured = "";
        var preview = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(current) ? "等待按键…" : "当前：" + current,
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8)
        };
        var hint = new TextBlock
        {
            Text = "直接按下新的组合键，例如 Ctrl+Shift+S。\nEsc 取消；仅按 Ctrl、Shift、Alt 或 Win 不会保存。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("#667080"),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
        var confirm = new Button { Content = "应用", MinWidth = 84, Height = 34, IsEnabled = false };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        body.Children.Add(new TextBlock { Text = "按下新的快捷键", FontSize = 16, FontWeight = FontWeight.SemiBold });
        body.Children.Add(preview);
        body.Children.Add(hint);
        body.Children.Add(buttons);
        dialog.Content = body;

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close(false);
                e.Handled = true;
                return;
            }
            string gesture = NormalizeShortcutGesture(e.Key, e.KeyModifiers);
            if (gesture.Length == 0) return;
            captured = gesture;
            preview.Text = gesture;
            confirm.IsEnabled = true;
            e.Handled = true;
        };

        bool accepted = await dialog.ShowDialog<bool>(this);
        return accepted && captured.Length > 0 ? captured : null;
    }

    private static string StudioShortcutDisplayName(StudioShortcutEntry entry)
    {
        if (entry.Type is "tool" or "quicktool" && entry.Target.Length > 0)
            return StudioToolLabel(entry.Target).Split(" · ", 2, StringSplitOptions.None)[0];

        string value = entry.Text.Replace("&", "").Trim();
        if (TryLocalizeNativeString(value, out string localized)) value = localized;
        string translated = StudioMenuLabel(value);
        if (!string.Equals(translated, value, StringComparison.Ordinal)) value = translated;
        if (string.IsNullOrWhiteSpace(value)) value = entry.Target.Length > 0 ? entry.Target : "未命名操作";
        return value;
    }

    private async Task ImportStudioShortcutsAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "导入快捷键",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("LibreSprite 快捷键") { Patterns = new[] { "*.aseprite-keys" } },
                    new FilePickerFileType("所有文件") { Patterns = new[] { "*.*" } }
                }
            });
            string? path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            await StudioCommandAsync("shortcut-import", Convert.ToHexString(Encoding.UTF8.GetBytes(path)));
            if (_studioBridge != null) SyncStudioInterface(_studioBridge);
            LibreSpriteStatus.Text = "快捷键已导入。";
        }
        catch (Exception ex) { SetStudioStatusMessage("导入快捷键失败：" + ex.Message); }
    }

    private async Task ExportStudioShortcutsAsync()
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出快捷键",
                SuggestedFileName = "yeguo-shortcuts.aseprite-keys",
                DefaultExtension = "aseprite-keys",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("LibreSprite 快捷键") { Patterns = new[] { "*.aseprite-keys" } }
                }
            });
            string? path = file?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            await StudioCommandAsync("shortcut-export", Convert.ToHexString(Encoding.UTF8.GetBytes(path)));
            LibreSpriteStatus.Text = "快捷键已导出：" + System.IO.Path.GetFileName(path);
        }
        catch (Exception ex) { SetStudioStatusMessage("导出快捷键失败：" + ex.Message); }
    }

    private async Task ShowStudioShortcutEditorAsync()
    {
        if (_studioShortcutDialogOpen) return;
        if (_studioBridge == null)
        {
            LibreSpriteStatus.Text = "请先打开绘图工作台，再设置快捷键。";
            return;
        }

        _studioShortcutDialogOpen = true;
        try
        {
            var dialog = new Window
            {
                Title = "快捷键设置",
                Width = 780,
                Height = 640,
                MinWidth = 620,
                MinHeight = 480,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            var search = new TextBox
            {
                PlaceholderText = "搜索命令、工具或快捷键",
                Height = 36,
                MinHeight = 36,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var listPanel = new StackPanel { Spacing = 8 };
            var listScroll = new ScrollViewer
            {
                Content = listPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            void RebuildRows()
            {
                listPanel.Children.Clear();
                string query = (search.Text ?? "").Trim();
                List<StudioShortcutEntry> entries = ReadStudioShortcutEntries()
                    .OrderBy(x => StudioShortcutTypeLabel(x.Type))
                    .ThenBy(StudioShortcutDisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();

                foreach (StudioShortcutEntry entry in entries)
                {
                    string name = StudioShortcutDisplayName(entry);
                    var currentShortcuts = entry.Shortcuts.ToList();
                    string shortcuts = currentShortcuts.Count == 0 ? "未设置" : string.Join(" / ", currentShortcuts);
                    string haystack = name + " " + entry.Target + " " + shortcuts + " " + StudioShortcutTypeLabel(entry.Type);
                    if (query.Length > 0 && !haystack.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;

                    var row = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("*,190,Auto,Auto"),
                        ColumnSpacing = 8
                    };
                    var namePanel = new StackPanel { Spacing = 2 };
                    namePanel.Children.Add(new TextBlock
                    {
                        Text = name,
                        FontWeight = FontWeight.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    namePanel.Children.Add(new TextBlock
                    {
                        Text = StudioShortcutTypeLabel(entry.Type) + (entry.Target.Length > 0 ? " · " + entry.Target : ""),
                        FontSize = 11,
                        Foreground = Brush("#727B8A"),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    row.Children.Add(namePanel);

                    var shortcutText = new TextBlock
                    {
                        Text = shortcuts,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    Grid.SetColumn(shortcutText, 1);
                    row.Children.Add(shortcutText);

                    Button? clearButton = null;
                    var set = new Button { Content = "设置", MinWidth = 68, Height = 32 };
                    set.Click += async (_, _) =>
                    {
                        string old = currentShortcuts.FirstOrDefault() ?? "";
                        string? next = await CaptureStudioShortcutAsync(old);
                        if (string.IsNullOrWhiteSpace(next) || string.Equals(next, old, StringComparison.OrdinalIgnoreCase)) return;
                        try
                        {
                            if (old.Length > 0)
                            {
                                string oldHex = Convert.ToHexString(Encoding.UTF8.GetBytes(old));
                                await StudioCommandAsync("shortcut-key-remove",
                                    entry.Index.ToString(CultureInfo.InvariantCulture) + " " + oldHex);
                            }
                            string nextHex = Convert.ToHexString(Encoding.UTF8.GetBytes(next));
                            await StudioCommandAsync("shortcut-key-add",
                                entry.Index.ToString(CultureInfo.InvariantCulture) + " " + nextHex);
                            if (currentShortcuts.Count == 0) currentShortcuts.Add(next);
                            else currentShortcuts[0] = next;
                            shortcutText.Text = string.Join(" / ", currentShortcuts);
                            if (clearButton != null) clearButton.IsEnabled = true;
                            LibreSpriteStatus.Text = "快捷键已更新：" + next;
                        }
                        catch (Exception ex) { SetStudioStatusMessage("快捷键更新失败：" + ex.Message); }
                    };
                    Grid.SetColumn(set, 2);
                    row.Children.Add(set);

                    var clear = new Button
                    {
                        Content = "清除",
                        MinWidth = 68,
                        Height = 32,
                        IsEnabled = currentShortcuts.Count > 0
                    };
                    clearButton = clear;
                    clear.Click += async (_, _) =>
                    {
                        string old = currentShortcuts.FirstOrDefault() ?? "";
                        if (old.Length == 0) return;
                        try
                        {
                            string oldHex = Convert.ToHexString(Encoding.UTF8.GetBytes(old));
                            await StudioCommandAsync("shortcut-key-remove",
                                entry.Index.ToString(CultureInfo.InvariantCulture) + " " + oldHex);
                            currentShortcuts.RemoveAt(0);
                            shortcutText.Text = currentShortcuts.Count == 0 ? "未设置" : string.Join(" / ", currentShortcuts);
                            clear.IsEnabled = currentShortcuts.Count > 0;
                            LibreSpriteStatus.Text = "已清除快捷键。";
                        }
                        catch (Exception ex) { SetStudioStatusMessage("清除快捷键失败：" + ex.Message); }
                    };
                    Grid.SetColumn(clear, 3);
                    row.Children.Add(clear);

                    listPanel.Children.Add(new Border
                    {
                        Background = Brush("#FFFFFF"),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(12, 8),
                        Child = row
                    });
                }

                if (listPanel.Children.Count == 0)
                    listPanel.Children.Add(new TextBlock
                    {
                        Text = query.Length == 0 ? "当前没有可编辑的快捷键。" : "没有匹配的快捷键。",
                        Margin = new Thickness(8, 16),
                        Foreground = Brush("#727B8A")
                    });
            }

            search.TextChanged += (_, _) => RebuildRows();

            var import = new Button { Content = "导入", MinWidth = 76, Height = 34 };
            import.Click += async (_, _) =>
            {
                await ImportStudioShortcutsAsync();
                if (_studioBridge != null) SyncStudioInterface(_studioBridge);
                RebuildRows();
            };
            var export = new Button { Content = "导出", MinWidth = 76, Height = 34 };
            export.Click += async (_, _) => await ExportStudioShortcutsAsync();
            var reset = new Button { Content = "恢复默认", MinWidth = 92, Height = 34 };
            reset.Click += async (_, _) =>
            {
                try
                {
                    await StudioCommandAsync("shortcut-reset");
                    SyncStudioInterface(_studioBridge);
                    RebuildRows();
                    LibreSpriteStatus.Text = "快捷键已恢复默认。";
                }
                catch (Exception ex) { SetStudioStatusMessage("恢复默认快捷键失败：" + ex.Message); }
            };
            var close = new Button { Content = "完成", MinWidth = 84, Height = 34 };
            close.Click += (_, _) => dialog.Close();
            var bottom = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8
            };
            bottom.Children.Add(import);
            bottom.Children.Add(export);
            bottom.Children.Add(reset);
            bottom.Children.Add(close);

            var header = new StackPanel { Spacing = 8 };
            header.Children.Add(new TextBlock { Text = "快捷键设置", FontSize = 18, FontWeight = FontWeight.SemiBold });
            header.Children.Add(new TextBlock
            {
                Text = "直接修改 LibreSprite 内核的真实快捷键设置；修改会立即保存。",
                Foreground = Brush("#667080")
            });
            header.Children.Add(search);

            var layout = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                RowSpacing = 12,
                Margin = new Thickness(20)
            };
            layout.Children.Add(header);
            Grid.SetRow(listScroll, 1);
            layout.Children.Add(listScroll);
            Grid.SetRow(bottom, 2);
            layout.Children.Add(bottom);
            dialog.Content = layout;
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    dialog.Close();
                    e.Handled = true;
                }
            };

            RebuildRows();
            await dialog.ShowDialog(this);
        }
        finally { _studioShortcutDialogOpen = false; }
    }
}
