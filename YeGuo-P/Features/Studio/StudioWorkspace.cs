using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;


namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private readonly StudioUiState _studioUiState = new();
    private readonly List<string> _studioRecentColorValues = new();
    private string _studioLastColor = "";
    private bool _studioUiSync, _studioSessionProject = true, _studioReferenceSession;
    private string _studioMenuSignature = "";
    private string _studioInterfaceText = "", _studioLayerSignature = "", _studioPaletteSignature = "";
    private readonly Dictionary<int, List<MenuItem>> _studioMenuCommands = new();
    private readonly Dictionary<string, string> _studioSyncErrors = new();
    private string? _studioIdentityManifest;
    private long _studioIdentityLength, _studioIdentityWriteTicks;
    private (string Part, int Sex)? _studioIdentity;
    // Manifest sidecars may embed many full animation atlases. Do not read and
    // parse all of them on every tool, timeline or palette state notification.
    private (string Part, int Sex)? ReadStudioIdentity(string manifest)
    {
        try {
            if (string.IsNullOrEmpty(manifest)) return null;
            var info = new FileInfo(manifest);
            if (!info.Exists) return null;
            long length = info.Length, ticks = info.LastWriteTimeUtc.Ticks;
            if (_studioIdentityManifest == manifest && _studioIdentityLength == length && _studioIdentityWriteTicks == ticks)
                return _studioIdentity;
            using var metadata = JsonDocument.Parse(File.ReadAllText(manifest));
            var meta = metadata.RootElement;
            string? part = meta.TryGetProperty("part", out var p) ? p.GetString() : null;
            string? sex = meta.TryGetProperty("sex", out var g) ? g.GetString() : null;
            _studioIdentity = part != null && DiyGarmentLibrary.Parts.Contains(part) && sex is "m" or "f"
                ? (part, sex == "m" ? 1 : 2) : null;
            _studioIdentityManifest = manifest;
            _studioIdentityLength = length; _studioIdentityWriteTicks = ticks;
            return _studioIdentity;
        } catch (JsonException) { return null; }
          catch (IOException) { return null; }
          catch (UnauthorizedAccessException) { return null; }
    }


    private void ReportStudioSyncError(LibreSpriteBridge bridge, string section, Exception error)
    {
        string detail = error.ToString();
        if (_studioSyncErrors.TryGetValue(section, out var previous) && previous == detail) return;
        _studioSyncErrors[section] = detail;
        // Session folders are removed after normal close; retain diagnostics in the
        // bounded per-installation error log instead.
        CrashLog.Write("Studio sync/" + section, error);
    }

    private bool TrySyncStudioSection(LibreSpriteBridge bridge, string section, Action update)
    {
        try
        {
            update();
            _studioSyncErrors.Remove(section);
            return true;
        }
        catch (Exception error)
        {
            ReportStudioSyncError(bridge, section, error);
            return false;
        }
    }
    private readonly Dictionary<string, Button> _studioToolButtons = new();
    private readonly HashSet<Button> _studioGroupedToolButtons = new();
    private MenuItem? _studioGenerateActionsMenuItem, _studioPublishMenuItem;
        private async void StudioInspectorTab_Click(object? sender, RoutedEventArgs e)
    {
        string tab = (sender as Button)?.Tag?.ToString() ?? "native-preview";
        if (tab != "native-preview" && _studioUiState.PreviewPlaying && _studioBridge != null)
        {
            try { await _studioBridge.SendAsync("preview-play", "0"); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException) { }
        }
        SelectStudioInspector(tab);
    }
    private void SelectStudioInspector(string tab)
    {
        _studioUiState.InspectorTab = tab;
        if (tab is "native-preview" or "preview") _studioUiState.FloatingPreviewMode = tab;
        bool nativePreview = tab == "native-preview";
        bool tryOnPreview = tab == "preview";
        bool auxiliary = tab is "layers" or "colors" or "properties";

        // Auxiliary inspectors are explicit requests to leave focus mode. Keeping
        // _studioUiState.StudioFocus=true makes ApplyStudioPanelLayout() force the whole panel
        // to zero width, so menu/top-bar inspector actions would appear inert.
        if (_studioUiState.StudioMode && auxiliary && _studioUiState.StudioFocus)
            StudioFocus_Click(null, new RoutedEventArgs());

        _studioUiState.InspectorTab = tab;
        _studioUiState.PreviewFloating = IsStudioPreviewFloating;
        _studioUiState.BridgeAvailable = _studioBridge != null;
        ApplyStudioInspectorState();
        // Populate property controls when their page is actually opened, not while hidden.
        if (tab == "properties" && _studioBridge is { } propertiesBridge) SyncStudioToolContext(propertiesBridge);

        // Inspector navigation must also reopen the outer panel. Previously this
        // happened only in floating-preview mode, so Layers/Colors/Properties
        // could change internally while the whole inspector stayed collapsed.
        if (_studioUiState.StudioMode)
        {
            ApplyStudioPanelLayout(true);
            InspectorPanel.IsVisible = !_studioUiState.StudioFocus && (!IsStudioPreviewFloating || StudioInspectorAuxiliaryOpen);
        }
        UpdateStudioFloatingPreviewControls();

    }
    private void ApplyStudioInspectorState()
    {
        StudioUiState state = _studioUiState;
        InspectorMainScroll.IsVisible = state.ShowInspectorMainScroll && !state.PreviewFloating;
        StudioNativePreviewView.IsVisible = state.ShowNativePreview;
        StudioTryOnPreviewGrid.IsVisible = state.ShowTryOnPreview;
        StudioLayerScroll.IsVisible = state.InspectorTab == "layers";
        StudioColorScroll.IsVisible = state.InspectorTab == "colors";
        StudioPropertiesScroll.IsVisible = state.InspectorTab == "properties";
        StudioAuxiliaryBack.IsVisible = state.StudioMode && state.IsAuxiliaryInspector;
        StudioInspectorTabs.IsVisible = state.StudioMode && !state.PreviewFloating;
        StudioQuickColorShell.IsVisible = state.ShowQuickColor;
        foreach (var (button, key) in new[] { (StudioPreviewTab, "native-preview"), (StudioTryOnTab, "preview") })
        {
            button.Background = Brush(state.InspectorTab == key ? "#252A34" : "#FFFFFF");
            button.Foreground = Brush(state.InspectorTab == key ? "#FFFFFF" : "#303642");
        }
    }

    private long _studioToolSelectionSerial;
    private bool _studioToolSelectionPending;
    private async System.Threading.Tasks.Task SelectStudioToolAsync(string active)
    {
        var bridge = _studioBridge;
        if (bridge == null) return;
        long serial = ++_studioToolSelectionSerial;
        _studioToolSelectionPending = true;
        PaintStudioToolSelection(active);
        try { await StudioCommandAsync("tool", active); }
        finally
        {
            if (serial == _studioToolSelectionSerial)
            {
                _studioToolSelectionPending = false;
                if (ReferenceEquals(_studioBridge, bridge)) SyncStudioToolContext(bridge);
            }
        }
    }

    private void PaintStudioToolSelection(string active)
    {
        _studioUiState.ActiveToolId = active;
        _studioUiState.ActiveToolName = StudioToolLabel(active);
        StudioNativeCanvas.SetActiveTool(active);

        _studioToolButtons.TryGetValue(active, out Button? selectedButton);
        foreach (Button button in _studioToolButtons.Values.Distinct())
        {
            bool selected = ReferenceEquals(button, selectedButton);
            if (button.Classes.Contains("tool-selected") != selected)
            {
                if (selected) button.Classes.Add("tool-selected"); else button.Classes.Remove("tool-selected");
                button.Background = Brush(selected ? "#DCEAFF" : "#F7F8FA");
                button.BorderBrush = Brush(selected ? "#4384E6" : "#F7F8FA");
                button.BorderThickness = new Thickness(1);
            }
        }
        if (selectedButton != null && selectedButton.Tag?.ToString() != active)
        {
            selectedButton.Content = StudioToolGlyph(active, _studioGroupedToolButtons.Contains(selectedButton));
            selectedButton.Tag = active;
            ToolTip.SetTip(selectedButton, StudioToolLabel(active) + (_studioGroupedToolButtons.Contains(selectedButton) ? " · 右键展开同组工具" : ""));
            AutomationProperties.SetName(selectedButton, StudioToolLabel(active));
        }
        StudioToolName.Text = _studioUiState.ActiveToolName;
    }

    private void SyncStudioActiveToolContext(JsonElement rootElement, bool syncInspector)
    {
        if (_studioToolSelectionPending) return;
        string active = rootElement.GetProperty("tool").GetString() ?? "pencil";
        if (_studioToolButtons.Count == 0) BuildStudioTools(rootElement.GetProperty("tools"));
        PaintStudioToolSelection(active);
        ApplyYeGuoNativeToolOwnership(active);
        _studioUiState.BrushSize = rootElement.GetProperty("size").GetInt32();
        _studioUiState.InkOpacityPercent = (int)Math.Round(rootElement.GetProperty("opacity").GetInt32() * 100.0 / 255.0);
        ApplyStudioToolState();
        StudioToolGroupButton.IsVisible = false;
        StudioToolGroupButton.Tag = active;
        SyncStudioDrawingOptions(rootElement, active);
        // The right pane is usually the live preview; rebuilding hidden property controls on every tool change adds avoidable UI work.
        if (syncInspector && StudioPropertiesScroll.IsVisible) SyncStudioProperties(rootElement, active);
    }

    private void ApplyStudioDocumentState()
    {
        StudioUiState state = _studioUiState;
        StudioTimelineShell.IsVisible = state.TimelineVisible;
        StudioTimelineControls.IsVisible = state.TimelineVisible;
        StudioTimelineControls.IsEnabled = state.TimelineEnabled;
        StudioQuickColorShell.IsVisible = state.ShowQuickColor;
        StudioFrame.Maximum = state.FrameCount;
        StudioFrame.Value = state.Frame;

        ApplyStudioForegroundState();
        StudioBackgroundSample.Background = Brush(state.BackgroundHex);
        if (!StudioBackgroundHex.IsKeyboardFocusWithin)
            StudioBackgroundHex.Text = state.BackgroundHex.ToUpperInvariant();
    }

    private void ApplyStudioForegroundState()
    {
        StudioUiState state = _studioUiState;
        Color color = Color.Parse(state.ForegroundHex);
        if (StudioColorCode.Text == state.ForegroundHex.ToUpperInvariant() && _studioLastColor == state.ForegroundHex) return;
        StudioSpectrum.SelectedColor = color;
        RememberStudioColor(state.ForegroundHex);
        IBrush foreground = new SolidColorBrush(color);
        StudioToolbarColor.Background = foreground;
        StudioColorSample.Background = foreground;
        StudioColorCode.Text = state.ForegroundHex.ToUpperInvariant();
        StudioRed.Value = color.R;
        StudioGreen.Value = color.G;
        StudioBlue.Value = color.B;

    }

    private void ApplyStudioToolState()
    {
        StudioToolName.Text = _studioUiState.ActiveToolName;
        StudioBrushSize.Value = _studioUiState.BrushSize;
        StudioInkOpacity.Value = _studioUiState.InkOpacityPercent;
    }

    private bool IsStudioInteractionPopupOpen()
    {
        // TopLevel tracks native and overlay popups, including the root of a
        // submenu chain. Ignore tooltips, which must not pause editor polling.
        return OpenedPopups.Any(popup => popup.IsOpen && popup.Child is not ToolTip) ||
            StudioMainMenu.Items.OfType<MenuItem>().Any(item => item.IsSubMenuOpen);
    }

    private void SyncStudioToolContext(LibreSpriteBridge bridge)
    {
        if (IsStudioInteractionPopupOpen()) return;
        try
        {
            string text = LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json"));
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement root = document.RootElement;
            if (root.GetProperty("documents").GetArrayLength() == 0) return;
            bool previousSync = _studioUiSync;
            _studioUiSync = true;
            try
            {
                SyncStudioActiveToolContext(root, syncInspector: true);
                // A tool-only refresh has not consumed document/timeline state.
                // Only a complete SyncStudioInterface pass may acknowledge the snapshot.
            }
            finally { _studioUiSync = previousSync; }
        }
        catch (IOException) { }
        catch (JsonException) { }
    }

