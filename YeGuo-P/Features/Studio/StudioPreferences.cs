using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioPreferencesDialogOpen;

    private int StudioPreferenceValue(StudioSetting setting)
    {
        return _studioUiState.SettingValues.TryGetValue(setting.Id, out int value)
            ? Math.Clamp(value, setting.Min, setting.Max)
            : setting.Min;
    }

    private async Task ShowStudioPreferencesAsync()
    {
        if (_studioPreferencesDialogOpen) return;
        if (_studioBridge == null)
        {
            LibreSpriteStatus.Text = "请先打开绘图工作台，再调整首选项。";
            return;
        }

        _studioPreferencesDialogOpen = true;
        try
        {
            var dialog = new Window
            {
                Title = "首选项",
                Width = 720,
                Height = 680,
                MinWidth = 600,
                MinHeight = 480,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#F4F5F7")
            };
            DialogUiStyles.Apply(dialog);

            var search = new TextBox
            {
                PlaceholderText = "搜索设置",
                Height = 36,
                MinHeight = 36,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var settingsPanel = new StackPanel { Spacing = 10 };
            var scroll = new ScrollViewer
            {
                Content = settingsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            bool syncing = false;

            async Task ApplySettingAsync(StudioSetting setting, int value)
            {
                if (syncing) return;
                try
                {
                    await StudioCommandAsync("setting",
                        setting.Id + "=" + value.ToString(CultureInfo.InvariantCulture));
                    _studioUiState.SettingValues[setting.Id] = value;
                    LibreSpriteStatus.Text = "已更新：" + setting.Label;
                }
                catch (Exception ex)
                {
                    SetStudioStatusMessage("首选项更新失败：" + ex.Message);
                }
            }

            void Rebuild()
            {
                syncing = true;
                try
                {
                    settingsPanel.Children.Clear();
                    string query = (search.Text ?? "").Trim();
                    IEnumerable<IGrouping<string, StudioSetting>> groups = StudioSettingCatalog.All
                        .Where(setting => query.Length == 0 ||
                            setting.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            setting.Group.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            setting.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                        .GroupBy(setting => setting.Group);

                    foreach (var group in groups)
                    {
                        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 4, 0, 4) };
                        foreach (StudioSetting setting in group)
                        {
                            int current = StudioPreferenceValue(setting);
                            var row = new Grid
                            {
                                ColumnDefinitions = new ColumnDefinitions("*,210"),
                                ColumnSpacing = 12
                            };
                            row.Children.Add(new TextBlock
                            {
                                Text = setting.Label,
                                VerticalAlignment = VerticalAlignment.Center,
                                TextWrapping = TextWrapping.Wrap
                            });

                            Control editor;
                            if (setting.Choices is { Length: 0 })
                            {
                                var toggle = new ToggleButton
                                {
                                    Content = current != 0 ? "开启" : "关闭",
                                    IsChecked = current != 0,
                                    Height = 32,
                                    HorizontalAlignment = HorizontalAlignment.Stretch
                                };
                                toggle.Click += async (_, _) =>
                                {
                                    int next = toggle.IsChecked == true ? 1 : 0;
                                    toggle.Content = next != 0 ? "开启" : "关闭";
                                    toggle.Background = Brush(next != 0 ? "#252A34" : "#FFFFFF");
                                    toggle.Foreground = Brush(next != 0 ? "#FFFFFF" : "#303642");
                                    await ApplySettingAsync(setting, next);
                                };
                                toggle.Background = Brush(current != 0 ? "#252A34" : "#FFFFFF");
                                toggle.Foreground = Brush(current != 0 ? "#FFFFFF" : "#303642");
                                editor = toggle;
                            }
                            else if (setting.Choices is { Length: > 0 })
                            {
                                int selected = Array.IndexOf(setting.Values, current);
                                var combo = new ComboBox
                                {
                                    ItemsSource = setting.Choices,
                                    SelectedIndex = selected >= 0 ? selected : 0,
                                    Height = 32,
                                    MinHeight = 32,
                                    HorizontalAlignment = HorizontalAlignment.Stretch
                                };
                                combo.SelectionChanged += async (_, _) =>
                                {
                                    if (combo.SelectedIndex < 0 || combo.SelectedIndex >= setting.Values.Length) return;
                                    await ApplySettingAsync(setting, setting.Values[combo.SelectedIndex]);
                                };
                                editor = combo;
                            }
                            else
                            {
                                var number = new NumericUpDown
                                {
                                    Minimum = setting.Min,
                                    Maximum = setting.Max,
                                    Value = current,
                                    Height = 32,
                                    MinHeight = 32,
                                    FormatString = "0",
                                    HorizontalAlignment = HorizontalAlignment.Stretch
                                };
                                number.ValueChanged += async (_, e) =>
                                {
                                    int next = (int)(e.NewValue ?? current);
                                    await ApplySettingAsync(setting, next);
                                };
                                editor = number;
                            }

                            ToolTip.SetTip(editor, setting.Id);
                            Grid.SetColumn(editor, 1);
                            row.Children.Add(editor);
                            body.Children.Add(row);
                        }

                        settingsPanel.Children.Add(new Expander
                        {
                            Header = group.Key,
                            Content = body,
                            IsExpanded = query.Length > 0 || group.Key is "笔刷" or "画布操作" or "播放",
                            HorizontalAlignment = HorizontalAlignment.Stretch
                        });
                    }

                    if (settingsPanel.Children.Count == 0)
                    {
                        settingsPanel.Children.Add(new TextBlock
                        {
                            Text = "没有匹配的设置。",
                            Margin = new Thickness(8, 16),
                            Foreground = Brush("#727B8A")
                        });
                    }
                }
                finally { syncing = false; }
            }

            search.TextChanged += (_, _) => Rebuild();

            var header = new StackPanel { Spacing = 8 };
            header.Children.Add(new TextBlock
            {
                Text = "绘图首选项",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold
            });
            header.Children.Add(new TextBlock
            {
                Text = "这些控件直接读写 LibreSprite 内核的真实绘图、选区、网格、动画残影和播放设置。",
                Foreground = Brush("#667080"),
                TextWrapping = TextWrapping.Wrap
            });
            header.Children.Add(new TextBlock
            {
                Text = "当前工具：" + StudioToolLabel(_studioUiState.ActiveToolId),
                Foreground = Brush("#727B8A")
            });
            header.Children.Add(search);

            var close = new Button { Content = "完成", MinWidth = 84, Height = 34 };
            close.Click += (_, _) => dialog.Close();
            var bottom = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            bottom.Children.Add(close);

            var layout = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                RowSpacing = 12,
                Margin = new Thickness(20)
            };
            layout.Children.Add(header);
            Grid.SetRow(scroll, 1);
            layout.Children.Add(scroll);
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

            Rebuild();
            await dialog.ShowDialog(this);
        }
        finally { _studioPreferencesDialogOpen = false; }
    }
}
