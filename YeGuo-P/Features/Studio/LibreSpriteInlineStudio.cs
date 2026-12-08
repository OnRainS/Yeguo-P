using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private LibreSpriteBridge? _studioBridge;
    private LibreSpriteNativeHost? _studioHost;
    private readonly DispatcherTimer _studioTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _studioPolling, _studioTimerConnected;
    private int _studioResizeSerial;
    private async void QueueStudioResizeRecenter(LibreSpriteNativeHost host, LibreSpriteBridge bridge)
    {
        int serial = ++_studioResizeSerial;
        // Wait until the native child is stable; keep its existing zoom unchanged.
        await Task.Delay(420);
        if (serial != _studioResizeSerial || !ReferenceEquals(_studioHost, host) ||
            !ReferenceEquals(_studioBridge, bridge) || !host.IsEmbedded ||
            !StudioCanvasWorkspace.IsVisible || _studioExitCleanupRunning) return;
        // Do not override the initial per-document fit.
        if (_studioViewedDocuments.Count == 0) return;
        try { await bridge.SendAsync("view-center"); }
        catch (Exception ex) { CrashLog.Write("Studio resize recenter", ex); }
    }
    private bool _studioExitCleanupRunning, _studioExitCleanupComplete;
    private DateTime _studioStatusHoldUntilUtc;
    private static string LocalizeStudioStatusError(string message)
    {
        int separator = Math.Max(message.LastIndexOf('：'), message.LastIndexOf(':'));
        if (separator < 0 || separator == message.Length - 1) return message;
        string prefix = message[..separator];
        if (!new[] { "失败", "异常", "未完成", "未关闭", "错误", "无法", "暂不可用", "未切换", "未能", "取消退出", "不可用" }
            .Any(marker => prefix.Contains(marker, StringComparison.Ordinal))) return message;
        string detail = message[(separator + 1)..].Trim();
        if (!detail.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z')) return message;
        CrashLog.Write("Studio status", detail);
        return message[..(separator + 1)] + "操作详情暂无法识别，请检查工程状态、文件权限和参数后重试。";
    }

    private void SetStudioStatusMessage(string message, int holdMilliseconds = 5000)
    {
        message = LocalizeStudioStatusError(message);
        LibreSpriteStatus.Text = message;
        _studioStatusHoldUntilUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(0, holdMilliseconds));
    }

    private async void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_studioStarting || _studioExchangeBusy || _studioRestoringWorkspace || _studioProjectFileBusy ||
            _studioImportingAsset || _studioCreatingTemplate || _studioBindingBusy || _studioFilePickerOpen || _studioAlertOpen)
        {
            e.Cancel = true;
            SoftwareUpdateService.CancelRestartRequest();
            SetStudioStatusMessage("正在处理绘图工程，请等待当前操作完成后再退出。");
            return;
        }
        if (_studioExitCleanupComplete || _studioHost?.HasRunningEditor != true) return;
        e.Cancel = true;
        if (_studioExitCleanupRunning || _studioDocumentClosing || _studioStarting || _studioExchangeBusy) return;
        var host = _studioHost;
        _studioExitCleanupRunning = true;
        try
        {
            _studioTimer.Stop();
            if (_studioBridge is { } bridge)
            {
                // Save every document before closing any of them; the native batch
                // validates the entire saved generation set before destroying a tab.
                string savedDocuments = await SaveStudioWorkspaceForExitAsync(bridge);
                host.BeginOwnedShutdown(deferSessionCleanup: true);
                await bridge.SendAsync("exit-close-saved", savedDocuments);
                using (var closeState = ReadStudioExitState(bridge))
                    if (closeState.RootElement.GetProperty("documents").GetArrayLength() != 0)
                        throw new InvalidOperationException("仍有打开的绘图工程，已取消退出。");
                await ShutdownEmptyStudioAsync(bridge, host);
            }
            else await host.ShutdownOwnedEditorAsync();
            _studioExitCleanupComplete = true;
        }
        catch (Exception ex)
        {
            if (_studioBridge is { } failedBridge && host.HasRunningEditor)
            {
                try { await failedBridge.SendAsync("exit-cancel"); }
                catch (Exception cancelError) { CrashLog.Write("Studio exit recovery", cancelError); }
                host.CancelOwnedShutdown();
                _studioTimer.Start();
            }
            SoftwareUpdateService.CancelRestartRequest();
            CrashLog.Write("Studio shutdown", ex);
            SetStudioStatusMessage("关闭前保存绘图工程失败，YeGuo 已取消退出：" + ex.Message, 15000);
            try { await ShowStudioExitSaveFailureAsync(); }
            finally { _studioExitCleanupRunning = false; }
            return;
        }
        _studioExitCleanupRunning = false;
        Close();
    }
    private long _studioRevision;
    private string _studioPart = "clot";
    private int _studioSex = 2;
    private Garment? _studioDraft;
    private OutfitState? _studioBaseState, _studioPreviewState;
    private Dictionary<string, Garment>? _studioPreviewEquipped;
    private bool HasStudioActorPose => HasStudioDraft && File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_studioDraft!.Path)!, "actor-pose.json"));
    private bool HasStudioDraft => _studioUiState.StudioMode && _studioDraft != null;
    private OutfitState StudioRenderState
    {
        get {
            if (!HasStudioDraft) return _history.Current;
            if (!ReferenceEquals(_studioBaseState, _history.Current) || _studioPreviewState == null) {
                _studioBaseState = _history.Current;
                var state = _history.Current.Clone();
                int slot = Array.IndexOf(WearParts, _studioPart);
                if (_studioPart == "cset") foreach (int clear in new[] { 2, 3, 4 }) { state.Slots[clear] = 0; state.CostumeSexes[clear] = 0; }
                else if (_studioPart is "clot" or "pant" or "coat") { state.Slots[0] = 0; state.CostumeSexes[0] = 0; }
                state.Sex = _studioSex; state.Slots[slot] = int.MaxValue - 1; state.CostumeSexes[slot] = _studioSex;
                _studioPreviewState = state;
                _studioPreviewEquipped = ResolveEquipped(state);
                _studioPreviewEquipped[_studioPart] = _studioDraft!;
            }
            return _studioPreviewState;
        }
    }
    private Dictionary<string, Garment> StudioRenderEquipped { get { _ = StudioRenderState; return HasStudioDraft ? _studioPreviewEquipped! : _equipped; } }
    private bool _studioStarting;
    private bool _studioNativeLoading;
    private string? _studioNativeStartupProject;
    private async Task TryLoadCurrentStudioNativeDocumentAsync()
    {
        if (_studioNativeLoading || _studioNativeDocument != null || !IsYeGuoNativeCanvasMode ||
            _studioExitCleanupRunning || _studioDocumentClosing ||
            _studioBridge is not { } bridge || _studioNativeStartupProject is not { } project) return;
        _studioNativeLoading = true;
        try { await LoadYeGuoNativeDocumentAsync(bridge, project); }
        finally { _studioNativeLoading = false; }
    }
    private async Task StartStudioSessionAsync(string executable, string project, bool referenceOnly = false, string? referencePart = null, int referenceSex = 0)
    {
        if (_studioStarting || _studioExitCleanupRunning || _studioDocumentClosing || _studioExchangeBusy) return;
        _studioStarting = true;
        try { await StartStudioSessionCoreAsync(executable, project, referenceOnly, referencePart, referenceSex); }
        finally { _studioStarting = false; }
    }

    private async Task StartStudioSessionCoreAsync(string executable, string project, bool referenceOnly, string? referencePart, int referenceSex)
	{
		if (_studioHost?.HasRunningEditor ?? false)
		{
			LibreSpriteStatus.Text = "请先保存并结束当前工程，再打开另一份模板。";
			return;
		}
        if (!referenceOnly && File.Exists(System.IO.Path.ChangeExtension(project, ".yeguo.json"))) {
            using var mapping = JsonDocument.Parse(File.ReadAllText(System.IO.Path.ChangeExtension(project, ".yeguo.json")));
            if (mapping.RootElement.TryGetProperty("poseFrames", out _) && !mapping.RootElement.TryGetProperty("actorPoseReferenceVersion", out _)) {
                string previousProject = project;
                var upgraded = await Task.Run(() => StudioAssetImporter.Prepare(previousProject, WorkshopDirectory));
                project = upgraded.Path;
            }
        }
        DiyStudioInline_Click(null, new RoutedEventArgs());
        _studioReferenceSession = referenceOnly;
        if (referenceOnly)
        {
            _studioPart = referencePart ?? string.Empty;
            _studioSex = referenceSex is 1 or 2 ? referenceSex : (RenderState.Sex == 1 ? 1 : 2);
        }
        else
        {
            using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(System.IO.Path.ChangeExtension(project, ".yeguo.json")));
            JsonElement rootElement = meta.RootElement;
            _studioPart = rootElement.GetProperty("part").GetString() ?? string.Empty;
            _studioSex = ((rootElement.GetProperty("sex").GetString() == "m") ? 1 : 2);
        }
        if (!DiyGarmentLibrary.Parts.Contains(_studioPart))
        {
            throw new InvalidDataException("模板部位无效。");
        }
        if (!referenceOnly && TryStartYeGuoNativeSidecarSession(project)) return;
		SetStudioStatusMessage("正在准备内置绘图内核，请稍候…", 30000);
		string text = await Task.Run(() => LibreSpriteRuntime.Prepare(executable, WorkshopDirectory, project, referenceOnly));
		ResetStudioInterface();
		_studioBridge = new LibreSpriteBridge(text, project, !referenceOnly);
        if (!referenceOnly)
        {
            _lastTemplate = project;
            Directory.CreateDirectory(WorkshopDirectory);
            AtomicTextFile.Write(System.IO.Path.Combine(WorkshopDirectory, "last-project.txt"), PortableData.StoreProjectPath(project));
            UpdateStudioResumeButton();
        }
		ExternalEditorPart.SelectedIndex = Array.IndexOf(DiyGarmentLibrary.Parts, _studioPart);
		ExternalEditorSex.SelectedIndex = _studioSex;
		ComboBox externalEditorPart = ExternalEditorPart;
		bool isEnabled = (ExternalEditorSex.IsEnabled = false);
		externalEditorPart.IsEnabled = isEnabled;
		_studioHost = new LibreSpriteNativeHost
		{
			Detaching = _studioBridge.RequestStandalone
		};
		StudioWelcome.IsVisible = false;
		StudioToolOptionsBar.IsVisible = true;
		StudioFocusButton.IsEnabled = true;
        SelectStudioInspector(_studioUiState.InspectorTab);
		Grid studioCanvasWorkspace = StudioCanvasWorkspace;
		isEnabled = (StudioEditorSlot.IsVisible = true);
		studioCanvasWorkspace.IsVisible = isEnabled;
        _studioHost.CanFocusEditor = () => !_studioExitCleanupRunning && !IsStudioInteractionPopupOpen() && !_studioFilePickerOpen && !_studioAlertOpen && !_studioOptionsOpen;
		StudioEditorSlot.Content = _studioHost;
		var sessionHost = _studioHost;
        var resizeBridge = _studioBridge;
        _studioHost.FilesDropped += paths => { if (ReferenceEquals(_studioHost, sessionHost)) _ = ImportDroppedStudioFilesAsync(paths); };
        _studioHost.EditorResized += () => QueueStudioResizeRecenter(sessionHost, resizeBridge);
        _studioHost.AdvancedModeShortcutRequested += () =>
        {
            if (ReferenceEquals(_studioHost, sessionHost))
                StudioFocus_Click(null, new RoutedEventArgs());
        };
		_studioHost.EditorExited += () =>
		{
            if (!ReferenceEquals(_studioHost, sessionHost)) return;
			_studioTimer.Stop();
            if (!_studioExitCleanupRunning) ResetStudioSession();
		};
		_studioRevision = 0L;
		_studioDraft = null;
		LibreSpriteStatus.Text = "正在加载源码集成绘图内核…";
		try { await _studioHost.StartAsync(text, project, _studioBridge.DirectoryPath); }
        catch
        {
            // A failed startup without a running engine must return to the welcome page.
            if (ReferenceEquals(_studioHost, sessionHost) && !sessionHost.HasRunningEditor) ResetStudioSession();
            throw;
        }
        bool nativeCanvasOnly = IsYeGuoNativeCanvasMode;
        _studioNativeStartupProject = nativeCanvasOnly ? project : null;
        StudioNativeCanvas.IsVisible = nativeCanvasOnly;
		StudioNativeCanvas.IsHitTestVisible = nativeCanvasOnly;
		StudioEditorSlot.IsVisible = !nativeCanvasOnly;
        if (nativeCanvasOnly)
        {
            StudioEditorSlot.IsVisible = false;
            LibreSpriteStatus.Text = "YeGuo 原生画布迁移模式";
        }
        if (referenceOnly) await _studioBridge.SendAsync("live", "0");
		if (!_studioTimerConnected)
		{
			_studioTimer.Tick += async (object? _, EventArgs _) =>
			{
                try
                {
                    await PollStudioAsync();
                    await TryLoadCurrentStudioNativeDocumentAsync();
                }
                catch (Exception ex) { CrashLog.Write("Studio timer", ex); }
			};
			_studioTimerConnected = true;
		}
		_studioTimer.Start();
        // Embedded editor is ready; avoid an unconditional 400ms wait.
		await PollStudioAsync(duringImport: _studioImportingAsset);
        await TryLoadCurrentStudioNativeDocumentAsync();
		LibreSpriteStatus.Text = referenceOnly ? "参考素材已在工作台内打开" : "自动预览已开启";
        if (_studioUiState.StudioMode && !IsStudioInteractionPopupOpen())
        {
            if (nativeCanvasOnly) StudioNativeCanvas.Focus();
            else _studioHost?.FocusEditor();
        }
	}

	private void ResetStudioSession()
	{
        var completedBridge = _studioBridge;
        var completedHost = _studioHost;
        if (completedHost?.CanDeleteSessionDirectory != false)
            ResourcePaths.TryDeleteEmbeddedSession(completedBridge?.DirectoryPath);
		++_studioResizeSerial;
        ClearStudioLivePreview();
        ClearYeGuoNativeDocument();
        _studioStatusHoldUntilUtc = DateTime.MinValue;
		ResetStudioInterface();
        _pyxelCancel?.Cancel();
        _pyxelWindow?.Close();
        _pyxelTarget = null;
        _pyxelBridge = null;
		_studioBridge = null;
        _studioHost = null;
        _studioNativeStartupProject = null;
		_studioReferenceSession = false;
		_studioDraft = null;
		_studioPreviewState = null;
		StudioEditorSlot.Content = null;
		Grid studioCanvasWorkspace = StudioCanvasWorkspace;
		bool isVisible = (StudioEditorSlot.IsVisible = false);
		studioCanvasWorkspace.IsVisible = isVisible;
		StudioWelcome.IsVisible = true;
        LibreSpriteStatus.Text = "新建空白画布、打开工程，或从素材菜单开始。";
        TrackStudioProject(null);
        UpdateStudioResumeButton();
        BuildStudioMenu(default);
        UpdateStudioDocumentCommandVisibility(_studioUiState.StudioMode);
		StudioToolOptionsBar.IsVisible = false;
		ComboBox externalEditorPart = ExternalEditorPart;
		isVisible = (ExternalEditorSex.IsEnabled = true);
		externalEditorPart.IsEnabled = isVisible;
		StudioSaveState.Text = "未保存";
		StudioSaveStateBadge.IsVisible = false;
		StudioSaveStateBadge.Background = Brush("#FFF4E5");
		StudioSaveState.Foreground = Brush("#9A6700");
		StudioSaveButton.IsEnabled = false;
		StudioSaveButton.Background = Brush("#FFFFFF");
		StudioSaveButton.Foreground = Brush("#303642");
		StudioFocusButton.IsEnabled = false;
		StudioFocusButton.Background = Brush("#FFFFFF");
		StudioFocusButton.Foreground = Brush("#303642");
		Button studioUndoButton = StudioUndoButton;
		isVisible = (StudioRedoButton.IsEnabled = false);
		studioUndoButton.IsEnabled = isVisible;
		StudioActiveLayer.Text = "尚未打开工程";
		RefreshStudioPreview();
	}

	private void RefreshStudioPreview()
	{
		_studioBaseState = null;
		_studioPreviewState = null;
		Button saveCurrentWardrobeButton = SaveCurrentWardrobeButton;
		bool isEnabled = (BlueprintCopyButton.IsEnabled = !HasStudioDraft);
		saveCurrentWardrobeButton.IsEnabled = isEnabled;
		UpdateActor();
	}

	private async Task PollStudioAsync(bool duringImport = false)
	{
        // A native command may be waiting for a modal file selection while the
        // expensive preview synchronization is busy. Always service that request.
        if (_studioBridge is { } dialogBridge) CheckStudioFilePickerRequest(dialogBridge);
		if ((_studioImportingAsset && !duringImport) || _studioPolling || _studioRigGenerating || _studioBridge == null || _studioBindingBusy || _studioDocumentClosing || _studioExitCleanupRunning)
		{
			return;
		}
		_studioPolling = true;
		LibreSpriteBridge bridge = _studioBridge;
		try
		{
			// Refresh inspectors before awaiting template rebinding or preview export.
			SyncStudioInterface(bridge);
            // Native dialog requests still run when hidden, but no canvas/preview work is needed.
            if (!_studioUiState.StudioMode || !ReferenceEquals(_studioBridge, bridge)) return;
			await EnsureStudioTemplateBindingAsync(bridge);
            if (!_studioUiState.StudioMode || !ReferenceEquals(_studioBridge, bridge)) return;
			SyncStudioInterface(bridge);
            // Open the document first; preview export resumes on the next timer tick.
            if (_studioImportingAsset) return;
            SyncStudioLivePreview(bridge);
			LibreSpriteBridge.State? state = bridge.Read();
			if (state == null)
			{
				return;
			}
			StudioSaveState.Text = "未保存";
			// The document tab already displays a dirty dot; no duplicate badge in the header.
        StudioSaveStateBadge.IsVisible = false;
			StudioSaveStateBadge.Background = Brush("#FFF4E5");
			StudioSaveState.Foreground = Brush("#9A6700");
			bool dirty = state.Dirty || (IsYeGuoNativeCanvasMode && _studioNativeDocument?.Dirty == true);
			StudioSaveButton.IsEnabled = dirty;
			StudioSaveButton.Background = Brush(dirty ? "#252A34" : "#FFFFFF");
			StudioSaveButton.Foreground = Brush(dirty ? "#FFFFFF" : "#303642");
			StudioActiveLayer.Text = state.Layer.Replace("绘制_", "").Replace("_", " · ");
			if (state.Error.Length > 0)
			{
				if (DateTime.UtcNow >= _studioStatusHoldUntilUtc) LibreSpriteStatus.Text = "绘图提示：" + state.Error;
			}
			else
			{
				if (!_studioSessionProject || state.Revision <= _studioRevision)
				{
					return;
				}
				long revision = state.Revision;
                string previewProject = _lastTemplate!, previewPart = _studioPart;
                int previewSex = _studioSex;
                using var previewContext = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json")));
                long previewDocument = previewContext.RootElement.GetProperty("documentId").GetInt64();
                if (!previewContext.RootElement.GetProperty("sessionProject").GetBoolean()) return;
                string snapshot = System.IO.Path.Combine(bridge.DirectoryPath, "snapshot-" + revision);
                if (File.Exists(System.IO.Path.Combine(snapshot, "document.txt")) &&
                    long.Parse(File.ReadAllText(System.IO.Path.Combine(snapshot, "document.txt"))) != previewDocument) return;
                bool PreviewContextMatches() {
                    if (_studioImportingAsset || !_studioUiState.StudioMode || _studioBridge != bridge || _lastTemplate != previewProject) return false;
                    using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json")));
                    return current.RootElement.GetProperty("documentId").GetInt64() == previewDocument && current.RootElement.GetProperty("sessionProject").GetBoolean();
                }

				string folder = System.IO.Path.Combine(bridge.DirectoryPath, "preview-" + revision);
				await Task.Run(() =>
				{
					Directory.CreateDirectory(folder);
					string text = System.IO.Path.Combine(folder, "atlas.png");
					PicaLayerExporter.Export(System.IO.Path.ChangeExtension(previewProject, ".yeguo.json"), text, snapshot, previewPose: true);
					PackageProcessResult packageProcessResult = CostumePackageProcessor.ProcessLooseImage(text, "studio-draft", previewPart, folder);
					if (!packageProcessResult.Success)
					{
						throw new InvalidDataException(packageProcessResult.Message);
					}
                    PicaLayerExporter.RestoreOriginalSmallDirections(System.IO.Path.ChangeExtension(previewProject, ".yeguo.json"), folder);
                    int poseFrame = int.Parse(File.ReadAllText(System.IO.Path.Combine(snapshot, "frame.txt")), System.Globalization.CultureInfo.InvariantCulture);
                    StudioActorPose.WritePreview(System.IO.Path.ChangeExtension(previewProject, ".yeguo.json"), poseFrame, folder);
				});
				if (!PreviewContextMatches())
				{
					return;
				}
				if (_studioDraft != null)
				{
					string previousFolder = System.IO.Path.GetDirectoryName(_studioDraft.Path) + System.IO.Path.DirectorySeparatorChar;
					string[] array = _renderBitmapCache.Keys.Where((string x) => x.StartsWith(previousFolder, StringComparison.OrdinalIgnoreCase)).ToArray();
					foreach (string key in array)
					{
						_renderBitmapCache[key].Dispose();
						_renderBitmapCache.Remove(key);
					}
				}
				_studioRevision = revision;
				_studioDraft = new Garment(-1, 2147483646, previewSex, previewPart, "未入库草稿", System.IO.Path.Combine(folder, "catalog.png"));
				RefreshStudioPreview();
				await Task.Run(() =>
				{
					bridge.Prune(revision - 2);
				});
				if (PreviewContextMatches())
				{
					StudioCoverage.Text = DiyAtlasDraft.Inspect(System.IO.Path.Combine(folder, "atlas.png"), _studioPart).Summary;
					if (DateTime.UtcNow >= _studioStatusHoldUntilUtc) LibreSpriteStatus.Text = (state.Dirty ? "工程有未保存修改 · " : "工程已保存 · ") + "右侧为实时草稿，尚未加入素材库。";
				}
			}
		}
		catch (Exception ex)
		{
            ReportStudioSyncError(bridge, "轮询", ex);
			SetStudioStatusMessage("实时预览暂不可用：" + ex.Message);
		}
		finally
		{
			_studioPolling = false;
		}
	}

    private async Task<bool> StudioCommandAsync(string command, string arg = "")
    {
        if (_studioExitCleanupRunning) return false;
        if (TryRunYeGuoNativeDocumentCommand(command, arg)) return true;
        var bridge = _studioBridge;
        if (bridge == null) { SetStudioStatusMessage("请先新建模板或导入工程。"); return false; }
        try
        {
            if (command is "zoom" or "view") _studioViewChangeSerial++;
            if (command == "zoom" && arg == "fit") await FitStudioViewportAsync(bridge);
            else await bridge.SendAsync(command, arg);
            // Show the selected tool and its ContextBar immediately after native ack,
            // rather than waiting for the next 350ms timer tick.
            if (command == "tool" && ReferenceEquals(_studioBridge, bridge)) SyncStudioToolContext(bridge);
            if (command == "document") await PollStudioAsync();
            if (command == "frame") await FocusStudioPoseFrameAsync(bridge);
            if (command == "save") LibreSpriteStatus.Text = "工程已保存。入库时请点击「保存并加入自制服装」。";
            if (_studioUiState.StudioMode && !IsStudioInteractionPopupOpen() && command is ("view" or "zoom" or "undo" or "redo" or "transform-commit" or "transform-cancel"))
            {
                if (IsYeGuoNativeCanvasMode) StudioNativeCanvas.Focus();
                else _studioHost?.FocusEditor();
            }
            else if (command == "menu" && !CheckStudioDialogRequest(bridge) && _studioUiState.StudioMode && !IsStudioInteractionPopupOpen())
                _studioHost?.FocusEditor();
            return true;
        }
        catch (Exception ex) { SetStudioStatusMessage("操作未完成：" + ex.Message); return false; }
    }

    private async Task FocusStudioPoseFrameAsync(LibreSpriteBridge bridge)
    {
        using var state = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json")));
        var ui = state.RootElement; string project = ui.GetProperty("project").GetString() ?? "";
        string manifest = System.IO.Path.ChangeExtension(project, ".yeguo.json");
        if (!ui.GetProperty("sessionProject").GetBoolean() || !File.Exists(manifest)) return;
        using var meta = JsonDocument.Parse(File.ReadAllText(manifest));
        if (!meta.RootElement.TryGetProperty("poseFrames", out var poses)) return;
        int frame = ui.GetProperty("frame").GetInt32() - 1;
        var pose = poses.EnumerateArray().FirstOrDefault(x => x.GetProperty("frame").GetInt32() == frame);
        if (pose.ValueKind != JsonValueKind.Object) return;
        string label = pose.GetProperty("label").GetString()!;
        bool back = ui.GetProperty("layers").EnumerateArray().Any(x => x.GetProperty("active").GetBoolean() && (x.GetProperty("name").GetString() ?? "").Contains("背面"));
        int[] rows = label.Contains("手臂") ? new[] { 120, 180, 540, 600 } : new[] { 300, 720 };
        string side = back ? "背面" : "正面";
        var region = pose.GetProperty("regions").EnumerateArray().FirstOrDefault(x =>
            (x.GetProperty("name").GetString() ?? "").Contains(side) && rows.Contains(x.GetProperty("target")[1].GetInt32()));
        if (region.ValueKind != JsonValueKind.Object) return;
        string name = region.GetProperty("name").GetString()!;
        var layer = ui.GetProperty("layers").EnumerateArray().FirstOrDefault(x => x.GetProperty("name").GetString() == name);
        if (layer.ValueKind != JsonValueKind.Object) return;
        await bridge.SendAsync("view", back ? "back" : "front");
        if (_studioBridge != bridge) return;
        await bridge.SendAsync("layer-index", layer.GetProperty("index").GetInt32().ToString());
        SetStudioStatusMessage(label + " · 已定位小人物" + side + "绘制层；100ms为浏览速度，动作组并非同一段连续动画。", 10000);
    }

	private async void StudioView_Click(object? sender, RoutedEventArgs e)
	{
		string view = (sender as Button)?.Tag?.ToString() ?? "large";
		await StudioCommandAsync("view", view);
		if (_studioBridge == null || string.IsNullOrEmpty(_studioInterfaceText))
		{
			return;
		}
		try
		{
			using JsonDocument ui = JsonDocument.Parse(_studioInterfaceText);
			string region;
			if (view == "front")
			{
				region = "小人正面";
			}
			else
			{
				region = ((view == "back") ? "小人背面" : "大人物");
			}
			JsonElement layer = (from x in ui.RootElement.GetProperty("layers").EnumerateArray()
                            let name = x.GetProperty("name").GetString() ?? string.Empty
				where x.GetProperty("binding").GetInt32() >= 0 && name.Contains(region, StringComparison.Ordinal) && !name.Contains("下摆", StringComparison.Ordinal)
				select x).FirstOrDefault();
			if (layer.ValueKind == JsonValueKind.Object)
			{
				await StudioCommandAsync("layer-index", layer.GetProperty("index").GetInt32().ToString());
				LibreSpriteStatus.Text = "已定位并选中「" + layer.GetProperty("name").GetString() + "」。";
			}
			else
			{
				LibreSpriteStatus.Text = "画布已定位，请在图层面板选择对应的绘制层。";
			}
		}
		catch (Exception ex)
		{
			SetStudioStatusMessage("画布已定位，图层未切换：" + ex.Message);
		}
	}

	private async void StudioAction_Click(object? sender, RoutedEventArgs e)
    {
        string command=(sender as Button)?.Tag?.ToString() ?? "save";
        if (RunYeGuoNativeHistory(command)) return;
        if (command=="save" && IsYeGuoNativeCanvasMode && _studioNativeDocument != null)
        {
            bool nativeSaved=SaveYeGuoNativeDocument();
            if (_studioBridge?.Read()?.Dirty == true)
                await StudioCommandAsync("save");
            if (nativeSaved) return;
        }
        await StudioCommandAsync(command);
    }

	private void StudioFocus_Click(object? sender, RoutedEventArgs e)
	{
		_studioUiState.StudioFocus = !_studioUiState.StudioFocus;
		ApplyStudioPanelLayout(true);
		InspectorPanel.IsVisible = !_studioUiState.StudioFocus && (!IsStudioPreviewFloating || StudioInspectorAuxiliaryOpen);
		StudioFocusButton.Content = (_studioUiState.StudioFocus ? "显示试穿" : "专注绘画");
		StudioFocusButton.Background = Brush(_studioUiState.StudioFocus ? "#252A34" : "#FFFFFF");
		StudioFocusButton.Foreground = Brush(_studioUiState.StudioFocus ? "#FFFFFF" : "#303642");
	}

    private async void StudioEnd_Click(object? sender, RoutedEventArgs e)
    {
        await CloseStudioDocumentAsync(all: true);
    }

	private string? LastStudioProject()
	{
		try
		{
			string text = File.ReadAllText(System.IO.Path.Combine(WorkshopDirectory, "last-project.txt")).Trim();
			text = PortableData.ResolveProjectPath(text);
            return File.Exists(text) && IsStudioProjectFile(text) ? text : null;
		}
		catch (IOException)
		{
			return null;
		}
		catch (UnauthorizedAccessException)
		{
			return null;
		}
	}

    private void UpdateStudioResumeButton()
    {
        var resume = ReadStudioResumeWorkspace();
        string? path = resume.ActiveProject;
        StudioResumeButton.IsVisible = resume.Projects.Length > 0;
        StudioResumeButton.Content = resume.Projects.Length > 1
            ? $"继续上次绘制 · {resume.Projects.Length} 个工程"
            : path == null ? "继续上次绘制" : "继续上次绘制 · " + StudioTabDisplayName(Path.GetFileName(path));
        ToolTip.SetTip(StudioResumeButton, path ?? "上次工程不存在");
        StudioRecentProjectLocation.Text = path == null ? "" : StudioTabDisplayName(Path.GetFileName(path));
        StudioRecentProjectLocation.IsVisible = StudioRecentLocateButton.IsVisible = path != null;
        ToolTip.SetTip(StudioRecentProjectLocation, path);
    }

    private async void StudioResume_Click(object? sender, RoutedEventArgs e) => await RestoreStudioWorkspaceAsync();

	private async void StudioImport_Click(object? sender, RoutedEventArgs e) => await PickStudioProjectFileAsync();
    private async void ImportStudioAssetFile_Click(object? sender, RoutedEventArgs e) => await PickStudioAssetAsync();
}
