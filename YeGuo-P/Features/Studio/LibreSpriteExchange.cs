using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private string? _lastTemplate;
    private string WorkshopDirectory => PortableData.Projects;

    private string TemplatePart => DiyGarmentLibrary.Parts[
        Math.Clamp(ExternalEditorPart.SelectedIndex, 0, DiyGarmentLibrary.Parts.Length - 1)];

    private void SplitHairSketch_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (TemplatePart != "hair" || _lastTemplate == null || !File.Exists(_lastTemplate))
            {
                LibreSpriteStatus.Text = "请先选择发型并导出模板，在整体草稿区绘制并保存。";
                return;
            }
            if ((Path.GetFileName(_lastTemplate).Contains("_compact_", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(_lastTemplate).Contains("_tutorial_", StringComparison.OrdinalIgnoreCase)))
            {
                LibreSpriteStatus.Text = "三人物模板可直接在重叠的前发/后发图层绘制，无需拆分总稿。";
                return;
            }
            HairDraftSplitter.CopySketchToFrontAndBack(_lastTemplate);
            LibreSpriteStatus.Text = "已复制总稿到前发和后发。请重新打开工程，分别擦除不需要的区域。";
            OpenLibreSpriteOrFolder(_lastTemplate);
        }
        catch (Exception ex) { SetStudioStatusMessage("拆分失败：" + ex.Message); }
    }

    private bool _studioCreatingTemplate;
    private async void ExportLibreSpriteTemplate_Click(object? sender, RoutedEventArgs e)
    {
        if (_preparingLibreSprite || _studioImportingAsset || _studioCreatingTemplate) { SetStudioStatusMessage("正在准备工程，请稍候。"); return; }
        _studioCreatingTemplate = true;
        try
        {
            string part = TemplatePart;
            int chosenSex = ExternalEditorSex.SelectedIndex;
            {
                var choice = await ChooseStudioTemplateAsync();
                if (choice == null) return;
                part = choice.Value.Part;
                chosenSex = choice.Value.Sex;
            }
            SetStudioStatusMessage("正在创建服装模板…", 30000);
            if (DiyGarmentLibrary.Parts.Contains(part))
            {
                // The layered project retains adjustable reference opacity and independent paint layers.
                string sex = chosenSex switch
                {
                    1 => "m",
                    2 => "f",
                    _ => RenderState.Sex == 1 ? "m" : "f"
                };
                string stem = $"yeguo_{part}_{sex}_compact";
                string folder = Path.Combine(AppContext.BaseDirectory, "PicaTemplate");
                string? source = new[]
                {
                    Path.Combine(folder, stem + ".ase"),
                    Path.Combine(ResourceLocator.SourceRoot, "Tools", "PicaTemplate", "output", stem + ".ase")
                }.FirstOrDefault(File.Exists);
                if (source == null)
                    throw new FileNotFoundException("未找到多图层模板，请检查 PicaTemplate 发布文件。", stem + ".ase");
                Directory.CreateDirectory(WorkshopDirectory);
                // Versioned workspace file preserves existing layered artwork made with earlier templates.
                string target = Path.Combine(WorkshopDirectory, stem + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6] + ".ase");
                // Never overwrite an edited local template.
                if (!File.Exists(target))
                {
                    File.Copy(source, target);
                    // Old bundled single-frame templates specify zero duration. LibreSprite
                    // normalizes that to 1ms; only newly created copies get the 100ms default.
                    using var stream = new FileStream(target, FileMode.Open, FileAccess.ReadWrite);
                    using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
                    using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
                    if (stream.Length >= 144)
                    {
                        stream.Position = 4;
                        if (reader.ReadUInt16() == 0xA5E0 && reader.ReadUInt16() == 1)
                        {
                            stream.Position = 132;
                            if (reader.ReadUInt16() == 0xF1FA)
                            {
                                stream.Position = 136;
                                if (reader.ReadUInt16() == 0) { stream.Position = 136; writer.Write((ushort)100); }
                            }
                        }
                    }
                }
                string metaSource = Path.ChangeExtension(source, ".yeguo.json");
                string metaTarget = Path.ChangeExtension(target, ".yeguo.json");
                if (File.Exists(metaSource) && !File.Exists(metaTarget))
                    File.Copy(metaSource, metaTarget);
                string partName = part switch
                {
                    "hair" => "发型", "cset" => "套装", "clot" => "上衣",
                    "pant" => "裤装", "coat" => "外套", "hats" => "帽子",
                    "bear" => "胡须", "glas" => "眼镜", "mask" => "面饰",
                    "wing" => "翅膀", _ => part
                };
                if (_studioBridge != null)
                {
                    // The embedded editor supports multiple documents: keep unsaved tabs open.
                    if (!await StudioCommandAsync("open-document", Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(target))))
                    {
                        LibreSpriteStatus.Text = "新模板已生成，但未能在当前工作台打开；原工程仍保留。";
                        return;
                    }
                    _lastTemplate = target;
                    File.WriteAllText(Path.Combine(WorkshopDirectory, "last-project.txt"), PortableData.StoreProjectPath(target));
                    await EnsureStudioTemplateBindingAsync(_studioBridge);
                    SyncStudioInterface(_studioBridge);
                    await StudioCommandAsync("zoom", "fit");
                }
                else
                {
                    _lastTemplate = target;
                    OpenLibreSpriteOrFolder(target);
                }
                SetStudioStatusMessage($"已创建{(sex == "m" ? "男性" : "女性")}{partName}模板；原有文档保留。", 10000);
                return;
            }
            Directory.CreateDirectory(WorkshopDirectory);
            string filename = Path.Combine(WorkshopDirectory, $"yeguo_{part}_template.png");
            string guide = Path.Combine(WorkshopDirectory, $"yeguo_{part}_guide.png");
            DiyAtlasDraft.CreateEmpty(filename); // never silently fill required direction cells
            using (var map = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul))
            {
                map.Erase(SKColors.Transparent);
                using var canvas = new SKCanvas(map);
                foreach (string id in DiyAtlasDraft.RequiredCells(part))
                {
                    var cell = DiyAtlasDraft.Cell(id);
                    using var pen = new SKPaint { Color = new SKColor(38, 119, 175, 230),
                        Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = false };
                    canvas.DrawRect(new SKRect(cell.X, cell.Y,
                        cell.X + cell.Width, cell.Y + cell.Height), pen);
                }
                using var image = SKImage.FromBitmap(map);
                using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
                using var output = File.Create(guide);
                bytes.SaveTo(output);
            }
            _lastTemplate = filename;
            File.WriteAllText(Path.Combine(WorkshopDirectory, $"yeguo_{part}_readme.txt"),
                "YeGuo P 绘图模板：在 LibreSprite 中打开 yeguo_" + part +
                "_template.png，画布尺寸700×840。单独的 _guide.png 仅用于查看方向区域，不要把引导框合并到最终素材。\n" +
                "保存编辑结果为 PNG，再回 YeGuo 使用“导入成品”。必须画出必要的前后方向图层；仅有框线或预览图不能视作完成。\n" +
                "这是 YeGuo 本地模拟用图集，不代表官方服务器会接受该素材。");
            LibreSpriteStatus.Text = $"模板已生成：{part}";
            OpenLibreSpriteOrFolder(filename);
        }
        catch (Exception ex) { SetStudioStatusMessage("模板失败：" + ex.Message); }
        finally { _studioCreatingTemplate = false; }
    }

    private async Task<(string Part, int Sex)?> ChooseStudioTemplateAsync()
    {
        var dialog = new Window { Title = "新建服装模板", Width = 400, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogUiStyles.Apply(dialog);
        var part = new ComboBox { ItemsSource = DiyGarmentLibrary.Parts.Select(BeginnerStudyGuide.PartName).ToArray(), SelectedIndex = Math.Clamp(ExternalEditorPart.SelectedIndex, 0, DiyGarmentLibrary.Parts.Length - 1), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var sex = new ComboBox { ItemsSource = new[] { "跟随角色", "男", "女" }, SelectedIndex = Math.Clamp(ExternalEditorSex.SelectedIndex, 0, 2), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var body = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(24) };
        body.Children.Add(new TextBlock { Text = "新模板将在独立标签中打开，原工程保持不变。", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "服装部位" }); body.Children.Add(part);
        body.Children.Add(new TextBlock { Text = "性别" }); body.Children.Add(sex);
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消" }; var create = new Button { Content = "创建模板", Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
        cancel.Click += (_, _) => dialog.Close(false); create.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(cancel); buttons.Children.Add(create); body.Children.Add(buttons); dialog.Content = body;
        return await dialog.ShowDialog<bool>(this) ? (DiyGarmentLibrary.Parts[Math.Clamp(part.SelectedIndex, 0, DiyGarmentLibrary.Parts.Length - 1)], Math.Clamp(sex.SelectedIndex, 0, 2)) : null;
    }

    private bool _studioExchangeBusy;
    private async void ExportLibreSpriteClean_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioExchangeBusy || _studioDocumentClosing || _studioExitCleanupRunning) return;
        _studioExchangeBusy = true;
        try
        {
            if (_lastTemplate == null || !File.Exists(_lastTemplate) ||
                !string.Equals(Path.GetExtension(_lastTemplate), ".ase", StringComparison.OrdinalIgnoreCase))
            {
                LibreSpriteStatus.Text = "请先选择发型或上衣，点击导出模板打开多图层工程。";
                return;
            }
            string manifestFile = Path.ChangeExtension(_lastTemplate, ".yeguo.json");
            if (!File.Exists(manifestFile))
                throw new FileNotFoundException("缺少多图层模板元数据", manifestFile);
            if (_studioBridge == null || !_studioSessionProject)
                throw new InvalidOperationException("请在 YeGuo P 内置绘图工作台中打开模板工程后导出。");
            await _studioBridge.SendAsync("stop");
            await _studioBridge.SendAsync("save");
            await _studioBridge.SendAsync("snapshot");
            var bridgeState = _studioBridge.Read();
            if (bridgeState is not { Revision: > 0 })
                throw new InvalidDataException("内嵌绘图快照没有生成。");
            string snapshotDirectory = Path.Combine(_studioBridge.DirectoryPath,
                "snapshot-" + bridgeState.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!Directory.Exists(snapshotDirectory))
                throw new DirectoryNotFoundException("找不到内嵌绘图快照目录。");
            string result = Path.Combine(WorkshopDirectory,
                Path.GetFileNameWithoutExtension(_lastTemplate) + "_clean.png");
            await Task.Run(() => PicaLayerExporter.Export(
                manifestFile, result, snapshotDirectory));
            var check = DiyAtlasDraft.Inspect(result, TemplatePart);
            LibreSpriteStatus.Text = check.CanWearInSimulator
                ? "纯净 PNG 已生成，可点击导入成品：" + Path.GetFileName(result)
                : "纯净 PNG 已生成，但素材尚不完整：" + check.Summary;
        }
        catch (Exception ex) { SetStudioStatusMessage("导出失败：" + ex.Message); }
        finally { _studioExchangeBusy = false; }
    }

    private async void ExportAndTryOnLibreSprite_Click(object? sender, RoutedEventArgs e)
        {
        if (_studioExchangeBusy || _studioDocumentClosing || _studioExitCleanupRunning) return;
        _studioExchangeBusy = true;
        try {
            if (_studioBridge != null) {
                if (!_studioSessionProject) { LibreSpriteStatus.Text="请先切回模板工程，再完成作品。"; return; }
                await _studioBridge.SendAsync("stop");
                await _studioBridge.SendAsync("save");
            }
            if (await CompleteLibreSpriteProjectAsync()) { _studioDraft = null; RefreshStudioPreview(); }
        } catch (Exception ex) { SetStudioStatusMessage("保存失败：" + ex.Message); }
        finally { _studioExchangeBusy = false; }
    }

    private async Task<string?> PromptStudioGarmentNameAsync()
    {
        var dialog = new Window
        {
            Title = "加入自制服装", Width = 420, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        DialogUiStyles.Apply(dialog);
        var name = new TextBox
        {
            PlaceholderText = "例如：樱花短发", MinHeight = 40, MaxLength = 60,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var cancel = new Button { Content = "取消", IsCancel = true };
        var confirm = new Button
        {
            Content = "确认入库", IsDefault = true, IsEnabled = false,
            Background = Brush("#252A34"), Foreground = Brushes.White
        };
        name.TextChanged += (_, _) => confirm.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        cancel.Click += (_, _) => dialog.Close(null);
        confirm.Click += (_, _) =>
        {
            string value = (name.Text ?? "").Trim();
            if (value.Length is >= 1 and <= 60) dialog.Close(value);
        };
        dialog.Content = new Border
        {
            Padding = new Thickness(20), Background = Brush("#FFFFFF"),
            Child = new StackPanel
            {
                Spacing = 12, Children =
                {
                    new TextBlock { Text = "素材名称", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    name,
                    new TextBlock { Text = "这是自制服装库中显示的名称，不会修改绘图工程文件名。",
                        FontSize = 12, Foreground = Brush("#64748B"), TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, confirm } }
                }
            }
        };
        dialog.Opened += (_, _) => name.Focus();
        return await dialog.ShowDialog<string?>(this);
    }

    private bool _completingLibreSprite;
    private async Task<bool> CompleteLibreSpriteProjectAsync()
    {
        if (_completingLibreSprite) return false;
        _completingLibreSprite = true;
        try
        {
            if (_lastTemplate == null || !File.Exists(_lastTemplate) ||
                !string.Equals(Path.GetExtension(_lastTemplate), ".ase", StringComparison.OrdinalIgnoreCase))
            {
                LibreSpriteStatus.Text = "请先创建发型或上衣多图层模板，并在 YeGuo P 工作台中保存绘制结果。";
                return false;
            }
            string manifest = Path.ChangeExtension(_lastTemplate, ".yeguo.json");
            if (!File.Exists(manifest)) throw new FileNotFoundException("找不到模板元数据。", manifest);
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            var meta = document.RootElement;
            string part = meta.GetProperty("part").GetString() ?? "";
            int sex = meta.GetProperty("sex").GetString() switch { "m" => 1, "f" => 2, _ => -1 };
            if (part != TemplatePart || sex < 0)
            {
                LibreSpriteStatus.Text = "模板部位与当前选择不一致，请重新选择对应部位。";
                return false;
            }
            if (_studioBridge == null || !_studioSessionProject)
            {
                LibreSpriteStatus.Text = "请在 YeGuo P 内置绘图工作台中打开模板工程后完成作品。";
                return false;
            }

            StudioPublishFlyoutButton.Flyout?.Hide();
            string? name = await PromptStudioGarmentNameAsync();
            if (name == null) return false;

            using var interfaceDocument = System.Text.Json.JsonDocument.Parse(
                LibreSpriteBridge.ReadTextShared(Path.Combine(_studioBridge.DirectoryPath, "interface.json")));
            var interfaceRoot = interfaceDocument.RootElement.Clone();
            int frameCount = interfaceRoot.GetProperty("frames").GetInt32();
            if (frameCount > 1)
                return await CompleteAnimatedLibreSpriteProjectAsync(
                    name, part, sex, manifest, interfaceRoot);

            await _studioBridge.SendAsync("snapshot");
            var bridgeState = _studioBridge.Read();
            if (bridgeState is not { Revision: > 0 })
                throw new InvalidDataException("内嵌绘图快照没有生成。");
            string snapshotDirectory = Path.Combine(_studioBridge.DirectoryPath,
                "snapshot-" + bridgeState.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!Directory.Exists(snapshotDirectory))
                throw new DirectoryNotFoundException("找不到内嵌绘图快照目录。");

            string destination = Path.Combine(WorkshopDirectory,
                Path.GetFileNameWithoutExtension(_lastTemplate) + "_clean.png");
            await Task.Run(() => PicaLayerExporter.Export(
                manifest, destination, snapshotDirectory));
            var check = DiyAtlasDraft.Inspect(destination, part);
            if (!check.CanImportLocally)
            {
                LibreSpriteStatus.Text = "未导入：" + check.Summary;
                return false;
            }
            var oldDiyIds = DiyGarmentLibrary.Load(ResourcePaths.Data)
                .Select(x => x.Id).ToHashSet();
            var reserved = _all.Select(x => (x.Id, x.Serial, x.Part, x.Sex)).ToArray();
            bool approximatePoses = meta.TryGetProperty("motionExpansion", out var poseMode) &&
                poseMode.GetString() == "auto-reference-poses-v1";
            var candidate = new DiyBatchCandidate(destination, name, part, sex, destination,
                AutoGeneratedActionPoses: approximatePoses);
            var imported = await Task.Run(() => DiyBatchImport.Import(
                new[] { candidate }, null, null, ResourcePaths.Data, ResourcePaths.CostumeCache, reserved));
            if (imported.Imported != 1)
            {
                LibreSpriteStatus.Text = "导入未完成：" + string.Join("；", imported.Messages);
                return false;
            }
            // Keep the official-format individual asset.zip next to the completed PNG:
            // one action produces both previewable sheet and an H5-compatible package.
            string? exportedPackage = null;
            var created = DiyGarmentLibrary.Load(ResourcePaths.Data)
                .FirstOrDefault(x => !oldDiyIds.Contains(x.Id));
            if (created != null)
            {
                string sourcePackage = Path.Combine(ResourcePaths.CostumeCache,
                    DiyGarmentLibrary.Code(created), "asset.zip");
                if (File.Exists(sourcePackage))
                {
                    string targetPackage = Path.Combine(WorkshopDirectory,
                        WorkshopResourceIndex.YgCode(created) + "_asset.zip");
                    try
                    {
                        File.Copy(sourcePackage, targetPackage, true);
                        exportedPackage = targetPackage;
                    }
                    catch (IOException) { /* The registered source package remains intact. */ }
                    catch (UnauthorizedAccessException) { /* The registered source package remains intact. */ }
                }
            }
            ReloadResourcesAfterChange();
            if (created != null)
            {
                var garment = _all.FirstOrDefault(x => x.Id == created.Id);
                if (garment != null)
                {
                    if (_history.Current.Sex != sex) SetActorSex(sex);
                    Wear(garment);
                }
            }
            Render();
            _beginnerLessonIndex = 7;
            RefreshBeginnerLesson();
            LibreSpriteStatus.Text = exportedPackage == null
                ? "已加入自制服装，官方结构 ZIP 保存在本地素材库中。"
                : "已生成成品 PNG 与独立 H5 素材包，可在自制服装中试穿：" +
                  Environment.NewLine + Path.GetFileName(exportedPackage) +
                  (approximatePoses ? Environment.NewLine +
                   "动作姿态由底模几何推算；如有复杂衣袖或裙摆，请逐帧检查。" : "");
            if (!check.CanWearInSimulator)
                SetStudioStatusMessage("已加入自制服装：" + name + "；" + check.Summary, 15000);
            else SetStudioStatusMessage("已加入自制服装：" + name, 10000);
            return true;
        }
        catch (Exception ex) { SetStudioStatusMessage("导出并试穿失败：" + ex.Message); return false; }
        finally { _completingLibreSprite = false; }
    }

    private void RefineActionPoses_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_lastTemplate == null)
            {
                LibreSpriteStatus.Text = "请先打开专用模板并完成至少一次图集导出。";
                return;
            }
            string atlas = Path.Combine(WorkshopDirectory,
                Path.GetFileNameWithoutExtension(_lastTemplate) + "_clean.png");
            if (!File.Exists(atlas))
            {
                LibreSpriteStatus.Text = "找不到已生成的图集，请先点击「完成并试穿」或「只导出 PNG」。";
                return;
            }
            // The 700x840 atlas contains every automatically expanded action pose.
            // Users may refine any pose manually without touching their compact ASE project.
            OpenLibreSpriteOrFolder(atlas);
            LibreSpriteStatus.Text = "已打开完整动作图集。修改后请另存为 PNG，使用「导入官方素材」导入校正版。" +
                Environment.NewLine + "原 240×250 绘制模板不会被覆盖。";
        }
        catch (Exception ex) { SetStudioStatusMessage("动作姿态校正失败：" + ex.Message); }
    }

    private void OpenLibreSprite_Click(object? sender, RoutedEventArgs e)
    {
        try { OpenLibreSpriteOrFolder(_lastTemplate); }
        catch (Exception ex) { SetStudioStatusMessage("启动失败：" + ex.Message); }
    }

    private void OpenLibreSpriteOrFolder(string? image, bool referenceOnly = false, string? referencePart = null, int referenceSex = 0)
    {
        string? resourceExecutable = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "libresprite.exe"),
            Path.Combine(ResourceLocator.SourceRoot, "ThirdParty", "LibreSprite", "libresprite.exe")
        }.FirstOrDefault(File.Exists);
        if (resourceExecutable == null)
            throw new FileNotFoundException("内置 LibreSprite 资源文件缺失。");

        if (string.IsNullOrWhiteSpace(image))
        {
            DiyStudioInline_Click(null, new RoutedEventArgs());
            LibreSpriteStatus.Text = "已切换到 YeGuo P 内置绘图工作台。";
            return;
        }

        string extension = Path.GetExtension(image);
        bool supported = extension.Equals(".ase", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".aseprite", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
        if (!supported)
            throw new InvalidDataException("当前文件不能直接在 YeGuo 绘图工作台中打开。");

        if (!referenceOnly && image == _lastTemplate &&
            extension.Equals(".ase", StringComparison.OrdinalIgnoreCase))
        {
            OpenEmbeddedLibreSprite(resourceExecutable, image);
            return;
        }

        // Imported/reference images are regular editable tabs in an existing session.
        // If no session exists yet, start the same in-process core in reference mode.
        OpenEmbeddedReferenceLibreSprite(resourceExecutable, image, referencePart, referenceSex);
    }
    private bool _preparingLibreSprite;
    private async void OpenEmbeddedLibreSprite(string executable, string project)
    {
        if (_preparingLibreSprite) return;
        _preparingLibreSprite = true;
        try { await StartStudioSessionAsync(executable, project); }
        catch (Exception ex) { SetStudioStatusMessage("绘图工作区未能打开：" + ex.Message); }
        finally { _preparingLibreSprite = false; }
    }

    private async void OpenEmbeddedReferenceLibreSprite(string executable, string project, string? part, int sex)
    {
        if (_preparingLibreSprite) return;
        _preparingLibreSprite = true;
        try
        {
            if (_studioBridge != null)
            {
                // Reference materials are regular extra tabs, not a new editor session.
                bool opened = await StudioCommandAsync("open-document", Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(project)));
                if (!opened)
                {
                    LibreSpriteStatus.Text = "参考素材未能在当前工作台打开；原有工程仍保留。";
                    return;
                }
                SyncStudioInterface(_studioBridge);
                await StudioCommandAsync("zoom", "fit");
            }
            else await StartStudioSessionAsync(executable, project, true, part, sex);
        }
        catch (Exception ex) { SetStudioStatusMessage("参考素材未能在工作台内打开：" + ex.Message); }
        finally { _preparingLibreSprite = false; }
    }

    private async void ImportLibreSpriteSheet_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioExchangeBusy || _studioDocumentClosing || _studioExitCleanupRunning) return;
        _studioExchangeBusy = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择 LibreSprite 导出的皮卡堂 PNG 图集",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("PNG 图集") { Patterns = new[] { "*.png" } } }
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            string part = TemplatePart;
            var inspected = DiyAtlasDraft.Inspect(path, part);
            if (!inspected.CanImportLocally)
            {
                LibreSpriteStatus.Text = "未通过：" + inspected.Summary;
                return;
            }
            string? name = await PromptStudioGarmentNameAsync();
            if (name == null) return;
            int sex = ExternalEditorSex.SelectedIndex;
            if (sex is < 0 or > 2)
            {
                LibreSpriteStatus.Text = "请选择性别。";
                return;
            }
            var reserved = _all.Select(x => (x.Id, x.Serial, x.Part, x.Sex)).ToArray();
            var candidate = new DiyBatchCandidate(path, name, part, sex, path);
            var result = await Task.Run(() => DiyBatchImport.Import(new[] { candidate }, null, null,
                ResourcePaths.Data, ResourcePaths.CostumeCache, reserved));
            if (result.Imported != 1)
            {
                LibreSpriteStatus.Text = "导入未完成：" + string.Join("；", result.Messages);
                return;
            }
            ReloadResourcesAfterChange();
            Render();
            SetStudioStatusMessage("已导入自制服装：" + name + (inspected.CanWearInSimulator ? "" : "；" + inspected.Summary), 15000);
        }
        catch (Exception ex) { SetStudioStatusMessage("导入失败：" + ex.Message); }
        finally { _studioExchangeBusy = false; }
    }
}
