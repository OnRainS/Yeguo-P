using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioRestoringWorkspace;
    private string StudioSessionPath => Path.Combine(WorkshopDirectory, "last-session.json");

    private StudioSessionState ReadStudioResumeWorkspace()
    {
        try
        {
            var session = JsonSerializer.Deserialize<StudioSessionState>(File.ReadAllText(StudioSessionPath));
            if (session != null)
            {
                var resolved = session.Resolve(PortableData.ResolveProjectPath);
                if (resolved.Projects.Length > 0) return resolved;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        string? last = LastStudioProject();
        return last == null ? new(Array.Empty<string>(), null) : new(new[] { last }, last);
    }

    private static JsonDocument ReadStudioExitState(LibreSpriteBridge bridge) =>
        JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "exit-state.json")));

    private async Task<string> SaveStudioWorkspaceForExitAsync(LibreSpriteBridge bridge)
    {
        await bridge.SendAsync("exit-prepare");
        // Capture the active document before walking the tabs.
        using var initial = ReadStudioExitState(bridge);
        var root = initial.RootElement;
        int activeId = root.GetProperty("documentId").GetInt32();
        int[] ids = StudioSessionState.DocumentOrder(root);
        var savedPaths = new List<string>();
        string? activePath = null;
        var generations = new Dictionary<int, long>();
        foreach (int id in ids)
        {
            // Prepare already committed the initially active editor. Each other
            // selection commits its transform and stops playback in one native tick.
            if (id != activeId || generations.Count != 0)
                await bridge.SendAsync("exit-select", id.ToString(CultureInfo.InvariantCulture));
            using var selected = ReadStudioExitState(bridge);
            var current = selected.RootElement;
            if (current.GetProperty("documentId").GetInt32() != id)
                throw new InvalidOperationException("无法切换到待保存的工程。");
            bool dirty = current.GetProperty("documents").EnumerateArray()
                .First(d => d.GetProperty("id").GetInt32() == id).GetProperty("dirty").GetBoolean();
            string project = current.GetProperty("project").GetString() ?? "";
            // New, imported/non-ASE, missing or colliding paths get a new real ASE
            // project under the user's selected workshop folder, never a draft cache.
            bool existing = Path.IsPathFullyQualified(project) && IsStudioProjectFile(project) &&
                File.Exists(project) && !savedPaths.Contains(project, StringComparer.OrdinalIgnoreCase);
            string path = existing ? Path.GetFullPath(project) : Path.Combine(WorkshopDirectory,
                $"Untitled_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.ase");
            if (!existing)
                Directory.CreateDirectory(WorkshopDirectory);
            if (dirty || !existing)
            {
                await bridge.SendAsync("save-document-as", Convert.ToHexString(Encoding.UTF8.GetBytes(path)));
                using var saved = ReadStudioExitState(bridge);
                var result = saved.RootElement;
                if (result.GetProperty("documentId").GetInt32() != id ||
                    !string.Equals(result.GetProperty("project").GetString(), path, StringComparison.OrdinalIgnoreCase) ||
                    result.GetProperty("documents").EnumerateArray().First(d => d.GetProperty("id").GetInt32() == id)
                        .GetProperty("dirty").GetBoolean() || !File.Exists(path))
                    throw new IOException("工程保存失败：" + Path.GetFileName(path));
                // Copy any pre-existing per-document metadata when the document
                // acquires a new path, using the same mapping as manual Save As.
                if (!string.Equals(project, path, StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(project))
                {
                    string mapping = Path.ChangeExtension(project, ".yeguo.json");
                    string target = Path.ChangeExtension(path, ".yeguo.json");
                    if (File.Exists(mapping) && !File.Exists(target)) File.Copy(mapping, target, overwrite: false);
                }
                SyncStudioProjectMapping(bridge, id, path, false);
            }
            using (var verified = ReadStudioExitState(bridge))
                generations[id] = verified.RootElement.GetProperty("editGeneration").GetInt64();
            savedPaths.Add(path);
            if (id == activeId) activePath = path;
        }
        using var final = ReadStudioExitState(bridge);
        var finalDocs = final.RootElement.GetProperty("documents").EnumerateArray().ToArray();
        if (finalDocs.Length != ids.Length || finalDocs.Any(d => d.GetProperty("dirty").GetBoolean() ||
            !generations.TryGetValue(d.GetProperty("id").GetInt32(), out long generation) ||
            d.GetProperty("generation").GetInt64() != generation))
            throw new IOException("仍有未保存修改，请重新关闭软件。");
        Directory.CreateDirectory(WorkshopDirectory);
        activePath ??= savedPaths.LastOrDefault();
        var session = new StudioSessionState(savedPaths.Select(PortableData.StoreProjectPath).ToArray(),
            activePath == null ? null : PortableData.StoreProjectPath(activePath));
        AtomicTextFile.Write(StudioSessionPath, JsonSerializer.Serialize(session));
        if (activePath != null)
            AtomicTextFile.Write(Path.Combine(WorkshopDirectory, "last-project.txt"), PortableData.StoreProjectPath(activePath));
        return string.Join(" ", ids.Select(id => FormattableString.Invariant($"{id} {generations[id]}")));
    }

    private async Task RestoreStudioWorkspaceAsync()
    {
        if (_studioRestoringWorkspace || _studioStarting || _studioProjectFileBusy || _studioExitCleanupRunning) return;
        var session = ReadStudioResumeWorkspace();
        if (session.Projects.Length == 0)
        {
            SetStudioStatusMessage("上次工程已移动，请使用文件菜单重新打开。");
            return;
        }
        _studioRestoringWorkspace = true;
        var opened = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string path in session.Projects)
            {
                await OpenStudioProjectFileAsync(path);
                if (_studioBridge is not { } bridge) continue;
                using var state = ReadStudioCloseState(bridge);
                var root = state.RootElement;
                if (string.Equals(root.GetProperty("project").GetString(), path, StringComparison.OrdinalIgnoreCase))
                    opened[path] = root.GetProperty("documentId").GetInt32();
            }
            if (_studioBridge is { } restored && session.ActiveProject != null &&
                opened.TryGetValue(session.ActiveProject, out int id))
            {
                await restored.SendAsync("document", id.ToString(CultureInfo.InvariantCulture));
                await EnsureStudioTemplateBindingAsync(restored);
                SyncStudioInterface(restored);
            }
            SetStudioStatusMessage($"已恢复 {opened.Count}/{session.Projects.Length} 个上次绘图工程。", 10000);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Restore studio workspace", ex);
            SetStudioStatusMessage("恢复上次绘制未完成：" + ex.Message, 15000);
        }
        finally { _studioRestoringWorkspace = false; }
    }

    private async Task ShowStudioExitSaveFailureAsync()
    {
        var dialog = new Window { Title = "工程未能保存", Width = 420, CanResize = false,
            ShowInTaskbar = false, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogUiStyles.Apply(dialog);
        var ok = new Button { Content = "确定", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        ok.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16,
            Children = { new TextBlock { Text = "保存或关闭工程时遇到问题，软件没有退出。请确认工程状态和文件权限后重试。",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap }, ok } };
        await dialog.ShowDialog(this);
    }
}