private void SyncStudioInterface(LibreSpriteBridge bridge)
	{
        if (!ReferenceEquals(_studioBridge, bridge)) return;
		CheckStudioNewDocumentRequest(bridge);
        CheckStudioAlertRequest(bridge);
        CheckStudioFilePickerRequest(bridge);
        CheckStudioOptionsRequest(bridge);
        CheckStudioProgressRequest(bridge);
        CheckStudioDialogRequest(bridge);
        if (!_studioUiState.StudioMode) return;
        // Preserve live menu anchors only after the document UI has initialized.
        // A startup popup must never block the first document/timeline snapshot.
        if (_studioUiState.TimelineVisible && StudioDocumentTabs.Children.Count > 0 &&
            IsStudioInteractionPopupOpen()) return;
		string text;
		try
		{
			text = LibreSpriteBridge.ReadTextShared(System.IO.Path.Combine(bridge.DirectoryPath, "interface.json"));
		}
		catch (IOException)
		{
			return;
		}
		if (text == _studioInterfaceText)
		{
			return;
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(text);
		JsonElement rootElement = jsonDocument.RootElement;
		_studioUiSync = true;
		try
		{
            if (rootElement.GetProperty("documents").GetArrayLength() == 0)
            {
                // Empty is a valid transition while the owned engine shuts down.
                // Avoid feeding zero-frame arrays to drawing/timeline inspectors.
                _studioSessionProject = false;
                _studioUiState.TimelineVisible = false;
                _studioUiState.TimelineEnabled = false;
                ApplyStudioTimelineState();
                StudioQuickColorShell.IsVisible = false;
                SyncStudioDocuments(rootElement);
                SyncStudioContextInfo(rootElement);
                _studioInterfaceText = text;
                return;
            }
            bool synced = TrySyncStudioSection(bridge, "菜单", () =>
            {
			string text2 = StudioMenuSignature(rootElement.GetProperty("menu")) + string.Join("|", from x in rootElement.GetProperty("contextMenus").EnumerateObject()
				select StudioMenuSignature(x.Value));
			if (text2 != _studioMenuSignature && !StudioMainMenu.Items.OfType<MenuItem>().Any((MenuItem x) => x.IsSubMenuOpen))
			{
				_studioMenuCommands.Clear();
                _studioSelectorMenuItems.Clear();
                _studioRemapMenus.Clear();
				BuildStudioMenu(rootElement.GetProperty("menu"));
				BuildStudioContextMenus(rootElement.GetProperty("contextMenus"));
				_studioMenuSignature = text2;
			}
			UpdateStudioMenu(rootElement.GetProperty("menu"));
			foreach (JsonProperty item in rootElement.GetProperty("contextMenus").EnumerateObject())
			{
				UpdateStudioMenu(item.Value);
			}
            });

            // Core document and frame/layer state must not depend on palette,
            // menu or tool adapters succeeding. Each failed section can retry.
            _studioUiState.BridgeAvailable = _studioBridge != null;
            synced &= TrySyncStudioSection(bridge, "文档", () => SyncStudioDocuments(rootElement));
            synced &= TrySyncStudioSection(bridge, "时间轴", () => SyncStudioTimeline(rootElement));
            synced &= TrySyncStudioSection(bridge, "图层帧表", () => SyncStudioCelMatrix(rootElement));
            synced &= TrySyncStudioSection(bridge, "工具列表", () =>
            {
                if (_studioToolButtons.Count == 0) BuildStudioTools(rootElement.GetProperty("tools"));
            });
			string text3 = rootElement.GetProperty("project").GetString() ?? "";
            var activeDocument = rootElement.GetProperty("documents").EnumerateArray().FirstOrDefault(d => d.GetProperty("id").GetInt32() == rootElement.GetProperty("documentId").GetInt32());
            bool projectDirty = activeDocument.ValueKind == JsonValueKind.Object && activeDocument.GetProperty("dirty").GetBoolean();
            SyncStudioProjectMapping(bridge, rootElement.GetProperty("documentId").GetInt32(), text3, projectDirty);
            TrackStudioProject(text3);
			// Each document owns its own garment identity. Never reuse the previous tab's part/sex.
            var identity = ReadStudioIdentity(System.IO.Path.ChangeExtension(text3, ".yeguo.json") ?? "");
            bool hasGarmentManifest = identity.HasValue;
            if (identity is { } garment) {
                _studioPart = garment.Part;
                _studioSex = garment.Sex;
            }
            bool flag = (_studioSessionProject = !_studioReferenceSession && hasGarmentManifest && rootElement.GetProperty("sessionProject").GetBoolean());
            StudioGenerateActionsButton.IsEnabled = flag && !_studioRigGenerating && _studioPart is "clot" or "pant";
            if (_studioGenerateActionsMenuItem != null) _studioGenerateActionsMenuItem.IsEnabled = StudioGenerateActionsButton.IsEnabled;
            bool animatedTemplate = flag && rootElement.GetProperty("frames").GetInt32() > 1;
            StudioPublishButton.Content = animatedTemplate ? "加入动态自制服装…" : "加入自制服装…";
            StudioPublishButton.IsEnabled = flag;
            if (_studioPublishMenuItem != null)
            {
                _studioPublishMenuItem.Header = StudioPublishButton.Content?.ToString() ?? "加入自制服装";
                _studioPublishMenuItem.IsEnabled = flag;
            }
            // Show only an actionable limitation; normal save/import instructions duplicate the menu.
            StudioPublishHint.IsVisible = animatedTemplate;
            StudioPublishHint.Text = animatedTemplate ? "将逐帧导出并保留动画时长；ASE 工程仍作为可编辑源文件。" : string.Empty;
            ToolTip.SetTip(StudioPublishButton, animatedTemplate ? "保存工程并按当前帧时长加入动态自制服装" : "保存并加入自制服装");

			if (flag && text3 != _lastTemplate && File.Exists(text3))
			{
                // Never transfer a previous tab's metadata into this document.
				_lastTemplate = text3;
			}
			bool codeAnimation = rootElement.GetProperty("layers").EnumerateArray().Any(x => x.TryGetProperty("userDataText", out var data) && (data.GetString() ?? "").StartsWith("yeguo-pyxel/1\n", StringComparison.Ordinal));
			if (!flag)
			{
				if (DateTime.UtcNow >= _studioStatusHoldUntilUtc) LibreSpriteStatus.Text = codeAnimation ? "代码动画可直接绘画、播放和保存 ASE；服装试穿尚未接入。" : _studioReferenceSession ? "素材副本可直接编辑和保存；当前未绑定服装试穿。" : "当前为其他文档，试穿预览暂停。请切回制作工程继续同步。";
			}
            synced &= TrySyncStudioSection(bridge, "调色板资源", () => SyncStudioUserPaletteDirectory(rootElement));
            synced &= TrySyncStudioSection(bridge, "工具选项", () => SyncStudioActiveToolContext(rootElement, syncInspector: true));
            synced &= TrySyncStudioSection(bridge, "调色板", () => SyncStudioPaletteEditor(rootElement));
            QueueStudioInitialView(bridge, rootElement);
			SyncStudioContextInfo(rootElement);
			_studioUiState.FrameCount = Math.Max(1, rootElement.GetProperty("frames").GetInt32());
            _studioUiState.Frame = Math.Max(1, rootElement.GetProperty("frame").GetInt32());
            if (!_studioPaletteSelectionPending) _studioUiState.ForegroundHex = rootElement.GetProperty("color").GetString() ?? "#000000";
            _studioUiState.BackgroundHex = rootElement.GetProperty("backgroundColor").GetString() ?? "#000000";
            ApplyStudioDocumentState();
			JsonElement property = rootElement.GetProperty("layers");
			string rawText = property.GetRawText();
			JsonElement[] array2 = (from x in property.EnumerateArray()
				where x.GetProperty("active").GetBoolean()
				select x).ToArray();
			_studioUiState.HasActiveLayer = array2.Length != 0;
            _studioUiState.ActiveLayerOpacityPercent = array2.Length != 0
                ? (int)Math.Round(array2[0].GetProperty("opacity").GetInt32() * 100.0 / 255.0)
                : 100;
            ApplyStudioLayerSelectionState();
			if (rawText != _studioLayerSignature)
			{
                // Metadata binding reconciliation is needed only after a layer change,
                // never on an unrelated tool/ContextBar update.
                if (flag && _lastTemplate != null)
                {
                    (int, string)[] bindings = (from layer in property.EnumerateArray()
                        where layer.GetProperty("binding").GetInt32() >= 0
                        select (layer.GetProperty("binding").GetInt32(), layer.GetProperty("name").GetString())).ToArray();
                    if (bindings.Length != 0)
                        StudioLayerManifest.Update(System.IO.Path.ChangeExtension(_lastTemplate, ".yeguo.json"), bindings);
                }
                _studioUiState.Layers.Clear();
                foreach (JsonElement layer in property.EnumerateArray())
                {
                    _studioUiState.Layers.Add(new StudioLayerUiItem(
                        layer.GetProperty("index").GetInt32(),
                        layer.GetProperty("name").GetString() ?? "",
                        layer.GetProperty("visible").GetBoolean(),
                        layer.GetProperty("editable").GetBoolean(),
                        layer.GetProperty("active").GetBoolean()));
                }
                BuildStudioLayers(_studioUiState.Layers);
				_studioLayerSignature = rawText;
			}
			JsonElement property2 = rootElement.GetProperty("palette");
			rawText = _studioUiState.PaletteSize + ":" + property2.GetRawText() + ":" + rootElement.GetProperty("paletteAlpha").GetRawText();
			if (rawText != _studioPaletteSignature)
			{
                _studioUiState.PaletteColors.Clear();
                foreach (JsonElement paletteColor in property2.EnumerateArray())
                    _studioUiState.PaletteColors.Add(paletteColor.GetString() ?? "#000000");
                BuildStudioPalette(_studioUiState.PaletteColors);
                ApplyStudioPaletteEditorState();
				_studioPaletteSignature = rawText;
			}
			if (synced) _studioInterfaceText = text;
		}
		finally
		{
			_studioUiSync = false;
		}
	}

	private static string StudioMenuSignature(JsonElement nodes)
	{
		return string.Join("|", from x in nodes.EnumerateArray()
			select (!x.TryGetProperty("separator", out var _)) ? (x.GetProperty("text").GetString() + ":" + x.GetProperty("token").GetInt32() + "[" + StudioMenuSignature(x.GetProperty("children")) + "]") : "-");
	}

	private void BuildStudioMenu(JsonElement nodes)
	{
		StudioMainMenu.Items.Clear();
        bool hasDocument = nodes.ValueKind == JsonValueKind.Array;
        if (hasDocument)
            foreach (JsonElement item in nodes.EnumerateArray())
                StudioMainMenu.Items.Add(StudioMenuNode(item));
        else
        {
            var emptyFile = new MenuItem { Header = "文件" };
            var create = new MenuItem { Header = "新建", InputGesture = new KeyGesture(Key.N, KeyModifiers.Control) };
            create.Click += StudioNewDocument_Click;
            var open = new MenuItem { Header = "打开已有工程（ASE）", InputGesture = new KeyGesture(Key.O, KeyModifiers.Control) };
            open.Click += StudioImport_Click;
            var recent = new MenuItem { Header = "继续上次绘制" };
            recent.Click += StudioResume_Click;
            recent.IsEnabled = ReadStudioResumeWorkspace().Projects.Length > 0;
            emptyFile.Items.Add(create);
            emptyFile.Items.Add(open);
            emptyFile.Items.Add(recent);
            var locate = new MenuItem { Header = "定位上次工程", IsEnabled = recent.IsEnabled };
            locate.Click += StudioLocateProject_Click;
            emptyFile.Items.Add(locate);
            emptyFile.Items.Add(new Separator());
            foreach (string label in new[] { "保存", "另存为", "导出", "关闭" })
                emptyFile.Items.Add(new MenuItem { Header = label, IsEnabled = false });
            StudioMainMenu.Items.Add(emptyFile);
            foreach (string label in new[] { "编辑", "精灵", "图层", "帧", "选择", "视图" })
                StudioMainMenu.Items.Add(new MenuItem { Header = label, IsEnabled = false });
        }
        var fileMenu = StudioMainMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Header?.ToString() == "文件");
        if (fileMenu != null)
        {
            fileMenu.Items.Add(new Separator());
            var importAsset = new MenuItem { Header = "导入图片 / 素材" };
            importAsset.Click += ImportStudioAssetFile_Click;
            fileMenu.Items.Add(importAsset);
        }
		MenuItem menuItem = new MenuItem
		{
			Header = "工作区"
		};
		MenuItem menuItem2 = new MenuItem
		{
			Header = "保存工程",
			InputGesture = new KeyGesture(Key.S, KeyModifiers.Control)
		};
		menuItem2.Click += async (object? _, RoutedEventArgs _) =>
        {
            if (IsYeGuoNativeCanvasMode && _studioNativeDocument != null)
            {
                bool nativeSaved=SaveYeGuoNativeDocument();
                if (_studioBridge?.Read()?.Dirty == true)
                    await StudioCommandAsync("save");
                if (nativeSaved) return;
            }
            await StudioCommandAsync("save");
        };
		MenuItem menuItem3 = new MenuItem
		{
			Header = "专注绘画 / 显示试穿"
		};
		menuItem3.Click += StudioFocus_Click;
		MenuItem menuItem4 = new MenuItem
		{
			Header = "关闭所有工程"
		};
		menuItem4.Click += StudioEnd_Click;
		MenuItem menuItem5 = new MenuItem
		{
			Header = "恢复默认布局"
		};
		menuItem5.Click += StudioResetLayout_Click;
		menuItem.Items.Add(menuItem5);
        var timeline = new MenuItem { Header = "显示图层与时间轴" };
        timeline.Click += StudioTimelineRestore_Click;
        menuItem.Items.Add(timeline);
		menuItem.Items.Add(menuItem2);

		menuItem.Items.Add(menuItem3);
		menuItem.Items.Add(new Separator());
		menuItem.Items.Add(menuItem4);
        menuItem.Items.Add(new Separator());
        var layerInspector = new MenuItem { Header = "图层属性面板" };
        layerInspector.Click += (object? _, RoutedEventArgs e) => { e.Handled = true; SelectStudioInspector("layers"); };
        var colorInspector = new MenuItem { Header = "颜色与调色板面板" };
        colorInspector.Click += (object? _, RoutedEventArgs e) => { e.Handled = true; SelectStudioInspector("colors"); };
        var settingsInspector = new MenuItem { Header = "工具与网格设置面板" };
        settingsInspector.Click += (object? _, RoutedEventArgs e) => { e.Handled = true; SelectStudioInspector("properties"); };
        menuItem.Items.Add(layerInspector);
        menuItem.Items.Add(colorInspector);
        menuItem.Items.Add(settingsInspector);

        // Keep official resource management accessible while its header button is hidden.
        menuItem.Items.Add(new Separator());
        var resourceCenter = new MenuItem { Header = "资源中心" };
        resourceCenter.Click += ResourceCenter_Click;
        menuItem.Items.Add(resourceCenter);

        var materialMenu = new MenuItem { Header = "素材" };
        var newTemplate = new MenuItem { Header = "新建服装模板" };
        newTemplate.Click += ExportLibreSpriteTemplate_Click;
        var useTemplate = new MenuItem { Header = "使用自制模板" };
        useTemplate.Click += OpenCustomTemplates_Click;
        var saveTemplate = new MenuItem { Header = "另存为自制模板", IsEnabled = hasDocument };
        saveTemplate.Click += SaveCurrentAsTemplate_Click;
        var importReference = new MenuItem { Header = "导入底模" };
        importReference.Click += ImportStudioReferenceFile_Click;
        materialMenu.Items.Add(importReference);
        materialMenu.Items.Add(newTemplate);
        materialMenu.Items.Add(useTemplate);
        materialMenu.Items.Add(saveTemplate);
        materialMenu.Items.Add(new Separator());
        _studioGenerateActionsMenuItem = new MenuItem { Header = "生成动作草稿", IsEnabled = hasDocument && StudioGenerateActionsButton.IsEnabled };
        _studioGenerateActionsMenuItem.Click += GenerateStudioActions_Click;
        _studioPublishMenuItem = new MenuItem { Header = StudioPublishButton.Content?.ToString() ?? "加入自制服装", IsEnabled = hasDocument && StudioPublishButton.IsEnabled };
        _studioPublishMenuItem.Click += ExportAndTryOnLibreSprite_Click;
        materialMenu.Items.Add(_studioGenerateActionsMenuItem);
        materialMenu.Items.Add(_studioPublishMenuItem);
        StudioMainMenu.Items.Add(materialMenu);

        if (!hasDocument)
            foreach (var item in menuItem.Items.OfType<MenuItem>())
                if (item != menuItem5 && item != resourceCenter)
                    item.IsEnabled = false;
		var codeMenu = new MenuItem { Header = "代码绘图" };
		var pyxel = new MenuItem { Header = "Pyxel · 运行像素动画" };
		pyxel.Click += StudioPyxel_Click; codeMenu.Items.Add(pyxel);
		StudioMainMenu.Items.Add(codeMenu);
		StudioMainMenu.Items.Add(menuItem);

		MenuItem helpMenu = new MenuItem { Header = "帮助" };
		MenuItem beginnerHelp = new MenuItem { Header = "零基础素材制作" };
		beginnerHelp.Click += async (object? _, RoutedEventArgs _) => await ShowStudioBeginnerHelpAsync();
		MenuItem shortcutHelp = new MenuItem { Header = "快捷键设置", IsEnabled = hasDocument };
		shortcutHelp.Click += async (object? _, RoutedEventArgs _) => await ShowStudioShortcutEditorAsync();
		helpMenu.Items.Add(beginnerHelp);
		helpMenu.Items.Add(shortcutHelp);
		var drawingExample = new MenuItem { Header = "绘制范例" };
        drawingExample.Click += BeginnerExample_Click;
        var referenceExample = new MenuItem { Header = "官方实样" };
        referenceExample.Click += BeginnerOfficial_Click;
        var nativeHelp = StudioMainMenu.Items.OfType<MenuItem>()
            .FirstOrDefault(item => item.Header?.ToString() == "帮助");
        if (nativeHelp != null) {
            nativeHelp.Items.Add(new Separator());
            nativeHelp.Items.Add(beginnerHelp);
            nativeHelp.Items.Add(drawingExample);
            nativeHelp.Items.Add(referenceExample);
            nativeHelp.Items.Add(shortcutHelp);
        } else { helpMenu.Items.Add(drawingExample); helpMenu.Items.Add(referenceExample); StudioMainMenu.Items.Add(helpMenu); }
	}

    // Translate the visible host menu independently of command IDs and native text.
    // Command routing and checked/enabled state continue to use the original bridge data.
    private static string StudioMenuLabel(string text)
    {
        string label = text.Replace("&", "").Trim();
        return label switch
        {
            "File" => "文件",
            "Edit" => "编辑",
            "Sprite" => "精灵",
            "Layer" => "图层",
            "Frame" => "帧",
            "Select" => "选择",
            "View" => "视图",
            "Help" => "帮助",
            "New" => "新建",
            "New File" => "新建文件",
            "Open" => "打开",
            "Open Recent" => "最近打开",
            "Reopen" => "重新打开",
            "Save" => "保存",
            "Save As" => "另存为",
            "Save Copy As" => "另存副本",
            "Export" => "导出",
            "Export As" => "导出为",
            "Close" => "关闭",
            "Close File" => "关闭文件",
            "Close All" => "关闭全部",
            "Exit" => "退出",
            "Undo" => "撤销",
            "Redo" => "重做",
            "Cut" => "剪切",
            "Copy" => "复制",
            "Paste" => "粘贴",
            "Paste Special" => "特殊粘贴",
            "Clear" => "清除",
            "Select All" => "全选",
            "Deselect" => "取消选择",
            "Invert" => "反选",
            "New Layer" => "新建图层",
            "New Group" => "新建组",
            "Delete Layer" => "删除图层",
            "Duplicate Layer" => "复制图层",
            "Layer Properties" => "图层属性",
            "Merge Down" => "向下合并",
            "Flatten" => "合并所有图层",
            "New Frame" => "新建帧",
            "Delete Frame" => "删除帧",
            "Duplicate Frame" => "复制帧",
            "Copy Cel" => "复制画格",
            "Paste Cel" => "粘贴画格",
            "Move Cel" => "移动画格",
            "Play Animation" => "播放动画",
            "Stop Animation" => "停止动画",
            "Zoom In" => "放大",
            "Zoom Out" => "缩小",
            "Fit on Screen" => "适应画布",
            "Actual Size" => "实际大小",
            "Show Grid" => "显示网格",
            "Pixel Grid" => "像素网格",
            "Show Guides" => "显示参考线",
            "Show Rulers" => "显示标尺",
            "Show Extras" => "显示辅助元素",
            "Show Onion Skin" => "显示洋葱皮",
            "Toggle Full Screen" => "切换全屏",
            "Color Tint/Shade/Tone" => "颜色浅色调/暗色调/中间调",
            "Color Spectrum" => "颜色光谱",
            "RGB Color Wheel" => "RGB 色轮",
            "RYB Color Wheel" => "RYB 色轮",
            "Advanced Mode" => "专注绘画 / 显示试穿",
            "Keyboard Shortcuts" => "快捷键设置",
            "Preferences" => "首选项",
            "FX" => "滤镜",
            "Replace Color..." => "替换颜色…",
            "Convolution Matrix" => "卷积矩阵…",
            "Color Curve" => "颜色曲线…",
            "Despeckle (median filter)" => "去杂点（中值滤镜）…",
            "About" => "关于",
            "Import" => "导入",
            "Import Sprite Sheet" => "导入精灵表",
            "Sprite Size" => "精灵尺寸",
            "Canvas Size" => "画布尺寸",
            "Rotate" => "旋转",
            "Flip Horizontal" => "水平翻转",
            "Flip Vertical" => "垂直翻转",
            "Crop" => "裁剪",
            "Trim" => "修整透明边缘",
            "Flatten Image" => "合并图像",
            _ => label
        };
    }

	private Control StudioMenuNode(JsonElement node)
	{
		if (node.TryGetProperty("separator", out var _))
		{
			return new Separator();
		}
		MenuItem menuItem = new MenuItem
		{
            Header = StudioMenuLabel(node.GetProperty("text").GetString() ?? "")
		};
		string text = node.GetProperty("shortcut").GetString() ?? "";
		if (text.Length > 0)
		{
			try
			{
				menuItem.InputGesture = KeyGesture.Parse(text);
			}
			catch (Exception)
			{
				ToolTip.SetTip(menuItem, text);
			}
		}
		int token = node.GetProperty("token").GetInt32();
		string text2 = node.GetProperty("id").GetString() ?? "";
		if (text2 == "NewFile")
		{
			menuItem.Click += async (object? _, RoutedEventArgs e) =>
			{
				e.Handled = true;
				await ShowStudioNewDocumentAsync();
			};
			return menuItem;
		}
		string normalizedHeader = (node.GetProperty("text").GetString() ?? "").Replace("&", "");
        if (text2 == "KeyboardShortcuts")
        {
            menuItem.Header = "快捷键设置";
            menuItem.Click += async (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                await ShowStudioShortcutEditorAsync();
            };
            return menuItem;
        }
        if (text2 == "Options")
        {
            menuItem.Header = "首选项";
            menuItem.Click += async (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                await ShowStudioPreferencesAsync();
            };
            return menuItem;
        }
        if (text2 == "ColorQuantization")
        {
            menuItem.Header = "从当前精灵图生成调色板…";
            menuItem.Click += async (_, e) => { e.Handled = true; await ShowStudioPaletteQuantizationAsync(); };
            return menuItem;
        }
        if ((text2 == "LoadPalette" || text2 == "SavePalette") &&
            !normalizedHeader.Contains("Default", StringComparison.OrdinalIgnoreCase) && !normalizedHeader.Contains("默认"))
        {
            menuItem.Header = text2 == "LoadPalette" ? "打开调色板…" : "保存调色板…";
            menuItem.Click += async (_, e) => { e.Handled = true; if (text2 == "LoadPalette") await LoadStudioPaletteFileAsync(); else await SaveStudioPaletteFileAsync(); };
            return menuItem;
        }
        if (text2 == "PaletteEditor" || text2 == "PaletteSize")
        {
            menuItem.Header = text2 == "PaletteEditor" ? "编辑调色板…" : "调色板大小…";
            menuItem.Click += async (_, e) => { e.Handled = true; await RunStudioNamedCommandAsync(text2); };
            return menuItem;
        }
        if (text2 == "SetColorSelector")
        {
            string label = normalizedHeader.Replace(" ", "");
            int selector = label.Contains("RYB", StringComparison.OrdinalIgnoreCase) ? 3 : label.Contains("RGB", StringComparison.OrdinalIgnoreCase) ? 2 : label.Contains("Spectrum", StringComparison.OrdinalIgnoreCase) || label.Contains("色谱") || label.Contains("光谱") ? 1 : 4;
            menuItem.Click += async (_, e) => { e.Handled = true; await SelectStudioColorModeAsync(selector); };
            _studioSelectorMenuItems.Add((menuItem, selector));
            return menuItem;
        }
        if (text2 == "LayerProperties")
        {
            menuItem.Header = "图层属性";
            menuItem.Click += async (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                await ShowStudioLayerPropertiesAsync();
            };
            return menuItem;
        }
        if (text2 == "FrameProperties")
        {
            menuItem.Header = "帧属性";
            menuItem.Click += async (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                await ShowStudioFramePropertiesAsync();
            };
            return menuItem;
        }
        if (text2 == "SpriteSize")
        {
            menuItem.Header = "精灵图尺寸";
            menuItem.Click += async (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                await ShowStudioSpriteSizeAsync();
            };
            return menuItem;
        }
        if (text2 == "CanvasSize")
        {
            menuItem.Header = "画布尺寸";
            menuItem.Click += async (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                await ShowStudioCanvasSizeAsync();
            };
            return menuItem;
        }
		        // Restore standard LibreSprite menu commands through existing safe host paths.
        // The document-close implementation already checks dirty edits and confirms saving.
        if (text2 is "CloseFile" or "CloseAllFiles" or "Exit" or "ToggleFullScreen" or "AlternateTimeline" or "AlternateToolbar" or "AdvancedMode")
        {
            if (text2 == "AdvancedMode") menuItem.Header = "专注绘画 / 显示试穿";
            menuItem.Click += (object? _, RoutedEventArgs e) =>
            {
                e.Handled = true;
                switch (text2)
                {
                    case "CloseFile": _ = CloseStudioDocumentAsync(); break;
                    case "CloseAllFiles": _ = CloseStudioDocumentAsync(all: true); break;
                    case "Exit": Close(); break;
                    case "ToggleFullScreen":
                        WindowState = WindowState == Avalonia.Controls.WindowState.FullScreen
                            ? Avalonia.Controls.WindowState.Maximized
                            : Avalonia.Controls.WindowState.FullScreen;
                        break;
                    case "AlternateTimeline": StudioFrameCollapse_Click(null, new RoutedEventArgs()); break;
                    case "AlternateToolbar": ApplyStudioToolbarSide(!_studioUiState.ToolbarOnLeft); break;
                    // The native AdvancedMode command toggles LibreSprite's own window layout,
                    // which is hidden in the embedded workspace. Route its menu action to YeGuo's
                    // focus-drawing layout instead. The in-process SDL child routes F11 through
                    // LibreSpriteNativeHost to this same focus action.
                    case "AdvancedMode": StudioFocus_Click(null, new RoutedEventArgs()); break;
                }
            };
            return menuItem;
        }
        if (text2 is "ToggleTouchbar" or "AlternateTouchbar" or "Home" or "Share")
		{
			menuItem.IsVisible = false;
		}
		if (text2 == "TogglePreview")
		{
			menuItem.Click += (object? _, RoutedEventArgs e) =>
			{
				e.Handled = true;

                if (IsStudioPreviewFloating) DockStudioPreview();
                else { SelectStudioInspector("native-preview"); FloatStudioPreview(); }
                LibreSpriteStatus.Text = IsStudioPreviewFloating ? "已打开浮动预览。" : "预览已停靠右侧。";
			};
			return menuItem;
		}
        if (text2 == "Timeline")
		{
			menuItem.Header = "图层帧表";
			menuItem.Click += (object? _, RoutedEventArgs e) =>
			{
				e.Handled = true;
				StudioFrameCollapse_Click(null, new RoutedEventArgs());
			};
			return menuItem;
		}
		foreach (JsonElement item in node.GetProperty("children").EnumerateArray())
		{
			menuItem.Items.Add(StudioMenuNode(item));
		}
		if (token >= 0)
		{
			if (!_studioMenuCommands.TryGetValue(token, out List<MenuItem>? value2) || value2 is null)
			{
				value2 = (_studioMenuCommands[token] = new List<MenuItem>());
			}
			value2.Add(menuItem);
			menuItem.Click += async (object? _, RoutedEventArgs e) =>
			{
				e.Handled = true;
                if (await TryRunStudioFilterCommandAsync(text2)) return;
				await StudioCommandAsync("menu", token.ToString(CultureInfo.InvariantCulture));
			};
		}
		return menuItem;
	}

	private void UpdateStudioMenu(JsonElement nodes)
	{
		foreach (JsonElement item in nodes.EnumerateArray())
		{
			if (!item.TryGetProperty("token", out var value))
			{
				continue;
			}
			if (item.TryGetProperty("id", out var value2))
			{
				string? text = value2.GetString();
				if (text != null && text.Length > 0 && item.GetProperty("default").GetBoolean())
				{
					_studioNamedCommands[text] = (value.GetInt32(), item.GetProperty("enabled").GetBoolean());
				}
			}
			if (_studioMenuCommands.TryGetValue(value.GetInt32(), out List<MenuItem>? value3) && value3 is not null)
			{
				foreach (MenuItem item2 in value3)
				{
					item2.IsEnabled = item.GetProperty("enabled").GetBoolean();
					string text2 = (item.GetProperty("text").GetString() ?? "").Replace("&", "");
					if ((text2 == "撤销" || text2 == "Undo") ? true : false)
					{
						StudioUndoButton.IsEnabled = item2.IsEnabled;
					}
					if ((text2 == "重做" || text2 == "Redo") ? true : false)
					{
						StudioRedoButton.IsEnabled = item2.IsEnabled;
					}
					item2.Icon = (item.GetProperty("checked").GetBoolean() ? new TextBlock
					{
						Text = "✓"
					} : null);
				}
			}
            UpdateStudioMenu(item.GetProperty("children"));
		}
	}

	private void BuildStudioTools(JsonElement tools)
	{
		HashSet<string> hashSet = (from x in tools.EnumerateArray()
			select x.GetProperty("id").GetString()).ToHashSet(StringComparer.Ordinal);
		string[][] array;
        // Match LibreSprite's actual tool groups and ordering instead of maintaining
        // a second YeGuo-specific interpretation of the toolbar.
        string guiPath = System.IO.Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "data", "gui.xml");
        try
        {
            var gui = System.Xml.Linq.XDocument.Load(guiPath);
            var groups = gui.Descendants("tools").SelectMany(toolsElement => toolsElement.Elements("group"))
                .Select(group => group.Elements("tool")
                    .Select(tool => (string?)tool.Attribute("id"))
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id!)
                    .Where(hashSet.Contains)
                    .ToArray())
                .Where(group => group.Length > 0)
                .ToArray();
            if (groups.Length == 0) throw new InvalidDataException("LibreSprite gui.xml has no matching tools");
            array = groups;
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or InvalidDataException)
        {
            // Preserve essential editing tools if the optional skin resources are absent.
            array = new[] { new[] { "rectangular_marquee", "elliptical_marquee", "lasso", "polygonal_lasso", "magic_wand" },
                new[] { "pencil", "spray" }, new[] { "eraser" }, new[] { "eyedropper" },
                new[] { "zoom", "hand" }, new[] { "move" }, new[] { "paint_bucket" },
                new[] { "line", "curve" }, new[] { "rectangle", "filled_rectangle", "ellipse", "filled_ellipse" },
                new[] { "contour", "polygon" }, new[] { "blur", "jumble" } };
        }

        StudioTools.Children.Clear();
        _studioToolButtons.Clear();
        _studioGroupedToolButtons.Clear();
        _studioToolChoiceButtons.Clear();
        Flyout? activeToolFlyout = null;
		string[][] array2 = array;
		foreach (string[] source in array2)
		{
			string[] ids = source.Where(hashSet.Contains).ToArray();
			if (ids.Length == 0)
			{
				continue;
			}
			Button button = new Button
			{
				Content = StudioToolGlyph(ids[0], ids.Length > 1),
				Tag = ids[0],
				Width = _studioToolButtonSize,
				Height = _studioToolButtonSize,
				MinHeight = _studioToolButtonSize,
                Transitions = null,
				Padding = new Thickness(0.0),
				HorizontalContentAlignment = HorizontalAlignment.Center
			};
			            // LibreSprite ToolBar::openPopupWindow uses one icon per group and a
            // horizontal icon-only ToolStrip opening to the LEFT of the rail.
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
            var flyout = new Flyout { Content = strip, Placement = PlacementMode.LeftEdgeAlignedTop };
            string? draggedTool = null;
            foreach (string id in ids)
            {
                _studioToolButtons[id] = button;
                string selected = id;
                var choice = new Button
                {
                    Content = SizedStudioToolIcon("tool:" + selected), Tag = selected,
                    Width = _studioToolButtonSize, Height = _studioToolButtonSize, MinHeight = _studioToolButtonSize, Padding = new Thickness(0), Transitions = null,
                    CornerRadius = new CornerRadius(0)
                };
                ToolTip.SetTip(choice, StudioToolLabel(selected));
                AutomationProperties.SetName(choice, StudioToolLabel(selected));
                choice.PointerMoved += async (_, e) =>
                {
                    // LibreSprite ToolStrip selects while the left button is held
                    // over a tool. Keep normal click-to-select as a fallback.
                    if (draggedTool == selected || !e.GetCurrentPoint(choice).Properties.IsLeftButtonPressed) return;
                    draggedTool = selected;
                    if (_studioUiState.ActiveToolId != selected)
                        await SelectStudioToolAsync(selected);
                };
                choice.PointerReleased += (_, e) =>
                {
                    if (draggedTool != null && e.InitialPressMouseButton == MouseButton.Left)
                        flyout.Hide();
                };
                choice.Click += async (_, _) =>
                {
                    flyout.Hide();
                    if (activeToolFlyout == flyout) activeToolFlyout = null;
                    if (draggedTool != selected && _studioUiState.ActiveToolId != selected)
                        await SelectStudioToolAsync(selected);
                };
                strip.Children.Add(choice);
                _studioToolChoiceButtons.Add(choice);
            }
            // Close a previous group's popup as soon as the pointer enters another
            // main tool button. Otherwise the old flyout consumes the next click,
            // making the user click twice to switch tools after Zoom/Line/Shape groups.
            button.PointerEntered += (_, _) =>
            {
                // Returning to any main toolbar button must dismiss the popup first,
                // including the button that opened it. Keeping the same group's popup
                // alive can leave its popup layer consuming the next left click.
                if (activeToolFlyout != null)
                {
                    activeToolFlyout.Hide();
                    activeToolFlyout = null;
                }
            };
            // Left-click always selects the main tool. Open alternate tools separately
            // so an open popup never swallows the next main-tool click.
            button.ContextRequested += (_, e) =>
            {
                if (ids.Length <= 1) return;
                if (activeToolFlyout != null && activeToolFlyout != flyout)
                    activeToolFlyout.Hide();
                flyout.ShowAt(button);
                activeToolFlyout = flyout;
                e.Handled = true;
            };
            button.Click += async (_, _) =>
            {
                draggedTool = null;
                string selected = button.Tag?.ToString() ?? ids[0];
                StudioNativeCanvas.SetActiveTool(selected);
                if (activeToolFlyout != null)
                {
                    activeToolFlyout.Hide();
                    activeToolFlyout = null;
                }
                await SelectStudioToolAsync(selected);
            };
            if (ids.Length > 1) _studioGroupedToolButtons.Add(button);
            // Do not attach button.Flyout: Avalonia automatically opens attached flyouts
            // on Click, which races with the explicit ShowAt and requires a second click.
ToolTip.SetTip(button, StudioToolLabel(ids[0]) + ((ids.Length > 1) ? " · 右键展开同组图标，左键切换工具" : ""));
			AutomationProperties.SetName(button, StudioToolLabel(ids[0]));
			StudioTools.Children.Add(button);
		}
        InitializeStudioFrameIcons();
        ResizeStudioToolbar(StudioToolRail.Bounds.Width > 0 ? StudioToolRail.Bounds.Width : DefaultStudioToolRailWidth);
	}

	private void InitializeStudioFrameIcons()
	{
		StudioFirstFrame.Content = StudioIcons.Image("part:ani_first", 16);
		StudioPreviousFrame.Content = StudioIcons.Image("part:ani_previous", 16);
		StudioPlayFrame.Content = StudioIcons.Image("part:ani_play", 16);
		StudioNextFrame.Content = StudioIcons.Image("part:ani_next", 16);
		StudioLastFrame.Content = StudioIcons.Image("part:ani_last", 16);
        StudioPreviewToggleButton.Content = SizedStudioToolIcon("tool:minieditor");
        StudioOnionSkin.Content = "残影";
        StudioPixelGrid.Content = "网格";

        // Use the exact native skin sprites for the shared palette/context row.
        StudioPaletteEditIcon.Source = StudioIcons.GetBitmap("part:pal_edit");
        StudioPaletteSortIcon.Source = StudioIcons.GetBitmap("part:pal_sort");
        StudioPalettePresetsIcon.Source = StudioIcons.GetBitmap("part:pal_presets");
        StudioPaletteOptionsIcon.Source = StudioIcons.GetBitmap("part:pal_options");

        StudioSymmetryNoneIcon.Source = StudioIcons.GetBitmap("part:no_symmetry");
        StudioSymmetryHorizontalIcon.Source = StudioIcons.GetBitmap("part:horizontal_symmetry");
        StudioSymmetryVerticalIcon.Source = StudioIcons.GetBitmap("part:vertical_symmetry");
        StudioSymmetryDiagonal45Icon.Source = StudioIcons.GetBitmap("part:diagonal_symmetry_45");
        StudioSymmetryDiagonal135Icon.Source = StudioIcons.GetBitmap("part:diagonal_symmetry_135");
        StudioSymmetryRotate180Icon.Source = StudioIcons.GetBitmap("part:rotational_symmetry_180");
        StudioSymmetryRotate90Icon.Source = StudioIcons.GetBitmap("part:rotational_symmetry_90");
        SyncStudioSelectionModeIcons();
	}

	private static string StudioToolLabel(string id)
	{
		return id switch
		{
			"pencil" => "铅笔 · B", 
			"spray" => "喷枪", 
			"eraser" => "橡皮 · E", 
			"eyedropper" => "吸色 · I", 
			"paint_bucket" => "填色 · G", 
			"rectangular_marquee" => "矩形选区 · M", 
			"elliptical_marquee" => "椭圆选区", 
			"lasso" => "套索 · Q", 
			"polygonal_lasso" => "多边形套索", 
			"magic_wand" => "魔棒 · W", 
			"line" => "直线 · L", 
			"curve" => "曲线", 
			"rectangle" => "矩形轮廓", 
			"filled_rectangle" => "填充矩形", 
			"ellipse" => "椭圆轮廓", 
			"filled_ellipse" => "填充椭圆", 
			"contour" => "连续轮廓", 
			"polygon" => "多边形", 
			"blur" => "模糊", 
			"jumble" => "扰动", 
			"move" => "移动 · V", 
			"hand" => "平移 · 空格", 
			"zoom" => "缩放 · Z", 
			_ => id, 
		};
	}

    private void ApplyStudioLayerSelectionState()
    {
        StudioLayerOpacity.IsEnabled = _studioUiState.HasActiveLayer;
        StudioLayerOpacity.Value = _studioUiState.ActiveLayerOpacityPercent;
    }

	private void BuildStudioLayers(IReadOnlyList<StudioLayerUiItem> layers)
	{
		StudioLayerList.Children.Clear();
		foreach (StudioLayerUiItem item2 in layers.Reverse())
		{
			int index = item2.Index;
			bool boolean = item2.Visible;
			bool boolean2 = item2.Editable;
			bool boolean3 = item2.Active;
			string text = item2.Name;
			Grid grid = new Grid
			{
				ColumnDefinitions = new ColumnDefinitions("32,32,*"),
				ColumnSpacing = 8.0
			};
			Button button = new Button
			{
				Content = StudioIcons.Image(boolean ? "part:timeline_open_eye_normal" : "part:timeline_closed_eye_normal"),
				Padding = new Thickness(0.0),
				Width = 28.0,
				Height = 28.0,
				MinHeight = 32.0
			};
			ToolTip.SetTip(button, boolean ? "隐藏图层" : "显示图层");
			button.Click += async (object? _, RoutedEventArgs _) =>
			{
				await StudioCommandAsync("layer-visible", index.ToString());
			};
			grid.Children.Add(button);
			Button button2 = new Button
			{
				Content = StudioIcons.Image(boolean2 ? "part:timeline_open_padlock_normal" : "part:timeline_closed_padlock_normal"),
				Padding = new Thickness(0.0),
				Width = 28.0,
				Height = 28.0,
				MinHeight = 32.0
			};
			ToolTip.SetTip(button2, boolean2 ? "锁定图层，避免误画" : "解锁图层");
			button2.Click += async (object? _, RoutedEventArgs _) =>
			{
				await StudioCommandAsync("layer-lock", index.ToString());
			};
			Grid.SetColumn(button2, 1);
			grid.Children.Add(button2);
			Button button3 = new Button
			{
				Content = new TextBlock
				{
					Text = text.Replace("绘制_", "").Replace("参考_底模", "参考底模").Replace("_", " · "),
					TextTrimming = TextTrimming.CharacterEllipsis
				},
				Background = Brush(boolean3 ? "#E4EAF2" : "#FFFFFF"),
				Padding = new Thickness(8.0),
				HorizontalContentAlignment = HorizontalAlignment.Left,
				HorizontalAlignment = HorizontalAlignment.Stretch
			};
			ToolTip.SetTip(button3, text + (boolean2 ? "" : "（已锁定）"));
			button3.Click += async (object? _, RoutedEventArgs _) =>
			{
				await StudioCommandAsync("layer-index", index.ToString());
			};
			ContextMenu contextMenu = new ContextMenu();
			(string, string)[] array = new (string, string)[3]
			{
				("图层属性", "LayerProperties"),
				("复制图层", "DuplicateLayer"),
				("向下合并", "MergeDownLayer")
			};
			for (int num = 0; num < array.Length; num++)
			{
				(string, string) tuple = array[num];
				string item = tuple.Item1;
				string commandId = tuple.Item2;
				MenuItem menuItem = new MenuItem
				{
					Header = item
				};
				menuItem.Click += async (object? _, RoutedEventArgs _) =>
				{
					await StudioCommandAsync("layer-index", index.ToString());
					await RunStudioNamedCommandAsync(commandId);
				};
				contextMenu.Items.Add(menuItem);
			}
			button3.ContextMenu = contextMenu;
			Grid.SetColumn(button3, 2);
			grid.Children.Add(button3);
			StudioLayerList.Children.Add(grid);
		}
	}

	private void BuildStudioPalette(IReadOnlyList<string> colors)
	{
		StudioPalette.Children.Clear();
		// Keep the three native palette-entry sizes (24/32/48) intact.
		// WrapPanel computes the number of columns from the dock's current width.
		int swatchSize = Math.Clamp(_studioUiState.PaletteSize, 24, 48);
		int num = 0;
		foreach (string item in colors)
		{
			int index = num++;
			string color = item;
			Button button = new Button
			{
				Tag = index,
				Width = swatchSize,
				Height = swatchSize,
				MinWidth = swatchSize,
				MinHeight = swatchSize,
				Padding = new Thickness(0.0),
				Margin = new Thickness(0.0, 0.0, 2.0, 2.0),
				Background = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                Content = new Border { Width = swatchSize - 4, Height = swatchSize - 4, Background = new SolidColorBrush(Color.FromArgb((byte)(_studioUiState.PaletteAlphas.Count > index ? _studioUiState.PaletteAlphas[index] : 255), Color.Parse(color).R, Color.Parse(color).G, Color.Parse(color).B)), CornerRadius = new CornerRadius(3), IsHitTestVisible = false },
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Transitions = null,
                Focusable = false
			};
			ToolTip.SetTip(button, $"{index + 1} · {color} · Shift 点击选择色段；右键设为背景色");
			button.AddHandler(InputElement.PointerPressedEvent, async (object? _, PointerPressedEventArgs e) =>
			{
				PointerPoint currentPoint = e.GetCurrentPoint(button);
				if (currentPoint.Properties.IsRightButtonPressed)
				{
					e.Handled = true;
					await StudioCommandAsync("background-color", color);
				}
				else if (currentPoint.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
				{
					e.Handled = true;
					await SelectStudioPaletteRangeAsync(_studioUiState.PaletteAnchor, index);
				}
                else
                {
                    StudioPaletteDrag_Pressed(button, index, e);
                }
			}, RoutingStrategies.Tunnel, handledEventsToo: true);
            button.AddHandler(InputElement.PointerMovedEvent, StudioPaletteDrag_Moved, RoutingStrategies.Tunnel, true);
            button.AddHandler(InputElement.PointerReleasedEvent, StudioPaletteDrag_Released, RoutingStrategies.Tunnel, true);
            button.PointerCaptureLost += StudioPaletteDrag_CaptureLost;
			StudioPalette.Children.Add(button);
		}
	}

	private async void StudioRgb_Released(object? sender, PointerReleasedEventArgs e)
	{
		if (!_studioUiSync)
		{
			string arg = $"#{(int)StudioRed.Value:X2}{(int)StudioGreen.Value:X2}{(int)StudioBlue.Value:X2}";
			await StudioCommandAsync("color", arg);
		}
	}

	private async void StudioBrush_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
	{
		if (!_studioUiSync && _studioBridge != null)
		{
			await StudioCommandAsync("brush-size", ((int)(e.NewValue ?? 1m)).ToString());
		}
	}

	private async void StudioOpacity_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
	{
		if (!_studioUiSync && _studioBridge != null)
		{
			await StudioCommandAsync("opacity", ((int)Math.Round((double)(e.NewValue ?? 100m) * 255.0 / 100.0)).ToString());
		}
	}

	private async void StudioFrame_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
	{
		if (!_studioUiSync && (_studioBridge != null || _studioNativeDocument != null))
		{
			await StudioCommandAsync("frame", ((int)(e.NewValue ?? 1m)).ToString());
		}
	}

	private void StudioToolbarColor_Pressed(object? sender, PointerPressedEventArgs e)
	{
		if (_studioUiState.StudioFocus)
		{
			StudioFocus_Click(sender, new RoutedEventArgs());
		}
		StudioQuickColorExpander.IsExpanded = true;
        StudioSpectrum.Focus();
	}

	private void StudioSpectrum_ToneMode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item)
            StudioSpectrum.SelectedToneRamp = item.Tag?.ToString() switch
            {
                "shade" => StudioColorSpectrum.ToneRamp.Shade,
                "tone" => StudioColorSpectrum.ToneRamp.Tone,
                _ => StudioColorSpectrum.ToneRamp.Tint
            };
    }

    private async void StudioSpectrum_HueMode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item) return;
        bool ryb = string.Equals(item.Tag?.ToString(), "ryb", StringComparison.Ordinal);
        await SelectStudioColorModeAsync(ryb ? 3 : 2);
    }

    private async void StudioSpectrum_Discrete_Click(object? sender, RoutedEventArgs e)
    {
        StudioSpectrum.DiscreteWheel = !StudioSpectrum.DiscreteWheel;
        if (sender is MenuItem item)
            item.Header = StudioSpectrum.DiscreteWheel ? "✓ 离散取色" : "离散取色";
        await StudioCommandAsync("setting", "color-wheel-discrete=" + (StudioSpectrum.DiscreteWheel ? "1" : "0"));
    }

    private async void StudioSpectrum_Harmony_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item) return;
        StudioSpectrum.SelectedHarmony = item.Tag?.ToString() switch
        {
            "complementary" => StudioColorSpectrum.HarmonyMode.Complementary,
            "monochromatic" => StudioColorSpectrum.HarmonyMode.Monochromatic,
            "analogous" => StudioColorSpectrum.HarmonyMode.Analogous,
            "split" => StudioColorSpectrum.HarmonyMode.Split,
            "triadic" => StudioColorSpectrum.HarmonyMode.Triadic,
            "tetradic" => StudioColorSpectrum.HarmonyMode.Tetradic,
            "square" => StudioColorSpectrum.HarmonyMode.Square,
            _ => StudioColorSpectrum.HarmonyMode.None
        };
        await StudioCommandAsync("setting",
            "color-wheel-harmony=" + ((int)StudioSpectrum.SelectedHarmony).ToString(CultureInfo.InvariantCulture));
    }

    private async void StudioSpectrum_ColorPicked(Color color)
	{
		if (_studioBridge == null)
		{
			return;
		}
		try
		{
			await _studioBridge.SendAsync("color", $"#{color.R:X2}{color.G:X2}{color.B:X2}");
		}
		catch (Exception ex)
		{
			SetStudioStatusMessage("颜色未能更新：" + ex.Message);
		}
	}

	private void RememberStudioColor(string color)
	{
		if (_studioLastColor == color)
		{
			return;
		}
		_studioLastColor = color;
		_studioRecentColorValues.RemoveAll((string x) => x.Equals(color, StringComparison.OrdinalIgnoreCase));
		_studioRecentColorValues.Insert(0, color);
		if (_studioRecentColorValues.Count > 12)
		{
			_studioRecentColorValues.RemoveAt(12);
		}
		StudioRecentColors.Children.Clear();
		foreach (string recent in _studioRecentColorValues)
		{
			Button button = new Button
			{
				Width = 24.0,
				Height = 24.0,
				MinHeight = 24.0,
				Padding = new Thickness(0.0),
				Margin = new Thickness(0.0, 0.0, 2.0, 2.0),
				Background = Brush(recent)
			};
			ToolTip.SetTip(button, recent);
			button.Click += async (object? _, RoutedEventArgs _) =>
			{
				await StudioCommandAsync("color", recent);
			};
			StudioRecentColors.Children.Add(button);
		}
	}

	private void StudioResetLayout_Click(object? sender, RoutedEventArgs e)
	{
        DockStudioPreview();
        ResetStudioPanelSizes();
		_studioUiState.StudioFocus = false;
		StudioFocusButton.Content = "专注绘画";
		StudioFocusButton.Background = Brush("#FFFFFF");
		StudioFocusButton.Foreground = Brush("#303642");
		SelectStudioInspector("preview");
		AdaptStudioLayout(studio: true);
        // A docked 320px inspector crowds the canvas and wraps tool options at 1000px.
        // Keep preview accessible as its existing floating window on compact screens.
        if (MainColumns.Bounds.Width < 1120) FloatStudioPreview();
		InspectorMainScroll.Offset = new Vector(0.0, 0.0);
		LibreSpriteStatus.Text = "已恢复默认布局，绘制内容保留。";
	}

	private void ResetStudioInterface()
	{
		_studioNamedCommands.Clear();
		_studioFrameSignature = "";
		_studioWasPlaying = false;
		StudioTimelineControls.IsEnabled = false;
        StudioQuickColorShell.IsVisible = false;
        StudioPublishButton.IsEnabled = false;
        _studioViewedDocuments.Clear();
        _studioSyncErrors.Clear();
        _studioUiState.TimelineVisible = false;
        _studioUiState.TimelineEnabled = false;
        _studioUiState.MatrixLayerCount = 0;
        _studioUiState.TimelineExpanded = true;
        StudioFrameBody.IsVisible = true;
        StudioTimelineSplitter.IsEnabled = true;
        StudioFrameCollapseButton.Content = "⌃";
        ToolTip.SetTip(StudioFrameCollapseButton, "收起时间轴");
        Avalonia.Automation.AutomationProperties.SetName(StudioFrameCollapseButton, "收起时间轴");
		StudioTimelineShell.IsVisible = false;
		StudioTimelineControls.IsVisible = false;
		StudioContextInfo.Text = "空格拖动 · 左键选择工具";
		_studioMenuCommands.Clear();
		_studioToolButtons.Clear();
        _studioUiState.ActiveToolId = "";
        _studioGroupedToolButtons.Clear();
		_studioInterfaceText = (_studioLayerSignature = (_studioPaletteSignature = (_studioMenuSignature = "")));
		BuildStudioMenu(default);
        StudioDocumentTabs.Children.Clear();
        StudioDocumentScroll.IsVisible = false;
        _studioDocumentOrder.Clear();
        if (_studioUiState.StudioMode) { InspectorPanel.IsVisible = false; ApplyStudioPanelLayout(true); }
		StudioTools.Children.Clear();
		StudioLayerList.Children.Clear();
		ResetStudioProperties();
	}
}
