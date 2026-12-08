using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioImportingAsset, _studioPickingAsset;

    private async Task ImportCatalogAssetAsync(Garment item)
    {
        if (!ResourcePaths.AssetExists(item.Path) && !await EnsureOfficialGarmentReadyAsync(item))
            return;

        string code = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + item.Part + item.Serial.ToString("000");
        if (!_diyGarmentIds.Contains(item.Id) &&
            !File.Exists(Path.Combine(ResourcePaths.CostumeCache, code, "player_override.flag")) &&
            !CostumePackStore.ContainsEntry(code, "asset.zip") &&
            (CostumePackStore.ContainsEntry(code, OfficialResourceSnapshot.PrunedArchiveMarker) ||
             ResourceUpdateService.LastSnapshot?.CanDownload(code) == true))
        {
            if (!await EnsureOfficialGarmentReadyAsync(item, requireArchive: true)) return;
        }
        string? source = FindCatalogAssetSource(item);
        if (source == null) {
            DiyStudioInline_Click(null, new RoutedEventArgs());
            SetStudioStatusMessage("这件素材只有预览缓存。请先在资源中心下载完整素材包，再导入工作台。", 10000);
            return;
        }
        await ImportStudioAssetAsync(source, item.Name, item.Part, item.Sex);
    }

    private string? FindCatalogAssetSource(Garment item)
    {
        string code = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + item.Part + item.Serial.ToString("000");
        string? source = ResourcePaths.FindCostumeFile(code, "asset.zip");

        source ??= ResourcePaths.FindCostumeFile(code, "source.png");
        source ??= ResourcePaths.FindCostumeFile(code, "00.png");
        source ??= FindDynamicAsset(code, "00.png");
        return source;
    }

    private bool _catalogExportingPng;

    private async Task ExportCatalogAssetPngAsync(Garment item)
    {
        if (_catalogExportingPng) return;
        _catalogExportingPng = true;
        try
        {
            if (!ResourcePaths.AssetExists(item.Path) && !await EnsureOfficialGarmentReadyAsync(item))
                return;

            string stem = string.Concat(item.Name.Select(c =>
                Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
            if (stem.Length == 0) stem = "素材";
            if (stem.Length > 80) stem = stem[..80].TrimEnd('.');
            string code = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + item.Part + item.Serial.ToString("000");

            string? Find(string filename)
            {
                if (filename == "catalog.png" && ResourcePaths.AssetExists(item.Path)) return ResourcePaths.MaterializeAsset(item.Path);
                return ResourcePaths.FindCostumeFile(code, filename);
            }

            // Reconstruct a clean 700×840 player DIY atlas from native large art
            // and front/back neutral cells; leave motion strips for the optional editor step.
            bool useMask = CatalogUsesWhiteMask(item);
            var export = await Task.Run(() => CatalogPngExporter.Create(item.Part, Find, useMask));
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出可再导入的自制图集 PNG",
                SuggestedFileName = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + item.Part + "000_" + stem + ".png",
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG 图片") { Patterns = new[] { "*.png" } } }
            });
            if (file == null) return;
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            await stream.WriteAsync(export.Png);
            await stream.FlushAsync();
            ShowStatus("已导出「" + item.Name + "」700×840 可再导入图集。只保留主图与正背基础帧；动作帧可在工作台中单独生成。");
        }
        catch (Exception ex) { ShowStatus("PNG 导出失败：" + ex.Message); }
        finally { _catalogExportingPng = false; }
    }

    private async Task PickStudioAssetAsync(bool reference = false)
    {
        if (_studioPickingAsset || _studioImportingAsset || _preparingLibreSprite || _studioCreatingTemplate) return;
        _studioPickingAsset = true;
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = reference ? "导入底模图片" : "导入素材到工作台（创建编辑副本）", AllowMultiple = !reference,
                SuggestedStartLocation = await StudioProjectFolderAsync(LastStudioProject()),
                FileTypeFilter = new[] { new FilePickerFileType(reference ? "底模图片" : "图片、动画与绘图工程") {
                    Patterns = reference ? new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp" } :
                        new[] { "*.png", "*.gif", "*.ase", "*.aseprite", "*.zip", "*.jpg", "*.jpeg", "*.bmp", "*.webp" } } }
            });
            foreach (var file in files)
                if (file.TryGetLocalPath() is { } path) await ImportStudioAssetAsync(path, reference: reference);
        } catch (Exception ex) { DiyStudioInline_Click(null, new RoutedEventArgs()); SetStudioStatusMessage("素材导入失败：" + ex.Message, 10000); }
        finally { _studioPickingAsset = false; }
    }

    private async void ImportStudioReferenceFile_Click(object? sender, RoutedEventArgs e) => await PickStudioAssetAsync(reference: true);

    private void InitializeStudioFileDrop()
    {
        DragDrop.SetAllowDrop(StudioPanel, true);
        StudioPanel.AddHandler(DragDrop.DragOverEvent, StudioFiles_DragOver);
        StudioPanel.AddHandler(DragDrop.DropEvent, StudioFiles_Drop);
    }
    private void StudioFiles_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.TryGetFiles()?.Any(f => f.TryGetLocalPath() is { } p && StudioAssetImporter.Supports(p)) == true
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void StudioFiles_Drop(object? sender, DragEventArgs e)
    {
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
        e.Handled = true;
        if (paths != null) await ImportDroppedStudioFilesAsync(paths);
    }
    private async Task ImportDroppedStudioFilesAsync(string[] paths)
    {
        if (!_studioUiState.StudioMode || _studioExitCleanupRunning || _studioDocumentClosing || _studioPickingAsset || _studioImportingAsset) return;
        foreach (string path in paths.Where(StudioAssetImporter.Supports).Where(File.Exists))
            await ImportStudioAssetAsync(path);
    }

    private async Task<string?> ImportStudioAssetAsync(string source, string? name = null, string? part = null, int sex = 0, bool reference = false)
    {
        if (_studioExitCleanupRunning || _studioDocumentClosing || _studioStarting || _studioProjectFileBusy || _studioImportingAsset || _preparingLibreSprite || _studioCreatingTemplate) { SetStudioStatusMessage("正在准备工程，请稍候。"); return null; }
        _studioImportingAsset = true;
        var existingBridge = _studioBridge;
        try {
            DiyStudioInline_Click(null, new RoutedEventArgs());
            SetStudioStatusMessage("正在读取原素材并创建编辑副本…", 30000);
            int templateSex = sex is 1 or 2 ? sex : RenderState.Sex;
            string workspace = WorkshopDirectory;
            var (asset, smallNotice) = await Task.Run(() => {
                var prepared = reference ? StudioAssetImporter.PrepareReference(source, workspace, templateSex) :
                    StudioAssetImporter.Prepare(source, workspace, name, part, templateSex);
                string notice = "";
                if (prepared.IsTemplate) {
                    using var mapping = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(prepared.Path, ".yeguo.json")));
                    if (mapping.RootElement.TryGetProperty("poseFrames", out var frames))
                        notice = "已展开" + frames.GetArrayLength() + "个原始小人物动作格，可在时间轴逐帧编辑；标签区分动作组。";
                    else if (mapping.RootElement.TryGetProperty("smallCharacterSource", out var small))
                        notice = small.GetString() == "missing" ? "当前只有大人物动画，缺少小人物原图；请导入完整H5包。" :
                            small.GetString() == "static-original" ? "小人物已恢复原始方向/动作素材；原包未提供小人物时间动画。" : "小人物动画随时间轴切帧。";
                }
                return (prepared, notice);
            });
            if (_studioBridge != existingBridge) throw new InvalidOperationException("工作台会话已变化，请重新导入。");
            if (existingBridge != null) {
                await existingBridge.SendAsync("open-document", Convert.ToHexString(Encoding.UTF8.GetBytes(asset.Path)));
                await EnsureStudioTemplateBindingAsync(existingBridge);
                // Initial viewport fitting is queued by SyncStudioInterface after layout.
                SyncStudioInterface(existingBridge);
            } else {
                string executable = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "libresprite.exe");
                await StartStudioSessionAsync(executable, asset.Path, !asset.IsTemplate,
                    asset.Part ?? TemplatePart, asset.Sex);
            }
            if (_studioBridge is not { } opened) throw new InvalidOperationException("未能启动绘图工作台。");
            using (var state = ReadStudioCloseState(opened)) {
                if (!string.Equals(state.RootElement.GetProperty("project").GetString(), asset.Path, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("绘图内核未能打开此素材。");
            }
            if (reference) {
                using var state = ReadStudioCloseState(opened);
                var paint = state.RootElement.GetProperty("layers").EnumerateArray().FirstOrDefault(l => l.GetProperty("name").GetString() == "绘制");
                if (paint.ValueKind == System.Text.Json.JsonValueKind.Object)
                    await opened.SendAsync("layer-index", paint.GetProperty("index").GetInt32().ToString());
                SyncStudioInterface(opened);
                SetStudioStatusMessage("已导入底模，原尺寸保留；在上方绘制层开始创作。", 20000);
                return asset.Path;
            }
            SetStudioStatusMessage("已导入「" + asset.Name + "」的编辑副本。原素材保留；可手绘、另存 ASE。" +
                (asset.IsTemplate ? "已按分类放入对应模板图层，试穿已开启。" : "普通图片可编辑；动作格不会自动变成时间帧。") + smallNotice, 20000);
            return asset.Path;
        } catch (Exception ex) { SetStudioStatusMessage("素材导入失败：" + ex.Message, 10000); return null; }
        finally { _studioImportingAsset = false; }
    }
}
