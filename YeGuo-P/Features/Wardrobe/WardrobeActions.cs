using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private void UpdateWardrobeActionButtons()
    {
        if (WardrobeDeleteButton is null || WardrobeRenameButton is null) return;
        bool mode = _wardrobeMode || _diyMode;
        ResetOutfitButton.IsVisible = true;
        UndoButton.IsVisible = true;
        WardrobeDeleteButton.IsVisible = mode;
        WardrobeRenameButton.IsVisible = mode;
        bool hasSelection = _wardrobeMode
            ? !string.IsNullOrWhiteSpace(_selectedWardrobeId) && _wardrobeStore.List().Any(x => x.Id == _selectedWardrobeId)
            : _diyMode && SelectedDiyEntry() != null;
        WardrobeDeleteButton.IsEnabled = hasSelection;
        WardrobeRenameButton.IsEnabled = hasSelection;
    }

    private WardrobeEntry? SelectedWardrobeEntry() =>
        _wardrobeMode ? _wardrobeStore.List().FirstOrDefault(x => x.Id == _selectedWardrobeId) : null;

    private async void WardrobeDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (_diyMode) { await DeleteSelectedDiyAsync(); return; }
        var entry = SelectedWardrobeEntry();
        if (entry is null) return;
        var dialog = new Window
        {
            Title = "删除穿搭", Width = 360, Height = 176,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        DialogUiStyles.Apply(dialog);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消" };
        var confirm = new Button { Content = "确认删除" };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        dialog.Content = new Border
        {
            Background = Brush("#FFFFFF"), Padding = new Thickness(16),
            Child = new StackPanel { Spacing = 16,
                Children = { new TextBlock { Text = "确定删除「" + entry.Name + "」？", TextWrapping = TextWrapping.Wrap }, actions } }
        };
        if (!await dialog.ShowDialog<bool>(this)) return;
        try
        {
            _wardrobeStore.Delete(entry);
            _selectedWardrobeId = null;
            UpdateWardrobeActionButtons();
            Render();
            ShowStatus("已删除：" + entry.Name);
        }
        catch (Exception ex) { ShowStatus("删除失败：" + ex.Message); }
    }

    private async void WardrobeRename_Click(object? sender, RoutedEventArgs e)
    {
        if (_diyMode) { await RenameSelectedDiyAsync(); return; }
        var entry = SelectedWardrobeEntry();
        if (entry is null) return;
        var dialog = new Window
        {
            Title = "重命名穿搭", Width = 400, Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var input = new TextBox { Text = entry.Name, Height = 40, MaxLength = 60,
            SelectionBrush = Brush("#315BD8"), SelectionForegroundBrush = Brushes.White, CaretBrush = Brush("#252A34") };
        DialogUiStyles.Apply(dialog);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消" };
        var confirm = new Button { Content = "保存名称", Background = Brush("#252A34"), Foreground = Brushes.White };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        dialog.Content = new Border
        {
            Background = Brush("#FFFFFF"), Padding = new Thickness(16),
            Child = new StackPanel { Spacing = 12,
                Children = { new TextBlock { Text = "穿搭名称" }, input, actions } }
        };
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        if (!await dialog.ShowDialog<bool>(this)) return;
        try
        {
            _wardrobeStore.Rename(entry, input.Text ?? "");
            Render();
            ShowStatus("已重命名：" + (input.Text ?? "").Trim());
        }
        catch (Exception ex) { ShowStatus("重命名失败：" + ex.Message); }
    }
}
