using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private string? _studioDisplayedProject;
    private bool _studioProjectFileBusy;
    private static bool IsStudioProjectFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ase" or ".aseprite";
    private async Task<IStorageFolder?> StudioProjectFolderAsync(string? current = null)
    {
        string? directory = current != null ? Path.GetDirectoryName(current) : null;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory) || IsInternalStudioPath(current!))
        {
            directory = PortableData.Projects;

        }
        return await StorageProvider.TryGetFolderFromPathAsync(directory);
    }
    private bool IsInternalStudioPath(string path) => Path.IsPathFullyQualified(path) &&
        (string.Equals(Path.GetFullPath(path), WorkshopDirectory, StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(path).StartsWith(WorkshopDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    private void RememberStudioProject(string path)
    {
        if (_studioExitCleanupRunning || !IsStudioProjectFile(path) || !File.Exists(path)) return;
        try {
            Directory.CreateDirectory(WorkshopDirectory);
            File.WriteAllText(Path.Combine(WorkshopDirectory, "last-project.txt"), PortableData.StoreProjectPath(path));
            UpdateStudioResumeButton();
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    private void TrackStudioProject(string? path)
    {
        string? savedPath = !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path) ? path : null;
        if (savedPath != _studioDisplayedProject) {
            _studioDisplayedProject = savedPath;
            if (savedPath != null) RememberStudioProject(savedPath);
        }

    }
    private void StudioLocateProject_Click(object? sender, RoutedEventArgs e)
    {
        try {
            string? path = _studioDisplayedProject ?? ReadStudioResumeWorkspace().ActiveProject;
            if (path != null && File.Exists(path)) {
                Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + path + "\"", UseShellExecute = true });
            } else SetStudioStatusMessage("当前工程尚未保存，请使用文件菜单中的保存。");
        } catch (Exception ex) { SetStudioStatusMessage("无法打开工程目录：" + ex.Message); }
    }
    // LibreSprite owns all saving. Carry the garment mapping alongside a successful
    // native Save As of the same document; never borrow another tab's configuration.
    private LibreSpriteBridge? _studioProjectPathBridge;
    private readonly Dictionary<int, string> _studioProjectPaths = new();
    private void SyncStudioProjectMapping(LibreSpriteBridge bridge, int documentId, string path, bool dirty)
    {
        if (_studioProjectPathBridge != bridge)
        {
            _studioProjectPaths.Clear();
            _studioProjectPathBridge = bridge;
        }
        if (documentId == 0 || !IsStudioProjectFile(path) || !File.Exists(path)) return;
        if (_studioProjectPaths.TryGetValue(documentId, out var previous) &&
            !string.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
        {
            if (dirty) return;
            string source = Path.ChangeExtension(previous, ".yeguo.json");
            string target = Path.ChangeExtension(path, ".yeguo.json");
            if (File.Exists(source) && !File.Exists(target))
            {
                try { File.Copy(source, target, overwrite: false); }
                catch (IOException) { SetStudioStatusMessage("工程已保存，但服装配置未能复制，请检查目标目录。", 10000); return; }
                catch (UnauthorizedAccessException) { SetStudioStatusMessage("工程已保存，但服装配置目录不可写。", 10000); return; }
            }
        }
        _studioProjectPaths[documentId] = path;
    }
    private async Task PickStudioProjectFileAsync()
    {
        if (_studioProjectFileBusy || _studioPickingAsset || _studioImportingAsset || _preparingLibreSprite || _studioCreatingTemplate) return;
        _studioPickingAsset = true;
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = "打开已有工程（继续编辑原文件）", AllowMultiple = false,
                SuggestedStartLocation = await StudioProjectFolderAsync(_studioDisplayedProject ?? LastStudioProject()),
                FileTypeFilter = new[] { new FilePickerFileType("ASE 可编辑工程") { Patterns = new[] { "*.ase", "*.aseprite" } } }
            });
            string? path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path != null) await OpenStudioProjectFileAsync(path);
        } catch (Exception ex) { SetStudioStatusMessage("打开工程失败：" + ex.Message); }
        finally { _studioPickingAsset = false; }
    }
    private async Task OpenStudioProjectFileAsync(string path)
    {
        if (_studioExitCleanupRunning || _studioProjectFileBusy || _preparingLibreSprite || _studioImportingAsset || _studioCreatingTemplate) return;
        _studioProjectFileBusy = true;
        try {
            if (!File.Exists(path) || !IsStudioProjectFile(path)) { SetStudioStatusMessage("工程不存在或格式不支持。"); return; }
            DiyStudioInline_Click(null, new RoutedEventArgs());
            if (_studioBridge is { } bridge) {
                using var current = ReadStudioCloseState(bridge);
                if (!string.Equals(current.RootElement.GetProperty("project").GetString(), path, StringComparison.OrdinalIgnoreCase))
                    await bridge.SendAsync("open-document", Convert.ToHexString(Encoding.UTF8.GetBytes(path)));
                await EnsureStudioTemplateBindingAsync(bridge);
                SyncStudioInterface(bridge);
                await bridge.SendAsync("zoom", "fit");
            } else {
                _preparingLibreSprite = true;
                try {
                    await StartStudioSessionAsync(Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "libresprite.exe"),
                        path, !File.Exists(Path.ChangeExtension(path, ".yeguo.json")), TemplatePart, RenderState.Sex);
                } finally { _preparingLibreSprite = false; }
            }
            if (_studioBridge is { } opened) {
                using var state = ReadStudioCloseState(opened);
                string actual = state.RootElement.GetProperty("project").GetString() ?? "";
                TrackStudioProject(actual);
                SetStudioStatusMessage("已打开工程：" + actual, 12000);
            }
        } catch (Exception ex) { SetStudioStatusMessage("打开工程失败：" + ex.Message, 10000); }
        finally { _studioProjectFileBusy = false; }
    }
}
