using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private YeGuoStudioDocument? _studioNativeDocument;
    private WriteableBitmap? _studioNativeCompositeBitmap;
    private bool _studioNativeCanvasEventsConnected;
    private bool _studioNativeRefreshQueued;
    private string? _studioNativeProjectPath;
    private bool _studioNativePlaying;
    private DispatcherTimer? _studioNativePlaybackTimer;

    private bool IsYeGuoNativeCanvasMode => false;
    private static readonly HashSet<string> YeGuoNativeTools = new(StringComparer.Ordinal)
    {
        "pencil", "spray", "eraser", "eyedropper", "paint_bucket",
        "line", "rectangle", "filled_rectangle", "ellipse", "filled_ellipse",
        "move", "zoom", "hand", "blur", "jumble"
    };

    private void ApplyYeGuoNativeToolOwnership(string tool)
    {
        if (!IsYeGuoNativeCanvasMode)
        {
            StudioNativeCanvas.IsVisible = false;
            StudioNativeCanvas.IsHitTestVisible = false;
            StudioEditorSlot.IsVisible = true;
            _studioHost?.FocusEditor();
            return;
        }
        bool nativeOwns = _studioNativeDocument != null && YeGuoNativeTools.Contains(tool);
        StudioNativeCanvas.IsVisible = nativeOwns;
        StudioNativeCanvas.IsHitTestVisible = nativeOwns;
        StudioEditorSlot.IsVisible = !nativeOwns;
        if (nativeOwns)
            StudioNativeCanvas.Focus();
        else
            _studioHost?.FocusEditor();
    }


    private static readonly string[] YeGuoStudioToolIds =
    {
        "rectangular_marquee", "elliptical_marquee", "lasso", "polygonal_lasso", "magic_wand",
        "pencil", "spray", "eraser", "eyedropper", "zoom", "hand", "move", "paint_bucket",
        "line", "curve", "rectangle", "filled_rectangle", "ellipse", "filled_ellipse",
        "contour", "polygon", "blur", "jumble"
    };

    private JsonElement BuildYeGuoNativeToolState(string tool)
    {
        var tools = YeGuoStudioToolIds.Where(YeGuoNativeTools.Contains).Select(id => new { id }).ToArray();
        return JsonSerializer.SerializeToElement(new
        {
            tool,
            tools,
            size = Math.Max(1, (int)Math.Round((double)(StudioBrushSize.Value ?? 1))),
            opacity = 255,
            selection = false,
            rotationAlgorithm = 0,
            pixelPerfect = StudioPixelPerfect.IsChecked == true,
            tolerance = (int)Math.Round((double)(StudioFillTolerance.Value ?? 0)),
            contiguous = StudioFillContiguous.IsChecked != false,
            pixelGrid = StudioPixelGrid.IsChecked == true,
            onionSkin = StudioOnionSkin.IsChecked == true,
            settings = new Dictionary<string, int>
            {
                ["ink"] = 0,
                ["brush-shape"] = Math.Max(0, StudioBrushShape.SelectedIndex),
                ["symmetry-enabled"] = StudioSymmetryEnabled.IsChecked == true ? 1 : 0,
                ["symmetry-mode"] = _studioUiState.SymmetryFlags,
                ["eye-channel"] = Math.Max(0, StudioEyeChannel.SelectedIndex),
                ["eye-sample"] = Math.Max(0, StudioEyeSample.SelectedIndex),
                ["auto-layer"] = StudioAutoLayer.IsChecked == true ? 1 : 0,
                ["selection-mode"] = Math.Max(0, StudioSelectionMode.SelectedIndex),
                ["selection-opaque"] = StudioSelectionOpaque.IsChecked == true ? 1 : 0,
                ["pivot-visible"] = StudioSelectionPivot.IsChecked == true ? 1 : 0,
                ["brush-pattern"] = _studioUiState.BrushPattern,
                ["brush-angle"] = (int)Math.Round((double)(StudioBrushAngle.Value ?? 0)),
                ["spray-width"] = (int)Math.Round((double)(StudioSprayWidth.Value ?? 8)),
                ["spray-speed"] = (int)Math.Round((double)(StudioSpraySpeed.Value ?? 25)),
                ["fill-reference"] = Math.Max(0, StudioFillReference.SelectedIndex),
                ["fill-grid"] = Math.Max(0, StudioFillGrid.SelectedIndex)
            }
        });
    }

    private JsonElement BuildYeGuoNativeTimelineState()
    {
        var document = _studioNativeDocument;
        if (document == null)
            return JsonSerializer.SerializeToElement(new { frames = 1, frame = 1, layers = Array.Empty<object>(), celMatrix = Array.Empty<int[]>(), rangeType = 0 });

        var layers = document.Layers.Select((layer, index) => new
        {
            id = index + 1,
            index,
            name = layer.Name,
            visible = layer.Visible,
            editable = layer.Editable,
            active = index == document.ActiveLayer,
            opacity = 255
        }).ToArray();
        var celMatrix = document.Layers.Select(layer =>
            layer.Frames.Select(framePixels =>
                framePixels.Where((_, i) => (i & 3) == 3).Any(alpha => alpha != 0) ? 1 : 0).ToArray()).ToArray();
        var activeLayerFrames = document.Layers.Count == 0
            ? Enumerable.Repeat(false, document.FrameCount).ToArray()
            : document.Layers[Math.Clamp(document.ActiveLayer, 0, document.Layers.Count - 1)].Frames
                .Select(framePixels => framePixels.Where((_, i) => (i & 3) == 3).Any(alpha => alpha != 0)).ToArray();
        return JsonSerializer.SerializeToElement(new
        {
            frames = document.FrameCount,
            frame = document.ActiveFrame + 1,
            playing = _studioNativePlaying,
            layers,
            celMatrix,
            durations = document.FrameDurations.ToArray(),
            cels = activeLayerFrames,
            rangeType = 0,
            tags = Array.Empty<object>()
        });
    }

    private void EnsureYeGuoNativePlaybackTimer()
    {
        if (_studioNativePlaybackTimer != null) return;
        _studioNativePlaybackTimer = new DispatcherTimer();
        _studioNativePlaybackTimer.Tick += (_, _) =>
        {
            var document = _studioNativeDocument;
            if (!_studioNativePlaying || document == null || document.FrameCount < 2)
            {
                _studioNativePlaying = false;
                _studioNativePlaybackTimer.Stop();
                return;
            }
            int next = (document.ActiveFrame + 1) % document.FrameCount;
            document.SetActiveFrame(next);
            _studioNativePlaybackTimer.Interval = TimeSpan.FromMilliseconds(
                document.FrameDurations[Math.Clamp(next, 0, document.FrameDurations.Count - 1)]);
            RefreshYeGuoNativeFrameState();
        };
    }

    private void ToggleYeGuoNativePlayback()
    {
        var document = _studioNativeDocument;
        if (document == null || document.FrameCount < 2) return;
        EnsureYeGuoNativePlaybackTimer();
        _studioNativePlaying = !_studioNativePlaying;
        if (_studioNativePlaying)
        {
            _studioNativePlaybackTimer!.Interval = TimeSpan.FromMilliseconds(
                document.FrameDurations[Math.Clamp(document.ActiveFrame, 0, document.FrameDurations.Count - 1)]);
            _studioNativePlaybackTimer.Start();
        }
        else
        {
            _studioNativePlaybackTimer!.Stop();
        }
        RefreshYeGuoNativeFrameState(refreshComposite: false);
    }

    private void RefreshYeGuoNativeFrameState(bool refreshComposite = true)
    {
        if (_studioNativeDocument == null) return;
        if (refreshComposite) RefreshYeGuoNativeComposite();
        var state = BuildYeGuoNativeTimelineState();
        bool previousSync = _studioUiSync;
        _studioUiSync = true;
        try
        {
            SyncStudioTimeline(state);
            SyncStudioCelMatrix(state);
        }
        finally
        {
            _studioUiSync = previousSync;
        }
        SyncYeGuoNativeSessionUi();
    }

    private bool TryRunYeGuoNativeDocumentCommand(string command, string arg)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return false;

        bool handled = true;
        bool compositeChanged = false;
        switch (command)
        {
            case "tool":
                if (!YeGuoStudioToolIds.Contains(arg, StringComparer.Ordinal)) return false;
                _studioUiState.ActiveToolId = arg;
                SyncStudioActiveToolContext(BuildYeGuoNativeToolState(arg), syncInspector: false);
                return true;
            case "color":
            case "document":
                return true;
            case "frame":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int frame))
                {
                    document.SetActiveFrame(Math.Clamp(frame - 1, 0, document.FrameCount - 1));
                    RefreshYeGuoNativeFrameState();
                }
                return true;
            case "frame-duration":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int duration))
                {
                    document.SetFrameDuration(duration);
                    RefreshYeGuoNativeFrameState(refreshComposite: false);
                }
                return true;
            case "delete-frame":
                if (document.RemoveActiveFrame()) RefreshYeGuoNativeFrameState();
                return true;
            case "new-layer":
                document.AddLayer(arg);
                compositeChanged = true;
                break;
            case "layer-index":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int active))
                    document.SetActiveLayer(active);
                break;
            case "layer-visible":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int visible))
                    compositeChanged = document.ToggleLayerVisible(visible);
                break;
            case "layer-lock":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int locked))
                    document.ToggleLayerEditable(locked);
                break;
            case "layer-name":
                document.RenameActiveLayer(arg);
                break;
            default:
                handled = false;
                break;
        }
        if (!handled) return false;
        if (compositeChanged) RefreshYeGuoNativeComposite();
        SyncStudioCelMatrix(BuildYeGuoNativeTimelineState());
        UpdateYeGuoNativeUndoRedoState();
        SyncYeGuoNativeSessionUi();
        return true;
    }

    private bool TryRunYeGuoNativeNamedCommand(string id)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return false;
        switch (id)
        {
            case "DuplicateLayer":
                document.DuplicateActiveLayer();
                RefreshYeGuoNativeComposite();
                SyncStudioCelMatrix(BuildYeGuoNativeTimelineState());
                return true;
            case "RemoveLayer":
                if (document.RemoveActiveLayer())
                {
                    RefreshYeGuoNativeComposite();
                    SyncStudioCelMatrix(BuildYeGuoNativeTimelineState());
                }
                return true;
            case "NewFrame":
                document.AddFrame(copyCurrent: false);
                RefreshYeGuoNativeFrameState();
                return true;
            case "DuplicateFrame":
                document.AddFrame(copyCurrent: true);
                RefreshYeGuoNativeFrameState();
                return true;
            case "RemoveFrame":
                if (document.RemoveActiveFrame()) RefreshYeGuoNativeFrameState();
                return true;
            case "GotoFirstFrame":
                document.SetActiveFrame(0);
                RefreshYeGuoNativeFrameState();
                return true;
            case "GotoPreviousFrame":
                document.SetActiveFrame(Math.Max(0, document.ActiveFrame - 1));
                RefreshYeGuoNativeFrameState();
                return true;
            case "GotoNextFrame":
                document.SetActiveFrame(Math.Min(document.FrameCount - 1, document.ActiveFrame + 1));
                RefreshYeGuoNativeFrameState();
                return true;
            case "GotoLastFrame":
                document.SetActiveFrame(document.FrameCount - 1);
                RefreshYeGuoNativeFrameState();
                return true;
            case "PlayAnimation":
                ToggleYeGuoNativePlayback();
                return true;
            default:
                return false;
        }
    }

    private void SyncYeGuoNativeSessionUi()
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null || string.IsNullOrWhiteSpace(_studioNativeProjectPath))
            return;

        string project = _studioNativeProjectPath;
        var layers = document.Layers.Select((layer, index) => new
        {
            id = index + 1,
            index,
            name = layer.Name,
            visible = layer.Visible,
            editable = layer.Editable,
            active = index == document.ActiveLayer,
            opacity = 255
        }).ToArray();
        var state = JsonSerializer.SerializeToElement(new
        {
            documents = new[]
            {
                new
                {
                    id = 1,
                    active = true,
                    name = Path.GetFileName(project),
                    dirty = document.Dirty
                }
            },
            frame = document.ActiveFrame + 1,
            frames = document.FrameCount,
            sprite = new { width = document.Width, height = document.Height },
            layers
        });
        SyncStudioDocuments(state);
        SyncStudioContextInfo(state);
        StudioProjectTitle.IsVisible = true;
        StudioProjectTitle.Text = Path.GetFileNameWithoutExtension(project);
        StudioActiveLayer.Text = document.Layers.Count == 0
            ? "无图层"
            : document.Layers[Math.Clamp(document.ActiveLayer, 0, document.Layers.Count - 1)].Name
                .Replace("绘制_", "").Replace("_", " · ");
        StudioSaveButton.IsEnabled = document.Dirty;
        TrackStudioProject(project);
    }

    private void EnsureYeGuoNativeFrameMenu()
    {
        var menu = new ContextMenu();
        void Add(string header, string id)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunStudioNamedCommandAsync(id);
            menu.Items.Add(item);
        }
        Add("新建空白帧", "NewFrame");
        Add("复制当前帧", "DuplicateFrame");
        Add("删除当前帧", "RemoveFrame");
        var gotoItem = new MenuItem { Header = "跳转到指定帧…" };
        gotoItem.Click += async (_, _) => await RunStudioNamedCommandAsync("GotoFrame");
        menu.Items.Add(gotoItem);
        StudioFrameMenuButton.ContextMenu = menu;
    }

    private bool TryStartYeGuoNativeSidecarSession(string project)
    {
        if (!IsYeGuoNativeCanvasMode) return false;
        var document = YeGuoStudioDocument.TryLoadSidecar(project);
        if (document == null) return false;

        ResetStudioInterface();
        _studioBridge = null;
        _studioHost = null;
        _studioReferenceSession = false;
        _studioSessionProject = true;
        _studioNativeProjectPath = project;
        _studioNativeDocument?.Dispose();
        _studioNativeDocument = document;
        EnsureYeGuoNativeCanvasEvents();

        _lastTemplate = project;
        Directory.CreateDirectory(WorkshopDirectory);
        File.WriteAllText(Path.Combine(WorkshopDirectory, "last-project.txt"), PortableData.StoreProjectPath(project));
        StudioResumeButton.IsVisible = true;
        ExternalEditorPart.SelectedIndex = Array.IndexOf(DiyGarmentLibrary.Parts, _studioPart);
        ExternalEditorSex.SelectedIndex = _studioSex;
        ExternalEditorPart.IsEnabled = false;
        ExternalEditorSex.IsEnabled = false;

        StudioWelcome.IsVisible = false;
        StudioCanvasWorkspace.IsVisible = true;
        StudioEditorSlot.IsVisible = false;
        StudioEditorSlot.Content = null;
        StudioNativeCanvas.IsVisible = true;
        StudioToolOptionsBar.IsVisible = true;
        StudioTimelineShell.IsVisible = true;
        StudioTimelineControls.IsVisible = true;
        StudioTimelineControls.IsEnabled = true;
        EnsureYeGuoNativeFrameMenu();
        StudioQuickColorShell.IsVisible = !_studioUiState.PaletteCollapsed;
        StudioFocusButton.IsEnabled = false;

        RefreshYeGuoNativeComposite();
        _studioUiState.ActiveToolId = "pencil";
        SyncStudioActiveToolContext(BuildYeGuoNativeToolState("pencil"), syncInspector: false);
        RefreshYeGuoNativeFrameState(refreshComposite: false);
        StudioProjectTitle.Text = Path.GetFileNameWithoutExtension(project);
        string activeLayerName = document.Layers.Count == 0
            ? "无图层"
            : document.Layers[Math.Clamp(document.ActiveLayer, 0, document.Layers.Count - 1)].Name;
        StudioActiveLayer.Text = activeLayerName.Replace("绘制_", "").Replace("_", " · ");
        StudioSaveButton.IsEnabled = document.Dirty;
        TrackStudioProject(project);
        UpdateYeGuoNativeUndoRedoState();
        LibreSpriteStatus.Text = $"YeGuo 原生内核 · {document.Layers.Count} 个图层 · 未启动 LibreSprite";
        Dispatcher.UIThread.Post(() =>
        {
            if (_studioNativeDocument == document && _studioBridge == null)
                SyncYeGuoNativeSessionUi();
        }, DispatcherPriority.Loaded);
        StudioNativeCanvas.Focus();
        return true;
    }

    private void EnsureYeGuoNativeCanvasEvents()
    {
        if (_studioNativeCanvasEventsConnected) return;
        StudioNativeCanvas.PixelAction += OnYeGuoNativePixelAction;
        StudioNativeCanvas.ColorPickRequested += OnYeGuoNativeColorPickRequested;
        StudioNativeCanvas.LayerMoveRequested += OnYeGuoNativeLayerMove;
        StudioNativeCanvas.StrokeStarted += () => _studioNativeDocument?.BeginEdit();
        StudioNativeCanvas.StrokeEnded += () =>
        {
            _studioNativeDocument?.EndEdit();
            UpdateYeGuoNativeUndoRedoState();
            SyncYeGuoNativeSessionUi();
        };
        _studioNativeCanvasEventsConnected = true;
    }

    private async Task LoadYeGuoNativeDocumentAsync(LibreSpriteBridge bridge, string project)
    {
        if (!IsYeGuoNativeCanvasMode || !ReferenceEquals(_studioBridge, bridge)) return;
        EnsureYeGuoNativeCanvasEvents();
        _studioNativeProjectPath = project;
        var sidecar = YeGuoStudioDocument.TryLoadSidecar(project);
        if (sidecar != null)
        {
            _studioNativeDocument?.Dispose();
            _studioNativeDocument = sidecar;
            if (_studioNativePreviewPixels != null)
                UpdateYeGuoReferenceUnderlay(_studioNativePreviewPixels, _studioUiState.PreviewPixelWidth, _studioUiState.PreviewPixelHeight);
            else
                RefreshYeGuoNativeComposite();
            LibreSpriteStatus.Text = $"YeGuo 原生文档已恢复 · {sidecar.Layers.Count} 个图层";
            return;
        }
        var state = bridge.Read();
        string? folder = state is { Revision: > 0 }
            ? Path.Combine(bridge.DirectoryPath, "snapshot-" + state.Revision)
            : null;
        if (folder == null || !Directory.Exists(folder))
        {
            try
            {
                await bridge.SendAsync("snapshot");
                state = bridge.Read();
                folder = state is { Revision: > 0 }
                    ? Path.Combine(bridge.DirectoryPath, "snapshot-" + state.Revision)
                    : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException)
            {
                LibreSpriteStatus.Text = "YeGuo 原生文档等待快照";
                return;
            }
        }
        if (folder == null || !Directory.Exists(folder)) return;
        string manifest = Path.ChangeExtension(project, ".yeguo.json");
        if (!File.Exists(manifest) || !Directory.Exists(folder)) return;

        using var meta = JsonDocument.Parse(File.ReadAllText(manifest));
        var names = meta.RootElement.GetProperty("layers").EnumerateArray()
            .Where(x => x.GetProperty("export").GetBoolean())
            .Select(x => x.GetProperty("name").GetString() ?? "图层")
            .ToArray();
        var document = YeGuoStudioDocument.LoadSnapshot(folder, names);

        try
        {
            using var ui = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
            var active = ui.RootElement.GetProperty("layers").EnumerateArray().FirstOrDefault(x => x.GetProperty("active").GetBoolean());
            if (active.ValueKind != JsonValueKind.Undefined)
            {
                string? activeName = active.GetProperty("name").GetString();
                int index = Array.FindIndex(names, x => x == activeName);
                if (index >= 0) document.ActiveLayer = index;
            }
        }
        catch (IOException) { }

        _studioNativeDocument?.Dispose();
        _studioNativeDocument = document;
        if (_studioNativePreviewPixels != null)
            UpdateYeGuoReferenceUnderlay(_studioNativePreviewPixels, _studioUiState.PreviewPixelWidth, _studioUiState.PreviewPixelHeight);
        else
            RefreshYeGuoNativeComposite();
        LibreSpriteStatus.Text = $"YeGuo 原生文档 · {document.Layers.Count} 个可编辑图层";
        ApplyYeGuoNativeToolOwnership(_studioUiState.ActiveToolId ?? "pencil");
    }

    private void UpdateYeGuoReferenceUnderlay(byte[] pixels, int width, int height)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null || document.Width != width || document.Height != height)
            return;
        if (document.TrySetReferenceUnderlay(pixels))
            RefreshYeGuoNativeComposite();
    }


    private void SyncYeGuoNativeLayerState(JsonElement layers)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return;
        bool compositeChanged = false;
        foreach (var nativeLayer in document.Layers)
        {
            foreach (var layer in layers.EnumerateArray())
            {
                if (!string.Equals(layer.GetProperty("name").GetString(), nativeLayer.Name, StringComparison.Ordinal))
                    continue;
                bool visible = layer.GetProperty("visible").GetBoolean();
                bool editable = layer.GetProperty("editable").GetBoolean();
                if (nativeLayer.Visible != visible) { nativeLayer.Visible = visible; compositeChanged = true; }
                nativeLayer.Editable = editable;
                if (layer.GetProperty("active").GetBoolean())
                {
                    int index = document.Layers.IndexOf(nativeLayer);
                    if (index >= 0) document.ActiveLayer = index;
                }
                break;
            }
        }
        if (compositeChanged) RefreshYeGuoNativeComposite();
    }

    private void OnYeGuoNativeColorPickRequested(int x, int y)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return;
        if (!document.TrySampleCompositePixel(x, y, out byte b, out byte g, out byte r, out byte a) || a == 0)
            return;

        string hex = $"#{r:X2}{g:X2}{b:X2}";
        var color = Color.FromRgb(r, g, b);
        bool previousSync = _studioUiSync;
        _studioUiSync = true;
        try
        {
            StudioSpectrum.SelectedColor = color;
            StudioToolbarColor.Background = new SolidColorBrush(color);
            StudioColorSample.Background = new SolidColorBrush(color);
            StudioColorCode.Text = hex;
            StudioRed.Value = r;
            StudioGreen.Value = g;
            StudioBlue.Value = b;
            RememberStudioColor(hex);
        }
        finally
        {
            _studioUiSync = previousSync;
        }

        // Keep the temporary backend color in step while it still exists, so its
        // 350ms state poll cannot overwrite the native eyedropper result.
        if (_studioBridge != null)
            _ = StudioCommandAsync("color", hex);
        LibreSpriteStatus.Text = $"已吸取颜色 {hex}";
    }

    private void OnYeGuoNativeLayerMove(int dx, int dy)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return;
        if (document.TranslateActiveLayer(dx, dy))
            QueueYeGuoNativeCompositeRefresh();
    }

    private void OnYeGuoNativePixelAction(int x, int y, string tool)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return;
        int size = Math.Max(1, (int)Math.Round((double)(StudioBrushSize.Value ?? 1)));
        int left = -(size - 1) / 2, right = size / 2;
        Color color;
        try { color = Color.Parse(StudioColorCode.Text ?? "#000000"); }
        catch { color = Colors.Black; }

        if (tool == "paint_bucket")
        {
            document.FloodFill(x, y, color.B, color.G, color.R, color.A);
            QueueYeGuoNativeCompositeRefresh();
            return;
        }

        if (tool == "spray")
        {
            int sprayWidth = Math.Max(1, (int)Math.Round((double)(StudioSprayWidth.Value ?? 8)));
            int spraySpeed = Math.Clamp((int)Math.Round((double)(StudioSpraySpeed.Value ?? 25)), 1, 100);
            double radius = Math.Max(0.5, sprayWidth / 2.0);
            int dots = Math.Max(1, (int)Math.Ceiling(spraySpeed * sprayWidth * sprayWidth / 180.0));
            for (int i = 0; i < dots; i++)
            {
                double angle = Random.Shared.NextDouble() * Math.PI * 2;
                double distance = Math.Sqrt(Random.Shared.NextDouble()) * radius;
                int px = x + (int)Math.Round(Math.Cos(angle) * distance);
                int py = y + (int)Math.Round(Math.Sin(angle) * distance);
                document.SetPixel(px, py, color.B, color.G, color.R, color.A);
            }
            QueueYeGuoNativeCompositeRefresh();
            return;
        }

        if (tool is "blur" or "jumble")
        {
            for (int dy = left; dy <= right; dy++)
            for (int dx = left; dx <= right; dx++)
            {
                int px = x + dx, py = y + dy;
                if (tool == "blur")
                    document.BlurPixel(px, py);
                else
                    document.SwapPixels(px, py, px + Random.Shared.Next(-1, 2), py + Random.Shared.Next(-1, 2));
            }
            QueueYeGuoNativeCompositeRefresh();
            return;
        }

        for (int dy = left; dy <= right; dy++)
        for (int dx = left; dx <= right; dx++)
        {
            if (tool == "eraser") document.ErasePixel(x + dx, y + dy);
            else document.SetPixel(x + dx, y + dy, color.B, color.G, color.R, color.A);
        }
        QueueYeGuoNativeCompositeRefresh();
    }

    private void QueueYeGuoNativeCompositeRefresh()
    {
        if (_studioNativeRefreshQueued) return;
        _studioNativeRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _studioNativeRefreshQueued = false;
            RefreshYeGuoNativeComposite();
        }, DispatcherPriority.Render);
    }

    private void RefreshYeGuoNativeComposite()
    {
        var document = _studioNativeDocument;
        if (document == null) return;
        var bitmap = document.Composite();
        var previous = _studioNativeCompositeBitmap;
        _studioNativeCompositeBitmap = bitmap;
        StudioNativeCanvas.SetFrame(bitmap, document.Width, document.Height, fitIfFirst: previous == null);
        previous?.Dispose();
        StudioSaveStateBadge.IsVisible = document.Dirty;
        if (document.Dirty) StudioSaveState.Text = "YeGuo 原生修改未保存";
    }

    private void UpdateYeGuoNativeUndoRedoState()
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return;
        StudioUndoButton.IsEnabled = document.CanUndo;
        StudioRedoButton.IsEnabled = document.CanRedo;
    }

    private bool RunYeGuoNativeHistory(string command)
    {
        var document = _studioNativeDocument;
        if (!IsYeGuoNativeCanvasMode || document == null) return false;
        bool changed = command switch
        {
            "undo" => document.Undo(),
            "redo" => document.Redo(),
            _ => false
        };
        if (!changed) return command is "undo" or "redo";
        RefreshYeGuoNativeComposite();
        UpdateYeGuoNativeUndoRedoState();
        SyncYeGuoNativeSessionUi();
        return true;
    }

    private bool SaveYeGuoNativeDocument()
    {
        var document = _studioNativeDocument;
        string? project = _studioNativeProjectPath;
        if (!IsYeGuoNativeCanvasMode || document == null || string.IsNullOrWhiteSpace(project))
            return false;
        document.SaveSidecar(project);
        StudioSaveState.Text = "已保存 YeGuo 原生图层";
        StudioSaveStateBadge.IsVisible = false;
        StudioSaveButton.IsEnabled = false;
        LibreSpriteStatus.Text = "YeGuo 原生图层已保存";
        SyncYeGuoNativeSessionUi();
        return true;
    }

    private void ClearYeGuoNativeDocument()
    {
        _studioNativePlaying = false;
        _studioNativePlaybackTimer?.Stop();
        _studioNativeDocument?.Dispose();
        _studioNativeDocument = null;
        _studioNativeProjectPath = null;
        _studioNativeCompositeBitmap?.Dispose();
        _studioNativeCompositeBitmap = null;
    }
}
