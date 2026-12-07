using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioDocumentClosing;

    private void HandleStudioCloseShortcut(KeyEventArgs e)
    {
        if (_studioBridge != null && e.Key == Key.W && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = CloseStudioDocumentAsync();
        }
    }


    private JsonDocument ReadStudioCloseState(LibreSpriteBridge bridge) =>
        JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));

    private async Task CloseStudioDocumentAsync(int? requestedId = null, bool all = false, bool automatic = false)
    {
        if (_studioStarting || _studioExchangeBusy || (_studioExitCleanupRunning && !automatic)) return;
        if (IsYeGuoNativeCanvasMode && _studioNativeDocument != null && _studioBridge == null)
        {
            if (_studioDocumentClosing) return;
            _studioDocumentClosing = true;
            try
            {
                string name = Path.GetFileName(_studioNativeProjectPath ?? "YeGuo 原生工程");
                int choice = _studioNativeDocument.Dirty
                    ? await ConfirmStudioDocumentCloseAsync(name)
                    : 2;
                if (choice == 0) return;
                if (choice == 1 && !SaveYeGuoNativeDocument()) return;
                ResetStudioSession();
                SetStudioStatusMessage("已关闭工程：" + name);
            }
            finally
            {
                _studioDocumentClosing = false;
            }
            return;
        }

        var bridge = _studioBridge;
        if (bridge == null || _studioDocumentClosing) return;
        var host = _studioHost;
        bool lastCloseStarted = false;
        bool emptyConfirmed = false;
        _studioDocumentClosing = true;
        try
        {
            using var initial = ReadStudioCloseState(bridge);
            int[] targets = all
                ? initial.RootElement.GetProperty("documents").EnumerateArray().Select(d => d.GetProperty("id").GetInt32()).ToArray()
                : new[] { requestedId ?? initial.RootElement.GetProperty("documentId").GetInt32() };
            foreach (int id in targets)
            {
                if (id == 0 || _studioBridge != bridge) break;
                // Selecting a document and closing it are separate acknowledged operations.
                using (var beforeSelect = ReadStudioCloseState(bridge))
                    if (beforeSelect.RootElement.GetProperty("documentId").GetInt32() != id)
                        await bridge.SendAsync("document", id.ToString(CultureInfo.InvariantCulture));
                using var selected = ReadStudioCloseState(bridge);
                var root = selected.RootElement;
                if (root.GetProperty("documentId").GetInt32() != id) break;
                long generation = root.GetProperty("editGeneration").GetInt64();
                var doc = root.GetProperty("documents").EnumerateArray().First(d => d.GetProperty("id").GetInt32() == id);
                bool dirty = doc.GetProperty("dirty").GetBoolean();
                string name = doc.GetProperty("name").GetString() ?? "未命名工程";
                if (automatic && dirty)
                    throw new IOException("保存后工程再次发生修改：" + name);
                int choice = dirty ? await ConfirmStudioDocumentCloseAsync(name) : 2;
                if (choice == 0 || _studioBridge != bridge) break;
                if (!StudioCloseTargetMatches(bridge, id, generation))
                {
                    SetStudioStatusMessage("工程在确认期间发生变化，本次未关闭，请重新操作。");
                    break;
                }
                if (choice == 1)
                {
                    string project = root.GetProperty("project").GetString() ?? "";
                    string? path = project;
                    if (!File.Exists(project) || !(Path.GetExtension(project).Equals(".ase", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(project).Equals(".aseprite", StringComparison.OrdinalIgnoreCase)))
                    {
                        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                        {
                            Title = "保存工程后关闭", DefaultExtension = "ase",
                            SuggestedStartLocation = await StudioProjectFolderAsync(project),
                            SuggestedFileName = Path.GetFileNameWithoutExtension(name) + ".ase",
                            FileTypeChoices = new[] { new FilePickerFileType("可编辑动画工程") { Patterns = new[] { "*.ase", "*.aseprite" } } }
                        });
                        path = file?.TryGetLocalPath();
                        if (string.IsNullOrWhiteSpace(path)) break;
                        if (!StudioCloseTargetMatches(bridge, id, generation)) { SetStudioStatusMessage("工程发生变化，本次未保存或关闭。"); break; }
                    }
                    await bridge.SendAsync("save-document-as", Convert.ToHexString(Encoding.UTF8.GetBytes(path!)));
                    using var saved = ReadStudioCloseState(bridge);
                    if (saved.RootElement.GetProperty("documentId").GetInt32() != id ||
                        saved.RootElement.GetProperty("documents").EnumerateArray().First(d => d.GetProperty("id").GetInt32() == id).GetProperty("dirty").GetBoolean())
                    { SetStudioStatusMessage("保存尚未完成，工程保持打开。"); break; }
                    generation = saved.RootElement.GetProperty("editGeneration").GetInt64();
                }
                // The last-document destroy switches native LibreSprite to its
                // home screen. Hide the child before issuing it, after the user
                // has confirmed and the document generation has been checked.
                using (var beforeClose = ReadStudioCloseState(bridge))
                {
                    if (beforeClose.RootElement.GetProperty("documents").GetArrayLength() == 1)
                    {
                        lastCloseStarted = true;
                        host?.BeginOwnedShutdown(deferSessionCleanup: _studioExitCleanupRunning);
                    }
                }
                await bridge.SendAsync("close-document", FormattableString.Invariant($"{id} {generation} {(choice == 2 && dirty ? 1 : 0)}"));
                using (var afterClose = ReadStudioCloseState(bridge))
                {
                    if (afterClose.RootElement.GetProperty("documents").GetArrayLength() == 0)
                    {
                        emptyConfirmed = true;
                        await ShutdownEmptyStudioAsync(bridge, host);
                        return;
                    }
                }
                if (lastCloseStarted)
                {
                    host?.CancelOwnedShutdown();
                    lastCloseStarted = false;
                }
                if (!automatic) SyncStudioInterface(bridge);
                SetStudioStatusMessage("已关闭工程：" + name);
            }
            if (_studioBridge == bridge)
            {
                using var remaining = ReadStudioCloseState(bridge);
                if (remaining.RootElement.GetProperty("documents").GetArrayLength() == 0)
                {
                    emptyConfirmed = true;
                    await ShutdownEmptyStudioAsync(bridge, host);
                }
            }
        }
        catch (Exception ex)
        {
            string detail = ex.Message switch
            {
                "Finish the selection transform before closing" => "请先确认或结束当前选区变换，再关闭工程。",
                "Document changed; close was cancelled" => "确认期间工程发生变化，请重新关闭。",
                "Save or confirm discard before closing" => "请先保存，或明确选择不保存。",
                _ => ex.Message
            };
            CrashLog.Write("Studio close document", ex);
            SetStudioStatusMessage("工程未关闭：" + detail);
        }
        finally
        {
            if (lastCloseStarted && !emptyConfirmed && ReferenceEquals(_studioBridge, bridge))
            {
                // A failed last close may still have completed in the engine.
                // Only restore the original canvas if a document remains.
                try
                {
                    using var state = ReadStudioCloseState(bridge);
                    if (state.RootElement.GetProperty("documents").GetArrayLength() > 0)
                        host?.CancelOwnedShutdown();
                    else await ShutdownEmptyStudioAsync(bridge, host);
                }
                catch (Exception ex)
                {
                    ReportStudioSyncError(bridge, "关闭工程", ex);
                }
            }
            _studioDocumentClosing = false;
        }
    }

    private async Task ShutdownEmptyStudioAsync(LibreSpriteBridge bridge, LibreSpriteNativeHost? host)
    {
        host?.BeginOwnedShutdown(deferSessionCleanup: _studioExitCleanupRunning);
        if (host?.HasRunningEditor == true)
        {
            await bridge.SendAsync("shutdown-empty");
            await host.ShutdownOwnedEditorAsync();
        }
        if (ReferenceEquals(_studioBridge, bridge))
        {
            _studioTimer.Stop();
            if (!_studioExitCleanupRunning)
            {
                try { File.Delete(StudioSessionPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (_studioExitCleanupRunning)
                _studioBridge = null; // The application is exiting; do not rebuild the workbench.
            else
                ResetStudioSession();
        }
    }

    private bool StudioCloseTargetMatches(LibreSpriteBridge bridge, int id, long generation)
    {
        if (_studioBridge != bridge) return false;
        using var state = ReadStudioCloseState(bridge);
        return state.RootElement.GetProperty("documentId").GetInt32() == id &&
            state.RootElement.GetProperty("editGeneration").GetInt64() == generation;
    }

    private async Task<int> ConfirmStudioDocumentCloseAsync(string name)
    {
        // Keep the native UI thread idle: a sleeping native Alert in a child window
        // can block Windows input for the host's attached window hierarchy.
        var dialog = new Window { Title = "关闭工程", Width = 480, CanResize = false, ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#F4F5F7") };
        DialogUiStyles.Apply(dialog);
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        content.Children.Add(new TextBlock { Text = "保存修改后再关闭？", FontSize = 18, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock { Text = name + "\n不保存会丢弃此工程尚未保存的修改。", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        foreach (var (text, result) in new[] { ("取消", 0), ("不保存", 2), ("保存并关闭", 1) })
        {
            var button = new Button { Content = text };
            if (result == 1) { button.Background = Brush("#252A34"); button.Foreground = Brushes.White; }
            button.Click += (_, _) => dialog.Close(result);
            buttons.Children.Add(button);
        }
        content.Children.Add(buttons); dialog.Content = content;
        return await dialog.ShowDialog<int>(this);
    }
}
