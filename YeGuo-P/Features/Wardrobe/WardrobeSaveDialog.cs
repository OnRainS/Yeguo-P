using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private async void SaveCurrentWardrobe_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new Window
        {
            Title = "保存到我的衣柜",
            Width = 400,
            Height = 256,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            CanResize = false
        };

        DialogUiStyles.Apply(dialog);        var input = new TextBox
        {
            Text = "我的穿搭 " + DateTime.Now.ToString("MMdd HHmm"),
            Height = 40,
            MaxLength = 60,
            SelectionBrush = Brush("#315BD8"),
            SelectionForegroundBrush = Brushes.White,
            CaretBrush = Brush("#252A34")
        };
        var error = new TextBlock
        {
            FontSize = 12,
            Foreground = Brush("#B42318"),
            IsVisible = false
        };
        var overwrite = new CheckBox
        {
            Content = "覆盖同名搭配（替换原有十槽位数据）",
            IsChecked = false,
            FontSize = 12
        };        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        var cancel = new Button { Content = "取消", Height = 32, CornerRadius = new CornerRadius(8) };
        var confirm = new Button
        {
            Content = "保存到衣柜", Height = 32, CornerRadius = new CornerRadius(8),
            Background = Brush("#252A34"), Foreground = Brushes.White
        };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) =>
        {
            string name = (input.Text ?? "").Trim();
            if (name.Length is < 1 or > 60)
            {
                error.Text = "请输入 1–60 个字符的名称。";
                error.IsVisible = true;
                return;
            }
            var existing = _wardrobeStore.List().FirstOrDefault(x =>
                string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (existing != null && overwrite.IsChecked != true)
            {
                error.Text = "衣柜里已有同名搭配。勾选覆盖或更换名称。";
                error.IsVisible = true;
                return;
            }
            dialog.Close(true);
        };
        input.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                args.Handled = true;
            }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        dialog.Content = new Border
        {
            Background = Brushes.White,
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "穿搭名称", FontSize = 13 },
                    input, overwrite, error,
                    buttons
                }
            }
        };
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        if (!await dialog.ShowDialog<bool>(this)) return;
        SaveCurrentWardrobe((input.Text ?? "").Trim());
    }
}
