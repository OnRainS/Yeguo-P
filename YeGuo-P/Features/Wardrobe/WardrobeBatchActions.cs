using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private async void ExportWardrobeBatch_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var provider = StorageProvider;
            var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "批量导出我的衣柜",
                SuggestedFileName = "YeGuo-衣柜-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json",
                DefaultExtension = "json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("YeGuo P 衣柜合集") { Patterns = new[] { "*.json" } }
                }
            });
            if (file == null) return;
            byte[] bytes = WardrobeBatch.Export(_wardrobeStore);
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await stream.WriteAsync(bytes);
            ShowStatus("衣柜已批量导出：" + _wardrobeStore.List().Count + " 套");
        }
        catch (Exception ex) { ShowStatus("批量导出失败：" + ex.Message); }
    }

    private async void ImportWardrobeBatch_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "批量导入衣柜合集",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("YeGuo P 衣柜合集") { Patterns = new[] { "*.json" } }
                }
            });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            var result = WardrobeBatch.Import(_wardrobeStore, stream);
            _page = 0;
            Render();
            ShowStatus($"批量导入：成功 {result.Imported} 套，重复跳过 {result.Duplicates} 套，无效 {result.Invalid} 套");
        }
        catch (Exception ex) { ShowStatus("批量导入失败：" + ex.Message); }
    }
}
