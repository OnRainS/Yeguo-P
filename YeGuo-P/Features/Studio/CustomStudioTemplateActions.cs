using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _customTemplateDialogOpen;

    private async void SaveCurrentAsTemplate_Click(object? sender, RoutedEventArgs e)
    {
        if (_customTemplateDialogOpen || _studioBridge is not { } bridge) return;
        _customTemplateDialogOpen = true;
        try
        {
            using var before = ReadStudioCloseState(bridge);
            var root = before.RootElement;
            string path = root.GetProperty("project").GetString() ?? "";
            int id = root.GetProperty("documentId").GetInt32();
            long generation = root.GetProperty("editGeneration").GetInt64();
            bool dirty = root.GetProperty("documents").EnumerateArray().Any(d => d.GetProperty("id").GetInt32() == id && d.GetProperty("dirty").GetBoolean());
            if (dirty)
            {
                SetStudioStatusMessage("请先通过文件菜单保存工程，再另存为自制模板。", 12000);
                return;
            }
            var validated = CustomStudioTemplates.Validate(path, Path.GetFileNameWithoutExtension(path));
            var dialog = new Window { Title = "保存为自制模板", Width = 448, SizeToContent = SizeToContent.Height,
                CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            DialogUiStyles.Apply(dialog);
            var name = new TextBox { Text = StudioTabDisplayName(Path.GetFileName(path)), PlaceholderText = "模板名称", MaxLength = 48 };
            var error = new TextBlock { Foreground = Brush("#9B3434"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
            var body = new StackPanel { Margin = new Thickness(24), Spacing = 8 };
            body.Children.Add(new TextBlock { Text = "保留当前工程的图层、帧和服装映射。以后使用时会创建副本，不修改原模板。", TextWrapping = TextWrapping.Wrap });
            body.Children.Add(name); body.Children.Add(error);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消" };
            var save = new Button { Content = "保存模板", Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
            cancel.Click += (_, _) => dialog.Close(false);
            save.Click += (_, _) => {
                if (string.IsNullOrWhiteSpace(name.Text) || name.Text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) {
                    error.Text = "请输入有效的模板名称。"; error.IsVisible = true; return;
                }
                dialog.Close(true);
            };
            row.Children.Add(cancel); row.Children.Add(save); body.Children.Add(row);
            dialog.Content = body;
            if (!await dialog.ShowDialog<bool>(this)) return;
            if (_studioBridge != bridge) return;
            using var after = ReadStudioCloseState(bridge);
            var current = after.RootElement;
            if (current.GetProperty("documentId").GetInt32() != id || current.GetProperty("editGeneration").GetInt64() != generation ||
                current.GetProperty("project").GetString() != path)
            { SetStudioStatusMessage("工程在确认期间发生变化，请保存后重试。", 12000); return; }
            CustomStudioTemplates.Save(validated.Project, name.Text!);
            SetStudioStatusMessage("已保存自制模板，可从自制模板列表再次创建。", 12000);
        }
        catch (Exception ex) { SetStudioStatusMessage("保存自制模板失败：" + ex.Message, 12000); }
        finally { _customTemplateDialogOpen = false; }
    }

    private async void OpenCustomTemplates_Click(object? sender, RoutedEventArgs e)
    {
        if (_customTemplateDialogOpen || _preparingLibreSprite || _studioCreatingTemplate || _studioImportingAsset) return;
        _customTemplateDialogOpen = true;
        try
        {
            var dialog = new Window { Title = "自制模板", Width = 512, SizeToContent = SizeToContent.Height,
                CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            DialogUiStyles.Apply(dialog);
            var body = new StackPanel { Margin = new Thickness(24), Spacing = 8 };
            var choice = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            var message = new TextBlock { Foreground = Brush("#64748B"), TextWrapping = TextWrapping.Wrap };
            var create = new Button { Content = "创建副本", Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
            var import = new Button { Content = "导入模板" };
            var cancel = new Button { Content = "关闭" };
            void Refresh(CustomStudioTemplate? selected = null)
            {
                var entries = CustomStudioTemplates.List();
                choice.ItemsSource = entries;
                choice.SelectedIndex = selected == null ? (entries.Length > 0 ? 0 : -1) : Array.FindIndex(entries, x => x.Project == selected.Project);
                choice.IsVisible = entries.Length > 0;
                create.IsEnabled = entries.Length > 0;
                message.Text = entries.Length == 0
                    ? "暂无自制模板。完成一个服装工程后，可通过文件菜单另存为自制模板；也可以导入带服装映射的工程。"
                    : "选择模板后创建独立副本。模板原件不会被修改。";
            }
            Refresh();
            body.Children.Add(message); body.Children.Add(choice);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            row.Children.Add(import); row.Children.Add(cancel); row.Children.Add(create); body.Children.Add(row);
            create.Click += (_, _) => { if (choice.SelectedItem is CustomStudioTemplate item) dialog.Close(item); };
            cancel.Click += (_, _) => dialog.Close(null);
            import.Click += async (_, _) => {
                import.IsEnabled = false;
                try {
                    var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                        Title = "选择已有服装模板工程（映射文件需在同一目录）", AllowMultiple = false,
                        FileTypeFilter = new[] { new FilePickerFileType("服装工程") { Patterns = new[] { "*.ase", "*.aseprite" } } }
                    });
                    if (files.FirstOrDefault()?.TryGetLocalPath() is { } file)
                    {
                        var template = CustomStudioTemplates.Save(file, Path.GetFileNameWithoutExtension(file));
                        Refresh(template);
                    }
                } catch (Exception ex) { message.Text = "导入失败：" + ex.Message; }
                finally { import.IsEnabled = true; }
            };
            dialog.Content = body;
            var chosen = await dialog.ShowDialog<CustomStudioTemplate?>(this);
            if (chosen == null) return;
            string target = CustomStudioTemplates.CreateWorkingCopy(chosen, WorkshopDirectory);
            await OpenStudioProjectFileAsync(target);
        }
        catch (Exception ex) { SetStudioStatusMessage("自制模板打开失败：" + ex.Message, 12000); }
        finally { _customTemplateDialogOpen = false; }
    }
}
