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
using SkiaSharp;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private async void DiyStudio_Click(object? sender, RoutedEventArgs e) => await OpenDiyStudioAsync();

    private async Task OpenDiyStudioAsync(string? initialImage = null)
    {
        var window = new Window
        {
            Title = "YeGuo P · 素材制作工作台", Width = 704, Height = 784,
            MinWidth = 624, MinHeight = 584, CanResize = true,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(this.Position.X + 200, this.Position.Y + 72)
        };
        DialogUiStyles.Apply(window);
        var projectFolder = PortableData.Drafts;
        Directory.CreateDirectory(projectFolder);
        string draftPath = Path.Combine(projectFolder, Guid.NewGuid().ToString("N") + ".png");
        DiyAtlasDraft.CreateEmpty(draftPath);
        string? inputPath = initialImage != null && File.Exists(initialImage) ? initialImage : null;
        Bitmap? draftBitmap = null;


        var heading = new TextBlock { Text = "素材制作工作台", FontSize = 20, FontWeight = FontWeight.SemiBold };
        var explain = new TextBlock
        {
            Text = "先选原图和要放置的官方图层区域，再生成 700×840 草稿。通过 YeGuo P 内置的 LibreSprite 绘图工作台补齐方向和分层，检查齐全后再导入自制服装。素材不会因为变更尺寸就自动变成完整游戏资源。",
            TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Brush("#64748B")
        };
        var partText = new TextBlock { Text = "部件类型", FontWeight = FontWeight.Medium };
        string[] names = { "套装", "发型", "上衣", "裤装", "外套", "帽子", "胡须", "眼镜", "面饰", "翅膀" };
        var part = new ComboBox { Height = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (string label in names) part.Items.Add(label);
        part.SelectedIndex = 1;

        var sex = new ComboBox { Height = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (string label in new[] { "通用", "男", "女" }) sex.Items.Add(label);
        sex.SelectedIndex = 2;
        var metaRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        Grid.SetColumn(part, 0); Grid.SetColumn(sex, 1);
        metaRow.Children.Add(part); metaRow.Children.Add(sex);

        var cell = new ComboBox { Height = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var region in DiyAtlasDraft.Cells)
            cell.Items.Add(region.Label + $"  ({region.Width}×{region.Height})");
        cell.SelectedIndex = 0;

        var garmentName = new TextBox { Height = 36, MaxLength = 60, PlaceholderText = "填写成品名称（必填）" };
        var sourceName = new TextBlock { Text = inputPath == null ? "没有源图，也可以先创建空白草稿。" : Path.GetFileName(inputPath),
            TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brush("#334155") };
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brush("#B45309") };
        var preview = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(preview, BitmapInterpolationMode.None);
        var actor = new Image { Stretch = Stretch.Uniform, Width = 200, Height = 300 };
        RenderOptions.SetBitmapInterpolationMode(actor, BitmapInterpolationMode.None);

        var choose = new Button { Content = "选择原图（PNG / JPEG / WebP）", Height = 36 };
        var place = new Button { Content = "放置到选择的图层", Height = 36 };
        var openDraft = new Button { Content = "打开已有 700×840 图集", Height = 36 };
        var export = new Button { Content = "保存工作草稿 PNG", Height = 36 };
        var editor = new Button { Content = "在 YeGuo P 工作台中编辑", Height = 36 };
        var refresh = new Button { Content = "检查图层完整性", Height = 36 };
        var copyPath = new Button { Content = "复制草稿位置", Height = 32 };
        var exportIndex = new Button { Content = "导出 yg 自制资源索引", Height = 36 };
        var publish = new Button { Content = "检查通过后加入自制服装", Height = 36,
            Background = Brush("#252A34"), Foreground = Brushes.White };
        var close = new Button { Content = "关闭", Height = 36 };
        var cleanup = new CheckBox { Content = "把接近纯白的背景转为透明（可能擦除白色服装细节）",
            FontSize = 12, IsChecked = false };

        void UpdatePreview()
        {
            draftBitmap?.Dispose();

            preview.Source = null;

            // Visual-only guide overlay: never writes colored guide lines into the PNG.
            using (var image = SKBitmap.Decode(draftPath))
            using (var display = image.Copy())
            using (var canvas = new SKCanvas(display))
            {
                string guidePart = DiyGarmentLibrary.Parts[Math.Max(0, part.SelectedIndex)];
                var required = DiyAtlasDraft.RequiredCells(guidePart);
                foreach (var region in DiyAtlasDraft.Cells.Where(x => required.Contains(x.Id)))
                {
                    using var guide = new SKPaint { Color = new SKColor(81, 110, 148, 160),
                        IsAntialias = false, StrokeWidth = 2, Style = SKPaintStyle.Stroke };
                    canvas.DrawRect(new SKRect(region.X, region.Y, region.X + region.Width, region.Y + region.Height), guide);
                }
                var selected = DiyAtlasDraft.Cells[Math.Max(0, cell.SelectedIndex)];
                using (var active = new SKPaint { Color = new SKColor(235, 149, 59, 220),
                    IsAntialias = false, StrokeWidth = 4, Style = SKPaintStyle.Stroke })
                    canvas.DrawRect(new SKRect(selected.X, selected.Y,
                        selected.X + selected.Width, selected.Y + selected.Height), active);
                canvas.Flush();
                using var encoded = SKImage.FromBitmap(display);
                using var png = encoded.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = new MemoryStream(png.ToArray());
                draftBitmap = new Bitmap(stream);
            }
            preview.Source = draftBitmap;
            string currentPart = DiyGarmentLibrary.Parts[Math.Max(0, part.SelectedIndex)];
            var inspection = DiyAtlasDraft.Inspect(draftPath, currentPart);
            notice.Text = inspection.Summary;
            warning.Text = inspection.CanWearInSimulator
                ? "方向图和分层有像素，但仍需检查实际佩戴位置、遮挡关系；服务器与 Flash 加载兼容性尚未证实。"
                : "当前为编辑草稿，不可视为完整可穿戴素材。必须手绘缺失方向，不会自动复制或镜像补齐。";

        }

        choose.Click += async (_, _) =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择要转换的原始图片", AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("图片") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp" } } }
            });
            if (files.Count == 0) return;
            inputPath = files[0].TryGetLocalPath();
            sourceName.Text = inputPath == null ? "只支持本地文件" : Path.GetFileName(inputPath);
            if (inputPath == null) return;
            try
            {
                using var selected = SKBitmap.Decode(inputPath) ?? throw new InvalidDataException("图片无法解码");
                if (selected.Width == 700 && selected.Height == 840)
                {
                    // Complete H5 atlas: preserve all regions exactly; never squash it into one preview cell.
                    File.Copy(inputPath, draftPath, true);
                    string? symbolsDir = Path.GetDirectoryName(inputPath);
                    string? packageDir = Path.GetDirectoryName(symbolsDir);
                    if (string.Equals(Path.GetFileName(symbolsDir), "symbols", StringComparison.OrdinalIgnoreCase) &&
                        packageDir != null && File.Exists(Path.Combine(packageDir, "data.json")))
                    {
                        string sourceLabel = Path.GetFileName(packageDir);
                        if (sourceLabel.Contains("hair", StringComparison.OrdinalIgnoreCase) || sourceLabel.Contains("发型"))
                            part.SelectedIndex = Array.IndexOf(DiyGarmentLibrary.Parts, "hair");
                        if (sourceLabel.Contains("f_hair", StringComparison.OrdinalIgnoreCase)) sex.SelectedIndex = 2;
                        else if (sourceLabel.Contains("m_hair", StringComparison.OrdinalIgnoreCase)) sex.SelectedIndex = 1;
                        garmentName.Text = sourceLabel;
                        notice.Text = "发现完整 H5 图片和相邻 data.json：已直接载入整张图集，没有进行缩放或重排。";
                    }
                    else notice.Text = "识别为 700×840 完整图集，已原样载入。请确认部位、名称和性别。";
                    UpdatePreview();
                }
                else if (string.IsNullOrWhiteSpace(garmentName.Text))
                    garmentName.Text = Path.GetFileNameWithoutExtension(inputPath);
            }
            catch (Exception ex) { warning.Text = "读取原图失败：" + ex.Message; }
        };
        place.Click += (_, _) =>
        {
            try
            {
                if (inputPath == null) throw new ArgumentException("请先选择原图。");
                using (var selected = SKBitmap.Decode(inputPath))
                    if (selected != null && selected.Width == 700 && selected.Height == 840)
                        throw new InvalidDataException("这是完整 700×840 H5 图集，已经原样载入。不能把整张图集缩进一个小图层，请直接检查预览及图层。");
                var id = DiyAtlasDraft.Cells[Math.Max(0, cell.SelectedIndex)].Id;
                // Do not read and write the same PNG simultaneously; use an atomic new file then replace.
                string next = draftPath + ".next.png";
                DiyAtlasDraft.Place(inputPath, draftPath, next, id, cleanup.IsChecked == true);
                File.Move(next, draftPath, true);
                UpdatePreview();
            }
            catch (Exception ex) { warning.Text = "放置失败：" + ex.Message; }
        };
        openDraft.Click += async (_, _) =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "打开绘制过的标准图集", AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("标准 PNG 图集") { Patterns = new[] { "*.png" } } }
            });
            string? source = files.FirstOrDefault()?.TryGetLocalPath();
            if (source == null) return;
            try
            {
                using var check = SKBitmap.Decode(source) ?? throw new InvalidDataException("无法解码 PNG");
                if (check.Width != 700 || check.Height != 840)
                    throw new InvalidDataException($"当前 {check.Width}×{check.Height}，工作草稿要求 700×840。普通图片请使用上方「放置到选择的图层」转换。");
                File.Copy(source, draftPath, true);
                UpdatePreview();
            }
            catch (Exception ex) { warning.Text = "打开失败：" + ex.Message; }
        };
        export.Click += async (_, _) =>
        {
            var target = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "保存 700×840 工作草稿", SuggestedFileName = "yeguo-draft.png",
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" } } }
            });
            string? output = target?.TryGetLocalPath();
            if (output == null) return;
            try { File.Copy(draftPath, output, true); notice.Text = "已保存：" + output + "；如方向/图层不完整，仍需在绘图工具里继续编辑。"; }
            catch (Exception ex) { warning.Text = "保存失败：" + ex.Message; }
        };
        copyPath.Click += async (_, _) =>
        {
            if (window.Clipboard != null) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(window.Clipboard, draftPath);
            notice.Text = "草稿路径已复制。也可在 YeGuo P 内置绘图工作台中通过“文件→打开”加载此 PNG，完成后保存，再回到此窗口重新载入图集。";
        };
        publish.Click += async (_, _) =>
        {
            publish.IsEnabled = false;
            try
            {
                string name = (garmentName.Text ?? "").Trim();
                if (name.Length is < 1 or > 60) throw new InvalidDataException("请先填写 1–60 字的服装名称。");
                int partIdx = part.SelectedIndex;
                if (partIdx < 0 || sex.SelectedIndex < 0) throw new InvalidDataException("必须选择部位和性别。");
                string partCode = DiyGarmentLibrary.Parts[partIdx];
                var inspection = DiyAtlasDraft.Inspect(draftPath, partCode);
                if (!inspection.CanWearInSimulator)
                    throw new InvalidDataException(inspection.Summary + "。请在 YeGuo P 内置绘图工作台中补齐后再导入。");
                var input = new DiyBatchCandidate(draftPath, name, partCode, sex.SelectedIndex, draftPath);
                var official = _all.Select(x => (x.Id, x.Serial, x.Part, x.Sex)).ToArray();
                var result = await Task.Run(() => DiyBatchImport.Import(new[] { input }, null, null,
                    ResourcePaths.Data, ResourcePaths.CostumeCache, official));
                if (result.Imported != 1)
                    throw new InvalidDataException(string.Join("；", result.Messages));
                var imported = DiyGarmentLibrary.Load(ResourcePaths.Data)
                    .OrderByDescending(x => x.Id).FirstOrDefault(x => x.Name == name && x.Part == partCode);
                string code = imported == null ? "yg 资源" : WorkshopResourceIndex.YgCode(imported);
                ReloadResourcesAfterChange();
                _wardrobeMode = false; _relatedMode = false; _showFavorites = false;
                _category = "全部"; _sexFilter = CatalogSexFilter.All;
                GenderFilterDisplay.Text = "全部";
                _page = 0; SearchBox.Text = name;
                UpdateCatalogMode(); UpdateNavState(); DrawCategories(); Render();
                ShowStatus("已加入 YeGuo 自制服装：" + code + "（本地预览，非服务器装备）");
                window.Close();
            }
            catch (Exception ex) { warning.Text = "暂时无法导入：" + ex.Message; }
            finally { publish.IsEnabled = true; }
        };
        exportIndex.Click += async (_, _) =>
        {
            var target = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出本地 yg 资源映射", SuggestedFileName = "yg_workshop_resources.json",
                DefaultExtension = "json",
                FileTypeChoices = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } }
            });
            string? output = target?.TryGetLocalPath();
            if (output == null) return;
            try
            {
                WorkshopResourceIndex.Export(output, ResourcePaths.Data, ResourcePaths.CostumeCache);
                notice.Text = "已导出 yg 资源索引：" + output + "。此索引用于本地映射，不证明 Flash/S2C 已能加载这些图片。";
            }
            catch (Exception ex) { warning.Text = "导出失败：" + ex.Message; }
        };
        editor.Click += async (_, _) =>
        {
            try
            {
                string? openedPath = await ImportStudioAssetAsync(
                    draftPath,
                    Path.GetFileNameWithoutExtension(draftPath),
                    DiyGarmentLibrary.Parts[Math.Clamp(part.SelectedIndex, 0, DiyGarmentLibrary.Parts.Length - 1)],
                    sex.SelectedIndex);
                if (string.IsNullOrWhiteSpace(openedPath))
                {
                    warning.Text = "工作台正忙，请稍后重试。";
                    return;
                }
                draftPath = openedPath;
                notice.Text = "已在 YeGuo P 内置绘图工作台中打开草稿的编辑副本。原始草稿保留；完成后按 Ctrl+S 保存，再返回此窗口点击“打开已有图集”检查更新后的图集。";
            }
            catch (Exception ex) { warning.Text = "打开 YeGuo P 绘图工作台失败：" + ex.Message; }
        };
        refresh.Click += (_, _) =>
        {
            try { UpdatePreview(); }
            catch (Exception ex) { warning.Text = "检查失败：" + ex.Message; }
        };
        part.SelectionChanged += (_, _) => { if (File.Exists(draftPath)) UpdatePreview(); };
        cell.SelectionChanged += (_, _) => { if (File.Exists(draftPath)) UpdatePreview(); };
        sex.SelectionChanged += (_, _) => { if (File.Exists(draftPath)) UpdatePreview(); };
        close.Click += (_, _) => window.Close();

        var left = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(new TextBlock { Text = "1 / 上传、编辑、转换", FontWeight = FontWeight.SemiBold });
        left.Children.Add(garmentName);
        left.Children.Add(new TextBlock { Text = "部位 / 适用性别", FontSize = 12 });
        left.Children.Add(metaRow);
        left.Children.Add(choose);
        left.Children.Add(sourceName);
        left.Children.Add(new TextBlock { Text = "把原图放入哪一个区域？", FontSize = 12 });
        left.Children.Add(cell);
        left.Children.Add(cleanup);
        left.Children.Add(place);
        left.Children.Add(openDraft);
        left.Children.Add(new TextBlock { Text = "2 / 编辑缺失图层", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        left.Children.Add(editor);
        left.Children.Add(copyPath);
        left.Children.Add(new TextBlock { Text = "3 / 检查和保存", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        left.Children.Add(refresh);
        left.Children.Add(export);
        left.Children.Add(publish);
        left.Children.Add(exportIndex);
        left.Children.Add(notice);
        left.Children.Add(warning);
        left.Children.Add(close);
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        var previewTitle = new TextBlock { Text = "700×840 标准图集草稿（最近邻预览）", FontWeight = FontWeight.SemiBold };
        Grid.SetRow(previewTitle, 0); right.Children.Add(previewTitle);
        var viewer = new Border { Background = Brush("#F2F3F6"), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8), Child = preview };
        Grid.SetRow(viewer, 1); right.Children.Add(viewer);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*"), ColumnSpacing = 16 };
        Grid.SetColumn(left, 0); Grid.SetColumn(right, 1);
        body.Children.Add(new ScrollViewer { Content = left });
        body.Children.Add(right);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8 };
        Grid.SetRow(heading, 0); Grid.SetRow(explain, 1); Grid.SetRow(body, 2);
        content.Children.Add(heading); content.Children.Add(explain); content.Children.Add(body);
        window.Content = new Border { Background = Brushes.White, Padding = new Thickness(16), Child = content };
        window.Closed += (_, _) => { preview.Source = null; draftBitmap?.Dispose(); };
        UpdatePreview();
        window.Show(this);
    }
}
