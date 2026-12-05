using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private sealed class DiyImportRow
    {
        public required DiyBatchCandidate Original { get; init; }
        public required TextBox Name { get; init; }
        public required ComboBox Part { get; init; }
        public required ComboBox Sex { get; init; }
        public bool IsValid { get; init; }
    }

    private bool _exportingDiyBundle;

    private async void ExportDiyBundle_Click(object? sender, RoutedEventArgs e)
    {
        if (_exportingDiyBundle) return;
        _exportingDiyBundle = true;
        try
        {
            var items = DiyGarmentLibrary.Load(ResourcePaths.Data);
            if (items.Count == 0) { ShowStatus("没有自制部件可导出。"); return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出全部自制部件（H5 资源合集）",
                SuggestedFileName = "YeGuo-自制部件合集.zip",
                DefaultExtension = "zip",
                FileTypeChoices = new[] { new FilePickerFileType("H5 ZIP 资源合集") { Patterns = new[] { "*.zip" } } }
            });
            if (file == null) return;
            string? path = file.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) { ShowStatus("请选择本地导出路径。"); return; }
            await Task.Run(() => H5CostumePackageCodec.ExportBundle(items, ResourcePaths.CostumeCache, path));
            ShowStatus($"已导出 {items.Count} 件自制部件。");
        }
        catch (Exception ex) { ShowStatus("自制部件导出失败：" + ex.Message); }
        finally { _exportingDiyBundle = false; }
    }

    private async void BatchImportDiy_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new Window
        {
            Title = "导入自制部件", Width = 790, Height = 660,
            MinWidth = 660, MinHeight = 480,
            CanResize = true, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        DialogUiStyles.Apply(dialog);
        var labels = new[] { "套装", "发型", "上衣", "裤装", "外套", "帽子", "胡须", "眼镜", "面饰", "翅膀" };
        var sexLabels = new[] { "通用", "男", "女" };
        int currentPart = Array.IndexOf(labels, _category);
        var temp = Path.Combine(ManagedCache.TemporaryDirectory, "YeGuo-DiyPreview-" + Guid.NewGuid().ToString("N"));
        var rows = new List<DiyImportRow>();
        var pictures = new List<Bitmap>();
        var status = new TextBlock
        {
            Text = currentPart >= 0 ? $"当前分类：{_category}（仅作界面参考，不会自动替未识别素材分类）。" :
                "仅支持皮卡堂官方 H5 ZIP 或标准 PNG 图集。请逐件确认名称、部位和性别；无法识别的字段必须手动选择。", 
            TextWrapping = TextWrapping.Wrap, Foreground = Brush("#64748B"), FontSize = 12
        };
        var list = new StackPanel { Spacing = 8 };
        var choose = new Button { Content = "选择部件（PNG / H5 ZIP，可多选）", MinHeight = 36 };
        var confirm = new Button
        {
            Content = "导入选中的部件", IsEnabled = false, MinHeight = 36,
            Background = Brush("#252A34"), Foreground = Brushes.White
        };
        var cancel = new Button { Content = "取消", MinHeight = 36 };

        ComboBox NewSelector(string[] choices, int selected)
        {
            var combo = new ComboBox { Height = 36, MinWidth = 108,
                Foreground = Brush("#252A34"), Background = Brushes.White };
            combo.Items.Add(new ComboBoxItem { Content = "请选择", Foreground = Brush("#252A34") });
            foreach (var label in choices)
                combo.Items.Add(new ComboBoxItem { Content = label, Foreground = Brush("#252A34") });
            combo.SelectedIndex = selected < 0 ? 0 : selected + 1;
            return combo;
        }

        void ClearPreview()
        {
            rows.Clear();
            list.Children.Clear();
            foreach (var image in pictures) image.Dispose();
            pictures.Clear();
        }

        choose.Click += async (_, _) =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择皮卡堂 H5 ZIP 或标准 PNG 图集", AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("官方 PNG 图集、H5 ZIP 或 YeGuo 自制合集") { Patterns = new[] { "*.png", "*.zip" } }
                }
            });
            if (files.Count == 0) return;
            var paths = files.Select(x => x.TryGetLocalPath()).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length == 0) { status.Text = "请选择本地文件。"; return; }
            choose.IsEnabled = false;
            confirm.IsEnabled = false;
            ClearPreview();
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                var scanned = await Task.Run(() => DiyBatchImport.Scan(paths, temp));
                foreach (var c in scanned)
                {
                    bool valid = DiyBatchImport.ValidAtlas(c.Path) &&
                        (c.PackagePath != null || c.Part == null || DiyAtlasDraft.Inspect(c.Path, c.Part).CanWearInSimulator);
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("68,*,130,120"),
                        ColumnSpacing = 8, MinHeight = 68 };
                    // The original file is the sprite sheet. Use the atlas preview region rather than
                    // showing the entire 700px sheet at tiny scale.
                    Control thumb;
                    if (valid)
                    {
                        // H5 eye symbols use 160x60 cells for directions but a separate
                        // 100x150 animation atlas for the correctly positioned face preview.
                        string? nativeEyePreview = null;
                        if (c.Part == "glas" && c.PackagePath != null && c.PackageCode != null)
                        {
                            string possiblePreview = Path.Combine(temp, Guid.NewGuid().ToString("N") + ".png");
                            if (H5CostumePackageCodec.TryExtractEyePortrait(
                                c.PackagePath, c.PackageCode, possiblePreview))
                                nativeEyePreview = possiblePreview;
                        }
                        using var src = SkiaSharp.SKBitmap.Decode(nativeEyePreview ?? c.Path);
                        using var slice = new SkiaSharp.SKBitmap(100, 150);
                        using (var canvas = new SkiaSharp.SKCanvas(slice))
                        {
                            canvas.Clear(SkiaSharp.SKColors.Transparent);
                            var sourceRect = src.Width >= 700 && src.Height >= 150
                                ? new SkiaSharp.SKRect(600, 0, 700, 150)
                                : src.Width == 100 && src.Height == 150
                                    ? new SkiaSharp.SKRect(0, 0, 100, 150)
                                    : new SkiaSharp.SKRect(0, 0, Math.Min(40, src.Width), Math.Min(60, src.Height));
#pragma warning disable CS0618
                            using var pixelPaint = new SkiaSharp.SKPaint { IsAntialias = false,
                                FilterQuality = SkiaSharp.SKFilterQuality.None };
#pragma warning restore CS0618
                            canvas.DrawBitmap(src, sourceRect, new SkiaSharp.SKRect(0, 0, 100, 150), pixelPaint);
                        }
                        // For eye/face items show the native preview fitted onto the head model.
                        // A detached pair of eyes cannot convey whether the alignment is correct.
                        using var displayed = nativeEyePreview != null
                            ? CatalogThumbnailRenderer.Build(nativeEyePreview, "glas",
                                c.Sex ?? 2, ResourceLocator.AssetPath("ActorBase"), 80, 80)
                            : slice.Copy();                        using var rendered = SkiaSharp.SKImage.FromBitmap(displayed);
                        using var encoded = rendered.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                        using var ms = new MemoryStream(encoded.ToArray());
                        var bitmap = new Bitmap(ms);
                        pictures.Add(bitmap);
                        thumb = new Image { Source = bitmap, Width = 60, Height = 64,
                            Stretch = Stretch.Uniform };
                    }
                    else
                    {
                        var repair = new Button { Content = "修复", Height = 32 };
                        ToolTip.SetTip(repair, "打开素材制作工作台，手动补齐尺寸、方向帧和预览层");
                        repair.Click += async (_, _) => await OpenDiyStudioAsync(c.Path);
                        thumb = repair;
                    }
                    Grid.SetColumn(thumb, 0); row.Children.Add(thumb);
                    var name = new TextBox { Text = c.Name.Length > 60 ? c.Name[..60] : c.Name,
                        Height = 36, MaxLength = 60,
                        VerticalContentAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(name, 1); row.Children.Add(name);
                    int partIdx = c.Part == null ? -1 : Array.IndexOf(DiyGarmentLibrary.Parts, c.Part);
                    var part = NewSelector(labels, partIdx);
                    Grid.SetColumn(part, 2); row.Children.Add(part);
                    var sex = NewSelector(sexLabels, c.Sex ?? -1);
                    Grid.SetColumn(sex, 3); row.Children.Add(sex);
                    rows.Add(new DiyImportRow { Original = c, Name = name, Part = part, Sex = sex, IsValid = valid });
                    list.Children.Add(new Border { BorderBrush = Brush("#E2E8F0"), BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = row });
                }
                int good = rows.Count(x => x.IsValid);
                status.Text = $"共识别 {rows.Count} 张图集，尺寸符合 {good} 张。可直接修改每件的名称、部位和性别；不兼容素材自动跳过。";
                confirm.IsEnabled = good > 0;
            }
            catch (Exception ex) { status.Text = "扫描失败：" + ex.Message; }
            finally { choose.IsEnabled = true; cancel.IsEnabled = true; }
        };
        cancel.Click += (_, _) => dialog.Close();
        confirm.Click += async (_, _) =>
        {
            confirm.IsEnabled = false;
            choose.IsEnabled = false;
            try
            {
                var selected = rows.Where(x => x.IsValid).ToList();
                if (selected.Any(x => x.Part.SelectedIndex <= 0 || x.Sex.SelectedIndex <= 0 ||
                    string.IsNullOrWhiteSpace(x.Name.Text)))
                {
                    status.Text = "请为每个有效部件填写名称、部位和性别，再点击导入。";
                    return;
                }
                var candidates = selected.Select(x => new DiyBatchCandidate(
                    x.Original.Path, x.Name.Text!.Trim(),
                    DiyGarmentLibrary.Parts[x.Part.SelectedIndex - 1], x.Sex.SelectedIndex - 1,
                    x.Original.Source, x.Original.PackagePath, x.Original.PackageCode, x.Original.YgCode)).ToArray();
                status.Text = "正在导入已检查的部件…";
                var official = _all.Select(x => (x.Id, x.Serial, x.Part, x.Sex)).ToArray();
                var result = await Task.Run(() => DiyBatchImport.Import(candidates, null, null,
                    ResourcePaths.Data, ResourcePaths.CostumeCache, official));
                ReloadResourcesAfterChange();
                _diyMode = true; _wardrobeMode = false; _relatedMode = false; _showFavorites = false;
                _category = "全部"; _sexFilter = CatalogSexFilter.All;
                GenderFilterDisplay.Text = "全部";
                _page = 0; SearchBox.Text = "";
                UpdateCatalogMode(); UpdateNavState(); DrawCategories(); Render();
                status.Text = $"成功导入 {result.Imported} 件，跳过 {result.Skipped} 件。"
                    + (result.Messages.Count > 0 ? " " + string.Join("；", result.Messages.Take(3)) : "");
                var lastDiy = result.Imported == 1
                    ? DiyGarmentLibrary.Load(ResourcePaths.Data).OrderByDescending(x => x.Id).FirstOrDefault()
                    : null;
                string ygLabel = lastDiy == null ? "" : " · " + WorkshopResourceIndex.YgCode(lastDiy);
                ShowStatus($"自制部件导入 {result.Imported} 件，跳过 {result.Skipped} 件{ygLabel}");
                if (result.Imported > 0) dialog.Close();
            }
            catch (Exception ex) { status.Text = "导入失败：" + ex.Message; }
            finally { confirm.IsEnabled = rows.Any(x => x.IsValid); choose.IsEnabled = true; cancel.IsEnabled = true; }
        };

        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right };
        actionRow.Children.Add(cancel); actionRow.Children.Add(confirm);
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"),
            RowSpacing = 8
        };
        var headline = new TextBlock { Text = "导入自制部件", FontSize = 18, FontWeight = FontWeight.SemiBold };
        Grid.SetRow(headline, 0); layout.Children.Add(headline);
        var scroll = new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        var help = new TextBlock { Text = "上传要求（请先检查）\n• 官方 H5 ZIP：根目录必须有 data.json、library.json 和 symbols/ 图片；主图 className 使用官方资源码，例如 f_hair3824。\n• PNG：标准分层图集宽700px、高780–1024px（常见700×840）；头部小图160×60四方向图。文件名可用 f_hair001.png、m_clot002.png、u_wing003.png。\n• 必填信息：名称、部位、性别。H5 ZIP 读取官方资源码；PNG 按文件名识别，代码仅辅助识别部位/性别，不代表服务器官方物品ID。未识别字段逐件手动选择。\n• 不支持普通预览图、单张立绘、单方向帧、PSC 或其他软件私有包。YeGuo 自制合集 ZIP 仅用于 YeGuo 之间迁移。",
            TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Brush("#334155") };
        Grid.SetRow(help, 1); layout.Children.Add(help);
        Grid.SetRow(choose, 2); layout.Children.Add(choose);
        Grid.SetRow(status, 3); layout.Children.Add(status);
        Grid.SetRow(scroll, 4); layout.Children.Add(scroll);
        Grid.SetRow(actionRow, 5); layout.Children.Add(actionRow);
        dialog.Content = new Border { Background = Brushes.White, Padding = new Thickness(16), Child = layout };
        dialog.Closed += (_, _) =>
        {
            ClearPreview();
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
        };
        await dialog.ShowDialog(this);
    }
}
