using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private DiyGarment? SelectedDiyEntry() => _diyMode && _selectedDiyId.HasValue
        ? DiyGarmentLibrary.Load(ResourcePaths.Data).FirstOrDefault(x => x.Id == _selectedDiyId.Value)
        : null;

    private async Task<bool> ConfirmDiyAsync(string title, string question)
    {
        var dialog = new Window { Title = title, Width = 400, Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        DialogUiStyles.Apply(dialog);
        var cancel = new Button { Content = "取消" };
        var ok = new Button { Content = "确认删除", Background = Brush("#252A34"), Foreground = Brushes.White };
        cancel.Click += (_, _) => dialog.Close(false);
        ok.Click += (_, _) => dialog.Close(true);
        dialog.Content = new Border { Padding = new Thickness(16), Background = Brush("#FFFFFF"),
            Child = new StackPanel { Spacing = 16, Children =
            {
                new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } }
            } }
        };
        return await dialog.ShowDialog<bool>(this);
    }

    private static void SaveDiyEntries(System.Collections.Generic.List<DiyGarment> entries)
    {
        string target = Path.Combine(ResourcePaths.Data, "diy_garments.json");
        string temp = target + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, target, true);
    }

    private string RefreshDiyResourceManifest()
    {
        try
        {
            WorkshopResourceIndex.Refresh(ResourcePaths.Data, ResourcePaths.CostumeCache);
            return "";
        }
        catch (Exception ex)
        {
            return "；但自制资源映射刷新失败：" + ex.Message;
        }
    }

    private async Task RenameSelectedDiyAsync()
    {
        var entry = SelectedDiyEntry();
        if (entry is null) return;
        var dialog = new Window { Title = "重命名自制服装", Width = 400, Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        DialogUiStyles.Apply(dialog);
        var input = new TextBox { Text = entry.Name, Height = 40, MaxLength = 60,
            SelectionBrush = Brush("#315BD8"), SelectionForegroundBrush = Brushes.White };
        var cancel = new Button { Content = "取消" };
        var save = new Button { Content = "保存名称", Background = Brush("#252A34"), Foreground = Brushes.White };
        cancel.Click += (_, _) => dialog.Close(false);
        save.Click += (_, _) => dialog.Close(true);
        dialog.Content = new Border { Padding = new Thickness(16), Background = Brush("#FFFFFF"),
            Child = new StackPanel { Spacing = 12, Children =
            {
                new TextBlock { Text = "服装名称" }, input,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } }
            } }
        };
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        if (!await dialog.ShowDialog<bool>(this)) return;
        string name = (input.Text ?? "").Trim();
        if (name.Length is < 1 or > 60) { ShowStatus("名称必须为 1～60 个字符"); return; }
        try
        {
            var items = DiyGarmentLibrary.Load(ResourcePaths.Data);
            var item = items.FirstOrDefault(x => x.Id == entry.Id);
            if (item is null) return;
            item.Name = name;
            SaveDiyEntries(items);
            string manifestWarning = RefreshDiyResourceManifest();
            ReloadResourcesAfterChange();
            UpdateWardrobeActionButtons();
            ShowStatus("已重命名：" + name + manifestWarning);
        }
        catch (Exception ex) { ShowStatus("重命名失败：" + ex.Message); }
    }

    private async Task DeleteSelectedDiyAsync()
    {
        var entry = SelectedDiyEntry();
        if (entry is null) return;
        if (!await ConfirmDiyAsync("删除自制服装", "确认删除「" + entry.Name + "」？素材将移动至备份目录。")) return;
        try
        {
            var items = DiyGarmentLibrary.Load(ResourcePaths.Data);
            if (items.RemoveAll(x => x.Id == entry.Id) != 1) return;
            string code = DiyGarmentLibrary.Code(entry);
            string original = Path.Combine(ResourcePaths.CostumeCache, code);
            string backups = Path.Combine(ResourcePaths.Data, "diy_deleted_backups");
            Directory.CreateDirectory(backups);
            string moved = Path.Combine(backups, code + "_" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
            if (Directory.Exists(original)) Directory.Move(original, moved);
            try { SaveDiyEntries(items); }
            catch
            {
                if (Directory.Exists(moved)) Directory.Move(moved, original);
                throw;
            }
            _favorites.Remove(entry.Id);
            _selectedDiyId = null;
            _diyGarmentIds.Remove(entry.Id);
            string manifestWarning = RefreshDiyResourceManifest();
            ReloadResourcesAfterChange();
            UpdateWardrobeActionButtons();
            ShowStatus("已删除：" + entry.Name + (Directory.Exists(moved) ? "（素材已备份）" : "（无本地素材目录）") + manifestWarning);
        }
        catch (Exception ex) { ShowStatus("删除失败：" + ex.Message); }
    }
}
