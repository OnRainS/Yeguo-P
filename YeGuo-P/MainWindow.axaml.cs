using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Styling;
using Avalonia.Input;

using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Threading;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

public partial class MainWindow : Window
{
    private static readonly string Original = ResourceLocator.SourceRoot;
    private readonly List<Garment> _all = new();
    private string _category = "全部";
    private readonly Dictionary<string, Garment> _equipped = new();
    private readonly OutfitHistory _history = new();
    private readonly Dictionary<string, CostumeMeta> _meta = new();
    private readonly Dictionary<string, SKBitmap> _renderBitmapCache = new(StringComparer.OrdinalIgnoreCase);
    // Cache encoded PNG bytes rather than Bitmap instances. Avalonia Images may still be measuring a detached page after Children.Clear().
    private readonly Dictionary<string, byte[]> _catalogThumbnailCache = new(StringComparer.OrdinalIgnoreCase);
    private int _catalogRenderVersion;
    private readonly SemaphoreSlim _catalogThumbnailWorkers = new(3);
    private readonly DispatcherTimer _catalogSearchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private int _catalogSelectionVersion;
    private bool _catalogClosed;
    private string? _filteredCatalogCacheKey;
    private List<Garment>? _filteredCatalogCache;
    private readonly Dictionary<string, List<MotionFrameStep>> _motionTiming = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _animationTimer = new();
    private readonly DispatcherTimer _statusTimer = new();
    private long _animationClockMs;
    private readonly Dictionary<string, (Dictionary<int, string> Files, IReadOnlyList<MotionFrameStep> Steps)> _dynamicFrameCache = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastDynamicFrameSignature;
    private sealed class CostumeMeta { public bool coverHead { get; set; } public bool displaytemplate { get; set; } public bool useMask { get; set; } public string? motionName { get; set; } }
    private Garment? _lastSelected;
    private int _page;
    private int _totalPages = 1;
    private int _previewDirection = 5;
    private bool _showSmallDirection;
    private readonly HashSet<int> _favorites = new();
    private readonly List<RelatedOutfit> _relatedOutfits = new();
    private RelatedOutfit? _selectedRelatedOutfit;
    private bool _showFavorites;
    private bool _hideUnavailableResources = true;
    private ContextMenu? _openCatalogMenu;
    private bool _catalogRenderDeferred;
    private bool _catalogInitialized;
    private bool _catalogViewportRenderQueued;
    private bool _initialCatalogRendered;
    private bool _diyMode;
    private readonly HashSet<int> _diyGarmentIds = new();
    // In-memory render metadata avoids reading DIY JSON repeatedly for every preview frame.
    private readonly Dictionary<int, CostumeMeta> _diyRenderMetadata = new();

    private bool _wardrobeMode;
    private string? _selectedWardrobeId;
    private bool _relatedMode;
    private OutfitState? _renderOverrideState;
    private Dictionary<string, Garment>? _renderOverrideEquipped;
    private readonly Dictionary<string, byte[]> _bakedWardrobePreviews = new(StringComparer.Ordinal);
    private Dictionary<string, Garment> RenderEquipped => _renderOverrideEquipped ?? StudioRenderEquipped;
    private OutfitState RenderState => _renderOverrideState ?? StudioRenderState;
    private const double WardrobeTileWidth = 176;
    private const double WardrobeTileHeight = 216;
    private readonly WardrobeStore _wardrobeStore = new(PortableData.Wardrobe);
    private bool _syncingActorChoices;
    private bool _startupResourceCheckStarted;
    private bool _studioResourcesInitialized;
    private bool _relatedOutfitsLoaded;
    private CatalogSexFilter _sexFilter = CatalogSexFilter.All;
    private CatalogSortOrder _sortOrder = CatalogSortOrder.IdAscending;
    private int _pageSize = 10;
    private bool _previewStageMode;
    private const double TileWidth = 120;
    private const double TileHeight = 120;
    private static readonly string[] Labels = { "全部", "套装", "发型", "上衣", "裤装", "外套", "帽子", "胡须", "眼镜", "面饰", "翅膀" };
    private static readonly string[] Parts = { "", "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing" };

    private sealed record Garment(int Id, int Serial, int Sex, string Part, string Name, string Path, bool Unavailable = false, bool Unverified = false);

    public MainWindow()
    {
        InitializeComponent();
        StartupProgress.Mark("main XAML loaded");
        ApplySidebarIcons(false);
        _catalogSearchTimer.Tick += (_, _) => { _catalogSearchTimer.Stop(); Render(); };
        // In normal catalog mode, avoid switching to a separate Win32 popup HWND.
        // NativeControlHost occupies a separate HWND above Avalonia's visual surface,
        // so retain native popup windows whenever the LibreSprite canvas is present.
        var popupStyle = new Style(selector => selector.OfType<Popup>());
        popupStyle.Setters.Add(new Setter(Popup.ShouldUseOverlayLayerProperty,
            new Binding(nameof(IsVisible)) { Source = StudioPanel, Converter = BoolConverters.Not }));
        Application.Current!.Styles.Add(popupStyle);
        InitializeStudioLayout();
        InitializeStudioFileDrop();
        StudioSpectrum.ColorPicked += StudioSpectrum_ColorPicked;
        MaleSexIcon.Source = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Assets", "UiIcons", "male.png"));
        FemaleSexIcon.Source = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Assets", "UiIcons", "female.png"));
        _syncingActorChoices = true;
        InitializeFaceLibrary();
        InitializeFilterMenus();
        RefreshSexButtons();
        UpdateFaceLibraryButton();
        _syncingActorChoices = false;
        Opened += (_, _) =>
        {
            StartupProgress.Mark("main window opened");
            // Measure the real viewport first, then create the visible page once.
            // Resource maintenance starts after the first usable catalog page.
            ScheduleCatalogViewportRender();
        };

        AddHandler(InputElement.KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        SizeChanged += Window_SizeChanged;
        _statusTimer.Interval = TimeSpan.FromSeconds(4);
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            UpdateOutfitSummary();
        };
        this.Closing += MainWindow_Closing;
        this.Closed += (_, _) => { CloseStudioPreviewForShutdown(); StopPyxelAi(); _pyxelCancel?.Cancel(); _pyxelService.Dispose(); _pyxelWindow?.Close(); DisposeRenderResources(); };
        StartupProgress.Report(65, "正在读取本地服装索引…");
        LoadGarments();
        StartupProgress.Mark("official garments loaded");
        LoadDiyGarments();
        LoadFavorites();
        LoadRenderMetadata();
        LoadMotionTiming();
        StartupProgress.Report(85, "正在准备服装图鉴和人物预览…");
        DrawCategories();
        _catalogInitialized = true;
        PrepareRelatedOutfits();
        SetActorImageSource(RenderMainPreview());
        ActorLabel.Text = File.Exists(ResourceLocator.AssetPath("ActorBase", "model_fhead.png")) ? "大图 · 正面" : "未导入人物参考素材";
        UpdateDirectionThumbnails();
        _animationTimer.Interval = TimeSpan.FromMilliseconds(100);
        _animationTimer.Tick += (_, _) =>
        {
            _animationClockMs += 100;
            var signature = GetDynamicFrameSignature();
            if (signature.Length > 0 && !string.Equals(signature, _lastDynamicFrameSignature, StringComparison.Ordinal))
            {
                SetActorImageSource(RenderMainPreview());
                _lastDynamicFrameSignature = signature;
            }
        };
        _animationTimer.Start();
        UpdateNavState();
        SetActorZoom(100);
        StartupProgress.Report(98, "正在显示主窗口…");
    }

    private void EnsureStudioResourcesInitialized()
    {
        if (_studioResourcesInitialized) return;
        UpdateStudioResumeButton();
        InitializeStudioFrameIcons();
        RefreshBeginnerLesson();
        _studioResourcesInitialized = true;
    }

    private static Task<List<Garment>>? _startupGarments;

    // The file-system scan and JSON parse use no Avalonia objects. Overlap the
    // initial read with application theme/XAML construction, then publish once
    // on the UI thread. Resource refreshes read a fresh snapshot.
    internal static void BeginCatalogPreload() => _startupGarments = Task.Run(ReadOfficialGarments);

    private void LoadGarments()
    {
        var pending = Interlocked.Exchange(ref _startupGarments, null);
        _all.AddRange(pending?.GetAwaiter().GetResult() ?? ReadOfficialGarments());
    }

    private static List<Garment> ReadOfficialGarments()
    {
        var garments = new List<Garment>();
        var verified = ResourceUpdateService.VerifiedSnapshot;
        var localResources = ResourcePaths.Root;
        var indexPath = Path.Combine(localResources, "data", "h5_costume_index.json");
        if (!File.Exists(indexPath)) indexPath = Path.Combine(Original, "data", "h5_costume_index.json");
        if (!File.Exists(indexPath)) return garments;
        using var doc = JsonDocument.Parse(File.ReadAllText(indexPath));
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return garments;

        // A recently verified server record already establishes downloadability.
        // For the primary cache enumerate directory names, not 14k individual PNGs.
        // Visible cards and selection still probe the actual file. Offline/unavailable
        // rows and fallback roots are checked here so availability labels stay correct.
        var catalogByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var roots = new[]
        {
            Path.Combine(localResources, "h5_costumes"),
            Path.Combine(Original, "cache", "h5_costumes"),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "cache", "h5_costumes"),
            Path.Combine(AppContext.BaseDirectory, "cache", "h5_costumes"),
            Path.Combine(Original, "Assets", "CostumeSamples"),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "Assets", "CostumeSamples")
        };
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!seenRoots.Add(Path.GetFullPath(root)) || !Directory.Exists(root)) continue;
            try
            {
                foreach (var directory in Directory.EnumerateDirectories(root))
                {
                    string code = Path.GetFileName(directory);
                    string catalog = Path.Combine(directory, "catalog.png");
                    bool primary = string.Equals(root, roots[0], StringComparison.OrdinalIgnoreCase);
                    string resolvedCatalog = primary ? ResourcePaths.CostumeAssetUri(code, "catalog.png") : catalog;
                    if (primary && verified?.CanDownload(code) == true)
                    {
                        // Official resources use a virtual path that remains valid
                        // while the background pack migration replaces loose folders.
                        catalogByCode.TryAdd(code, resolvedCatalog);
                        continue;
                    }
                    if (catalogByCode.TryGetValue(code, out var preferred) && ResourcePaths.AssetExists(preferred))
                        continue;
                    if (primary ? ResourcePaths.AssetExists(resolvedCatalog) : File.Exists(catalog))
                        catalogByCode[code] = resolvedCatalog;
                }
            }
            catch (IOException) { /* An offline legacy root must not prevent startup. */ }
            catch (UnauthorizedAccessException) { /* Keep available roots. */ }
        }
        foreach (string code in CostumePackStore.GetPackedCodes())
            catalogByCode.TryAdd(code, ResourcePaths.CostumeAssetUri(code, "catalog.png"));

        foreach (var item in items.EnumerateArray())
        {
            // Some historical rows in the original index are incomplete. Skip only
            // the malformed row rather than aborting startup for the entire catalog.
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("part", out var partElement) ||
                !item.TryGetProperty("serial", out var serialElement) ||
                !item.TryGetProperty("type", out var typeElement) ||
                partElement.ValueKind != JsonValueKind.String ||
                !serialElement.TryGetInt32(out int serial) ||
                !typeElement.TryGetInt32(out int id))
                continue;

            int sex = item.TryGetProperty("sex", out var sexElement) &&
                sexElement.TryGetInt32(out int parsedSex) ? parsedSex : 0;
            var part = partElement.GetString() ?? "";
            if (string.IsNullOrWhiteSpace(part) || serial < 0) continue;
            var code = (sex == 1 ? "m" : sex == 2 ? "f" : "u") + "_" + part + serial.ToString("000");
            // The bundled/previous index is for browsing only. No online-resource
            // claim is made without a recent, successfully verified official manifest.
            bool hasOnlineResource = verified?.CanDownload(code) == true;
            bool hasPath = catalogByCode.TryGetValue(code, out string? localCatalog);
            // The virtual path resolves from either the loose cache or the new pack.
            // A missing file remains a valid target for the official download flow.
            string file = hasPath ? localCatalog! : ResourcePaths.CostumeAssetUri(code, "catalog.png");
            bool hasLocalCatalog = ResourcePaths.AssetExists(file);
            bool unverified = !hasLocalCatalog && verified == null;

            string? name = item.TryGetProperty("name", out var nameElement) &&
                nameElement.ValueKind == JsonValueKind.String ? nameElement.GetString() : null;
            garments.Add(new(id, serial, sex, part,
                string.IsNullOrWhiteSpace(name) ? code : name!, file,
                !hasLocalCatalog && verified != null && !hasOnlineResource, unverified));
        }
        return garments;
    }
    private void LoadDiyGarments()
    {
        int renamed = DiyGarmentLibrary.FillMissingOfficialNames(ResourcePaths.Data, ResourcePaths.CostumeCache);
        if (renamed > 0)
        {
            try { WorkshopResourceIndex.Refresh(ResourcePaths.Data, ResourcePaths.CostumeCache); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            { ShowStatus("已补全自制服装名称，但 yg 资源索引刷新失败：" + ex.Message); }
        }
        foreach (var item in DiyGarmentLibrary.Load(ResourcePaths.Data))
        {
            string png = Path.Combine(ResourcePaths.CostumeCache, DiyGarmentLibrary.Code(item), "catalog.png");
            if (!File.Exists(png)) continue;
            if (_all.Any(x => x.Id == item.Id || (x.Part == item.Part && x.Serial == item.Serial))) continue;
            _all.Add(new Garment(item.Id, item.Serial, item.Sex, item.Part, item.Name, png));
            _diyGarmentIds.Add(item.Id);
            _diyRenderMetadata[item.Id] = new CostumeMeta
            {
                coverHead = item.CoverHead,
                displaytemplate = item.DisplayTemplate,
                useMask = item.UseMask,
                motionName = item.MotionName
            };
        }
    }
    private string FavoritesPath => PortableData.Favorites;

    private void LoadFavorites()
    {
        try
        {
            if (!File.Exists(FavoritesPath)) return;
            var ids = JsonSerializer.Deserialize<int[]>(File.ReadAllText(FavoritesPath));
            if (ids != null) foreach (var id in ids) _favorites.Add(id);
        }
        catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
        {
            _favorites.Clear();
        }
    }

    private void SaveFavorites()
    {
        try
        {
            var folder = Path.GetDirectoryName(FavoritesPath)!;
            Directory.CreateDirectory(folder);
            File.WriteAllText(FavoritesPath, JsonSerializer.Serialize(_favorites.OrderBy(x => x)));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ShowStatus("收藏保存失败：" + ex.Message);
        }
    }
    private void LoadRenderMetadata()
    {
        var localMeta = Path.Combine(ResourcePaths.Data, "costume_render_meta.json");
        var path = File.Exists(localMeta) ? localMeta : Path.Combine(Original, "data", "costume_render_meta.json");
        if (!File.Exists(path)) return;
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, CostumeMeta>>(File.ReadAllText(path));
            if (parsed != null) foreach (var pair in parsed) _meta[pair.Key] = pair.Value;
        }
        catch (JsonException) { /* Keep preview usable if metadata is damaged. */ }
    }

    private void LoadMotionTiming()
    {
        string local = Path.Combine(ResourcePaths.Data, "costume_motion_timing.json");
        string path = File.Exists(local) ? local : Path.Combine(Original, "data", "costume_motion_timing.json");
        if (File.Exists(path))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, List<MotionFrameStep>>>(File.ReadAllText(path));
                if (parsed != null)
                    foreach (var pair in parsed)
                        if (pair.Value != null && pair.Value.Count > 0) _motionTiming[pair.Key] = pair.Value;
            }
            catch (JsonException) { _motionTiming.Clear(); }
        }

        // Player-authored animation timing lives with the DIY entry rather than
        // modifying the official timing snapshot.
        foreach (DiyGarment item in DiyGarmentLibrary.Load(ResourcePaths.Data))
        {
            if (string.IsNullOrWhiteSpace(item.MotionName) ||
                item.AnimationDurations is not { Count: > 1 })
                continue;
            _motionTiming[item.MotionName] = item.AnimationDurations
                .Select((duration, index) => new MotionFrameStep
                {
                    frame = index + 1,
                    duration = Math.Clamp(duration, 100, 60000)
                })
                .ToList();
        }
    }

    private int _relatedGeneration;
    private bool _relatedLoading;

    private async void PrepareRelatedOutfits()
    {
        int generation = ++_relatedGeneration;
        _relatedLoading = true;
        _relatedOutfitsLoaded = false;
        _relatedOutfits.Clear();
        // Snapshot immutable records before leaving the UI thread.
        var garments = _all.Where(g => !_diyGarmentIds.Contains(g.Id)).ToArray();
        try
        {
            var outfits = await Task.Run(() => RelatedOutfitCatalog.BuildFromCostumes(
                garments.Select(g => new RelatedOutfitCatalog.Costume(g.Id, g.Serial, g.Sex, g.Part, g.Name, g.Path)),
                c => ResourcePaths.AssetExists(c.Path)));
            if (_catalogClosed || generation != _relatedGeneration) return;
            _relatedOutfits.AddRange(outfits);
            _relatedOutfitsLoaded = true;
        }
        catch (Exception ex) { CrashLog.Write("RelatedOutfits", ex); }
        if (_catalogClosed || generation != _relatedGeneration) return;
        _relatedLoading = false;
        if (_relatedMode) Render();
        else if (_relatedOutfitsLoaded) WarmRelatedPage(generation, 0, 0);
    }

    // Prepare at most one screen of previews, one per idle turn. A click takes
    // precedence and a reload invalidates the outstanding work.
    private void WarmRelatedPage(int generation, int index, int count)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_catalogClosed || _relatedMode || _wardrobeMode || _studioUiState.StudioMode ||
                generation != _relatedGeneration || index >= _relatedOutfits.Count) return;
            if (index == 0)
            {
                var bounds = CatalogViewport.Bounds;
                int columns = Math.Max(1, (int)((bounds.Width + 0.1) / WardrobeTileWidth));
                int rows = Math.Max(1, (int)((bounds.Height - 8) / WardrobeTileHeight));
                count = Math.Min(32, columns * rows);
            }
            try
            {
                using var preview = RenderWardrobePreview(BuildRelatedCard(_relatedOutfits[index], index).ToState());
            }
            catch (Exception ex) { CrashLog.Write("RelatedWarmup", ex); }
            if (index + 1 < count) WarmRelatedPage(generation, index + 1, count);
        }, DispatcherPriority.ApplicationIdle);
    }

    private static string? FindDynamicAsset(string code, string fileName)
    {
        string[] candidates =
        {
            Path.Combine(ResourcePaths.CostumeCache, code, fileName),
            Path.Combine(Original, "Assets", "Dynamic", code, fileName),
            Path.Combine(AppContext.BaseDirectory, "Assets", "Dynamic", code, fileName),
            Path.Combine(ResourceLocator.LegacyRoot ?? AppContext.BaseDirectory, "Assets", "Dynamic", code, fileName)
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private SKBitmap? GetCachedRenderBitmap(string path)
    {
        string key;
        try { key = ResourcePaths.IsCostumeAssetUri(path) ? path : Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException)
        { return null; }

        if (_renderBitmapCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var stream = ResourcePaths.OpenAssetRead(path);
            var decoded = SKBitmap.Decode(stream);
            if (decoded == null) return null;
            _renderBitmapCache[key] = decoded;
            return decoded;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return null;
        }
    }

    private void SetActorImageSource(Bitmap? next)
    {
        var previous = ActorImage.Source as Bitmap;
        ActorImage.Source = next;
        _lastDynamicFrameSignature = null;
        if (previous != null && !ReferenceEquals(previous, next)) previous.Dispose();
    }

    private void ClearRenderBitmapCache()
    {
        InvalidatePages();
        _bakedWardrobePreviews.Clear();
        _dynamicFrameCache.Clear();
        foreach (var bitmap in _renderBitmapCache.Values) bitmap.Dispose();
        _renderBitmapCache.Clear();
    }
    private void DisposeRenderResources()
    {
        _animationTimer.Stop();
        _statusTimer.Stop();
        _catalogSearchTimer.Stop();
        _catalogClosed = true;
        _visibleCatalogCards.Clear();
        foreach (var bitmap in _renderBitmapCache.Values) bitmap.Dispose();
        _renderBitmapCache.Clear();
        _catalogThumbnailCache.Clear();
        InvalidatePages();
        RetirePage(_activePage);
        var displayed = ActorImage.Source as Bitmap;
        ActorImage.Source = null;
        displayed?.Dispose();
    }
    private string? FindDynamicFrame(int slot, string? smallLayer = null)
    {
        if (slot < 0 || slot >= WearParts.Length || RenderState.Slots[slot] <= 0) return null;
        string part = WearParts[slot];
        if (HasStudioDraft && part == _studioPart) return null;
        var meta = Meta(part);
        if (!RenderEquipped.TryGetValue(part, out var item)) return null;
        // Resolve exactly the equipped item's directory. Do not borrow a
        // different-sex item sharing the same serial number.
        string code = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + part + item.Serial.ToString("000");
        bool virtualAsset = ResourcePaths.TryParseCostumeAssetUri(item.Path, out _, out _);
        bool packedPreview = virtualAsset && _renderOverrideState != null && smallLayer == null &&
            CostumePackStore.HasPackedCatalog(code);
        string folder = packedPreview ? item.Path : virtualAsset
            ? ResourcePaths.MaterializeCostumeDirectory(code)
            : Path.GetDirectoryName(item.Path)!;
        string key = smallLayer == null ? folder : folder + "|" + _previewDirection + "|" + smallLayer;
        if (!_dynamicFrameCache.TryGetValue(key, out var animation))
        {
            var files = new Dictionary<int, string>();
            string prefix = smallLayer == null ? "" : $"small_dir{_previewDirection}_{smallLayer}_";
            // A static outfit card only needs the chosen frame, never a full extraction.
            var paths = packedPreview ? CostumePackStore.PreviewLayers(code)
                : Directory.Exists(folder) ? Directory.GetFiles(folder, prefix + "*.png")
                : Array.Empty<string>();
            foreach (var path in paths)
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) name = name[prefix.Length..];
                if (name.Length is >= 2 and <= 3 && int.TryParse(name, out int index) && index >= 0)
                    files[index + 1] = path;
            }
            if (smallLayer == null && files.Count == 0)
                foreach (var path in paths)
                {
                    var name = Path.GetFileNameWithoutExtension(path);
                    if (name.StartsWith("head_front_eye_", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(name[15..], out int index) && index >= 0)
                        files[index + 1] = path;
                }
            _motionTiming.TryGetValue(meta?.motionName ?? "", out var known);
            animation = (files, MotionFrameSelector.PreviewSteps(meta?.motionName,
                files.Keys.OrderBy(i => i).ToArray(), known, _diyGarmentIds.Contains(item.Id)));
            _dynamicFrameCache[key] = animation;
        }
        if (animation.Files.Count <= 1) return null;
        int frame = MotionFrameSelector.SelectFrame(animation.Steps, _animationClockMs);
        return animation.Files.TryGetValue(frame, out var pathForFrame) ? pathForFrame : null;
    }

    private string GetDynamicFrameSignature()
    {
        var frames = new List<string>();
        for (int slot = 0; slot < WearParts.Length; slot++)
        {
            if (RenderState.Slots[slot] <= 0) continue;
            var framePath = _showSmallDirection
                ? FindDynamicFrame(slot, slot == 0 ? "body" : "head")
                : FindDynamicFrame(slot);
            if (framePath != null) frames.Add(slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + framePath);
        }
        return string.Join("|", frames);
    }
    private static readonly string[] WearParts = { "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing" };

    private IEnumerable<string> CostumePrefixes(int slot)
    {
        // Never mix layers from another variant just because the base model differs.
        int selected = RenderEquipped.TryGetValue(WearParts[slot], out var item)
            ? item.Sex : RenderState.CostumeSexes[slot];
        yield return selected == 1 ? "m" : selected == 2 ? "f" : "u";
    }

    private string? FindCostumeFile(int slot, string fileName)
    {
        var state = RenderState;
        if (slot < 0 || slot >= state.Slots.Length || state.Slots[slot] <= 0) return null;
        string part = WearParts[slot];
        if (HasStudioDraft && part == _studioPart) {
            string draft = Path.Combine(Path.GetDirectoryName(_studioDraft!.Path)!, fileName);
            return File.Exists(draft) ? draft : null;
        }
        foreach (string prefix in CostumePrefixes(slot))
        {
            string code = prefix + "_" + part + state.Slots[slot].ToString("000");
            string? resolved = ResourcePaths.ResolveCostumeAsset(code, fileName);
            if (resolved != null) return resolved;
        }
        if (RenderEquipped.TryGetValue(part, out var item))
        {
            string code = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + part + state.Slots[slot].ToString("000");
            var fallback = ResourcePaths.ResolveCostumeAsset(code, fileName);
            if (fallback != null) return fallback;
        }
        return null;
    }

    private CostumeMeta? Meta(string part)
    {
        if (HasStudioDraft && part == _studioPart) return new CostumeMeta { displaytemplate = true };
        int slot = Array.IndexOf(WearParts, part);
        if (slot < 0) return null;
        int serial = RenderState.Slots[slot];
        if (serial <= 0) return null;
        // Local DIY entries have the same render metadata contract as official costumes.
        // Resolve them from their own namespace before consulting official H5 metadata.
        if (RenderEquipped.TryGetValue(part, out var equipped) &&
            _diyRenderMetadata.TryGetValue(equipped.Id, out var localMeta))
            return localMeta;
        foreach (string prefix in CostumePrefixes(slot))
        {
            if (_meta.TryGetValue(prefix + "_" + part + serial.ToString("000"), out var result))
                return result;
        }
        return null;
    }
    private static readonly BoxShadows CardShadow = BoxShadows.Parse("0 1 3 0 #0A0F172A, 0 2 6 0 #050F172A");
    private static readonly BoxShadows HoverShadow = BoxShadows.Parse("0 4 12 0 #140F172A, 0 2 6 0 #0A0F172A");
    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    private void DrawCategories()
    {
        if (Categories.Children.Count == Labels.Length)
        {
            foreach (Button button in Categories.Children)
                button.Classes.Set("active", Equals(button.Content, _category));
            return;
        }
        Categories.Children.Clear();
        for (var i = 0; i < Labels.Length; i++)
        {
            var label = Labels[i];
            var button = new Button { Content = label };
            button.Classes.Add("category");
            if (_category == label) button.Classes.Add("active");
            button.Click += (_, _) => { if (_category == label) return; _category = label; _page = 0; DrawCategories(); Render(); };
            Categories.Children.Add(button);
        }
    }

    private void UnavailableResourcesFilter_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;
        bool hide = checkBox.IsChecked == true;
        if (_hideUnavailableResources == hide) return;
        _hideUnavailableResources = hide;
        _page = 0;
        Render();
    }

    private List<Garment> Filtered()
    {
        string? partFilter = null;
        if (_category != Labels[0])
        {
            int index = Array.IndexOf(Labels, _category);
            if (index > 0 && index < Parts.Length) partFilter = Parts[index];
        }

        int favoriteFingerprint = _favorites.Aggregate(17, (hash, id) => unchecked(hash * 31 + id));
        int diyFingerprint = _diyGarmentIds.Aggregate(17, (hash, id) => unchecked(hash * 31 + id));
        string key = string.Join("|", _all.Count, _showFavorites, _favorites.Count, favoriteFingerprint,
            _hideUnavailableResources, _diyMode, _diyGarmentIds.Count, diyFingerprint,
            partFilter ?? "", SearchBox.Text ?? "", (int)_sexFilter, (int)_sortOrder);
        if (_filteredCatalogCache != null && string.Equals(_filteredCatalogCacheKey, key, StringComparison.Ordinal))
            return _filteredCatalogCache;

        _filteredCatalogCacheKey = key;
        _filteredCatalogCache = CatalogFilterLogic.Apply(
            _diyMode ? _all.Where(x => _diyGarmentIds.Contains(x.Id)) : _all.Where(x => !x.Unavailable || !_hideUnavailableResources),
            _favorites, _showFavorites, partFilter, SearchBox.Text,
            _sexFilter, _sortOrder,
            item => item.Id, item => item.Sex, item => item.Name, item => item.Part);
        return _filteredCatalogCache;
    }

    private static Image? LoadImage(string path, int width, int height)
    {
        try
        {
            var bitmap = new Bitmap(path);
            return new Image
            {
                Source = bitmap, Width = width, Height = height, Stretch = Stretch.Uniform
                
            };
        }
        catch { return null; }
    }

    private async Task<bool> EnsureOfficialGarmentReadyAsync(Garment item, bool requireArchive = false)
    {
        if (!requireArchive && ResourcePaths.AssetExists(item.Path)) return true;
        if (_diyGarmentIds.Contains(item.Id)) return false;
        ShowStatus("正在核验官方素材：" + item.Name);
        bool hadSnapshot = ResourceUpdateService.VerifiedSnapshot != null;
        try
        {
            var progress = new Progress<string>(ShowStatus);
            var result = await ResourceUpdateService.EnsureOfficialCostumeAsync(
                item.Sex, item.Part, item.Serial, CancellationToken.None, progress, requireArchive);
            if (!hadSnapshot && ResourceUpdateService.VerifiedSnapshot != null && !_catalogClosed)
                ReloadResourcesAfterChange();
            if (!result.Success)
            {
                ShowStatus(result.Message);
                return false;
            }

            _catalogThumbnailCache.Remove(item.Path);
            ClearRenderBitmapCache();
            ShowStatus("已恢复官方素材：" + item.Name);
            return true;
        }
        catch (OperationCanceledException)
        {
            ShowStatus("官方素材下载已取消。");
            return false;
        }
    }
    private Image? LoadCatalogThumbnail(Garment item, CatalogPage page)
    {
        var image = new Image { Width = 80, Height = 80, Stretch = Stretch.None };
        if (_catalogThumbnailCache.TryGetValue(item.Path, out var pngBytes))
        {
            try
            {
                using var buffer = new MemoryStream(pngBytes, writable: false);
                var preview = new Bitmap(buffer);
                page.Thumbnails.Add(preview);
                image.Source = preview;
                return image;
            }
            catch { _catalogThumbnailCache.Remove(item.Path); }
        }
        _ = LoadCatalogThumbnailAsync(item, image, page, page.Lifetime.Token);
        return image;
    }

    private bool CatalogUsesWhiteMask(Garment item)
    {
        if (_diyRenderMetadata.TryGetValue(item.Id, out var diyMeta)) return diyMeta.useMask;
        string code = (item.Sex == 1 ? "m" : item.Sex == 2 ? "f" : "u") + "_" + item.Part + item.Serial.ToString("000");
        return _meta.TryGetValue(code, out var meta) && meta.useMask;
    }

    private async Task LoadCatalogThumbnailAsync(Garment item, Image image, CatalogPage page, CancellationToken token)
    {
        // Resolve the source item's metadata on the UI thread, not the currently equipped item.
        bool useMask = CatalogUsesWhiteMask(item);
        try
        {
            await _catalogThumbnailWorkers.WaitAsync(token);
            byte[] pngBytes;
            try
            {
                pngBytes = await Task.Run(() =>
            {
                using var result = CatalogThumbnailRenderer.Build(item.Path, item.Part, item.Sex,
                    ResourceLocator.AssetPath("ActorBase"), 80, 80, useMask);
                using var img = SKImage.FromBitmap(result);
                using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
                return encoded.ToArray();
                }, token);
            }
            finally { _catalogThumbnailWorkers.Release(); }
            if (_catalogClosed || token.IsCancellationRequested) return;
            if (_catalogThumbnailCache.Count >= 1000)
                _catalogThumbnailCache.Remove(_catalogThumbnailCache.Keys.First());
            _catalogThumbnailCache[item.Path] = pngBytes;
            using var buffer = new MemoryStream(pngBytes, writable: false);
            var preview = new Bitmap(buffer);
            page.Thumbnails.Add(preview);
            image.Source = preview;
        }
        catch { }
    }
    private void Render()
    {
        _renderedSearch = SearchBox.Text ?? "";
        _catalogSearchTimer.Stop();
        if (!_catalogInitialized || _catalogClosed || ItemsPanel is null || CountText is null) return;
        // Do not detach the placement target of a live right-click menu.
        if (_openCatalogMenu?.IsOpen == true)
        {
            _catalogRenderDeferred = true;
            return;
        }
        _catalogRenderDeferred = false;
        ++_catalogRenderVersion;
        var filtered = (_wardrobeMode || _relatedMode) ? new List<Garment>() : Filtered();
        var wardrobeEntries = _wardrobeMode ? _wardrobeStore.List().Where(x => string.IsNullOrWhiteSpace(SearchBox.Text) || x.Name.Contains(SearchBox.Text, StringComparison.CurrentCultureIgnoreCase)).ToList() : new List<WardrobeEntry>();
        var relatedSearch = (SearchBox.Text ?? string.Empty).Replace("雷姆", "蕾姆", StringComparison.OrdinalIgnoreCase);
        var relatedEntries = _relatedMode && !string.IsNullOrWhiteSpace(relatedSearch)
            ? _relatedOutfits.Where(x => x.Name.Contains(relatedSearch, StringComparison.CurrentCultureIgnoreCase)).ToList()
            : _relatedOutfits;
        var totalCount = _relatedMode ? relatedEntries.Count : _wardrobeMode ? wardrobeEntries.Count : filtered.Count;
        var pages = Math.Max(1, (totalCount + _pageSize - 1) / _pageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        CountText.Text = _relatedMode ? $"{totalCount:N0} 组套装搭配" : _wardrobeMode ? $"{totalCount:N0} 套已保存穿搭" : $"{filtered.Count:N0} \u4EF6\u670D\u88C5";
        _totalPages = pages;
        PageJumpInput.Text = (_page + 1).ToString();
        PageText.Text = $"/ {pages}";
        PreviousPageButton.IsEnabled = _page > 0;
        NextPageButton.IsEnabled = _page + 1 < pages;
        PageJumpInput.IsEnabled = pages > 1;
        CatalogEmptyState.IsVisible = totalCount == 0;
        CatalogEmptyText.Text = !string.IsNullOrWhiteSpace(SearchBox.Text) ? "未找到匹配的内容，试试其他关键词。" :
            _showFavorites ? "还没有符合条件的收藏，点击服装右上角的星标即可收藏。" :
            _wardrobeMode ? "衣柜还是空的，试穿后保存一套搭配吧。" :
            _diyMode ? "没有符合条件的自制服装，可从素材制作或导入开始。" :
            _all.Count == 0 ? "尚无本地服装索引。可在资源中心检查官方资源，或导入自己的素材。" :
            "没有符合当前筛选条件的素材，试试其他分类或筛选。";
        CatalogRangeText.Text = totalCount == 0 ? "暂无结果" : $"{_page * _pageSize + 1:N0}–{Math.Min(totalCount, (_page + 1) * _pageSize):N0} / {totalCount:N0}";
        if (_relatedMode && !_relatedOutfitsLoaded)
            CatalogEmptyText.Text = _relatedLoading ? "正在整理套装…" : "套装加载失败，请重新打开。";

        string? pageKey = _relatedMode
            ? (_relatedOutfitsLoaded ? $"sets:{_relatedGeneration}:{_history.Current.Sex}:{_history.Current.FaceType}:{_pageSize}:{_page}:{relatedSearch}" : null)
            : _wardrobeMode || _diyMode ? null : $"catalog:{_pageSize}:{_page}:{_filteredCatalogCacheKey}";
        bool restored = SwitchCatalogPage(pageKey);
        if (!_relatedMode && !_wardrobeMode && !_diyMode && _page + 1 < pages)
            PrepareNextCatalogPage(filtered);
        if (restored) return;

        if (_relatedMode)
        {
            var pageEntries = relatedEntries.Skip(_page * _pageSize).Take(_pageSize).ToList();
            var cards = pageEntries.Select((item, index) => BuildRelatedCard(item, index)).ToList();
            var mapping = cards.Select((card, index) => (card.Id, Item: pageEntries[index]))
                .ToDictionary(x => x.Id, x => x.Item);
            RenderWardrobeTiles(cards, entry => ApplyRelatedOutfit(mapping[entry.Id]), canDelete: false);
            return;
        }

        if (_wardrobeMode)
        {
            RenderWardrobeTiles(wardrobeEntries.Skip(_page * _pageSize).Take(_pageSize));
            if (string.IsNullOrWhiteSpace(SearchBox.Text) && ItemsPanel.Children.Count < _pageSize)
                AddCatalogActionCard("＋ 保存当前搭配", SaveCurrentWardrobe_Click);
            return;
        }

        foreach (var item in filtered.Skip(_page * _pageSize).Take(_pageSize))
            AddGarmentCard(_activePage, item);
        if (_diyMode && string.IsNullOrWhiteSpace(SearchBox.Text) && ItemsPanel.Children.Count < _pageSize)
            AddCatalogActionCard("＋ 制作新服装", DiyStudioInline_Click);
    }

    private void AddGarmentCard(CatalogPage page, Garment item)
    {
        var card = new Border
        {
            Width = 112, Height = 112, Margin = new Thickness(4),
            Padding = new Thickness(0), Background = Brush((_equipped.TryGetValue(item.Part, out var active) && active.Id == item.Id) ? "#EEF2F7" : "#FFFFFF"),
            BorderBrush = Brush((_equipped.TryGetValue(item.Part, out var borderActive) && borderActive.Id == item.Id) ? "#252A34" : "#E6E9F0"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            BoxShadow = CardShadow
        };
        page.Cards[card] = item;
        bool available = ResourcePaths.AssetExists(item.Path);
        ToolTip.SetTip(card, item.Name + $" · ID {item.Id}" + (item.Unverified ? " · 待官方核验" : item.Unavailable ? " · 官方暂无在线资源" : !available ? " · 点击核验并下载" : " · 点击穿戴 / 脱下，右键导入工作台 / 导出 PNG"));
        var stack = new StackPanel { Spacing = 0, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var image = available ? LoadCatalogThumbnail(item, page) : null;
        if (image != null)
        {
            stack.Children.Add(image);
            page.Images.Add(image);
        }
        else
        {
            stack.Children.Add(new Border
            {
                Width = 80,
                Height = 80,
                CornerRadius = new CornerRadius(8),
                Background = Brush("#F2F4F7"),
                Child = new TextBlock
                {
                    Text = item.Unverified ? "待官方核验" : item.Unavailable ? "暂无在线资源" : available ? "预览异常" : "未下载",
                    FontSize = 11,
                    Foreground = Brush("#98A2B3"),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                }
            });
        }
        stack.Children.Add(new TextBlock { Text = item.Name, FontSize = 11, MaxWidth = 104,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center });
        var tile = new Grid { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
        tile.Children.Add(stack);
        var isFavorite = _favorites.Contains(item.Id);
        var star = new Button
        {
            Name = isFavorite ? "取消收藏" : "加入收藏",
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 12,1 L 14.8,7.7 L 22,8.4 L 16.6,13.1 L 18.2,20.3 L 12,16.5 L 5.8,20.3 L 7.4,13.1 L 2,8.4 L 9.2,7.7 Z"),
                Width = 17, Height = 17,
                Stretch = Avalonia.Media.Stretch.Uniform,
                Fill = isFavorite ? Brush("#FFFFB900") : Brushes.Transparent,
                Stroke = Brush(isFavorite ? "#FFFFB900" : "#FF8793A5"),
                StrokeThickness = 1.35,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            },
            Width = 24, Height = 24, Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 0),
            Opacity = isFavorite ? 1.0 : 0.0,
            ZIndex = 2
        };
        card.Tag = star;
        ToolTip.SetTip(star, isFavorite ? "取消收藏" : "加入收藏");
        star.Click += (_, e) =>
        {
            e.Handled = true;
            ToggleFavorite(item);
        };
        tile.Children.Add(star);
        card.Child = tile;
        var importToStudio = new MenuItem { Header = "导入工作台 · 编辑副本" };
        importToStudio.Click += async (_, args) =>
        {
            args.Handled = true;
            await ImportCatalogAssetAsync(item);
        };
        var exportPng = new MenuItem { Header = "导出 PNG" };
        exportPng.Click += async (_, args) =>
        {
            args.Handled = true;
            await ExportCatalogAssetPngAsync(item);
        };
        var menu = new ContextMenu();
        menu.Items.Add(importToStudio);
        menu.Items.Add(exportPng);
        if (_diyGarmentIds.Contains(item.Id))
        {
            menu.Items.Add(new Separator());
            var renameDiy = new MenuItem { Header = "重命名素材" };
            renameDiy.Click += async (_, args) => { args.Handled = true; await RenameDiyAsync(item.Id); };
            var deleteDiy = new MenuItem { Header = "删除素材" };
            deleteDiy.Click += async (_, args) => { args.Handled = true; await DeleteDiyAsync(item.Id); };
            menu.Items.Add(renameDiy);
            menu.Items.Add(deleteDiy);
        }
        menu.Opening += (_, _) => _openCatalogMenu = menu;
        menu.Closing += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_openCatalogMenu, menu) || menu.IsOpen) return;
            _openCatalogMenu = null;
            if (_catalogRenderDeferred) Render();
        });
        // Use Avalonia's single built-in ContextRequested handler.
        card.ContextMenu = menu;
        card.PointerPressed += async (_, e) =>
        {
            if (star.IsPointerOver || !e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            int selectionVersion = ++_catalogSelectionVersion;
            int clickedVersion = _catalogRenderVersion;
            var outfitBeforeDownload = _history.Current;

            if (!ResourcePaths.AssetExists(item.Path))
            {
                card.IsEnabled = false;
                try
                {
                    if (!await EnsureOfficialGarmentReadyAsync(item)) return;
                }
                finally { card.IsEnabled = true; }
                bool stillSelected = selectionVersion == _catalogSelectionVersion && clickedVersion == _catalogRenderVersion && ReferenceEquals(outfitBeforeDownload, _history.Current);
                if (_catalogClosed) return;
                Render();
                if (!stillSelected) return;
            }
            Wear(item);
        };
        RefreshCatalogCard(card, item);
        card.PointerEntered += (_, _) => RefreshCatalogCard(card, item);
        card.PointerExited += (_, _) => RefreshCatalogCard(card, item);
        page.Panel.Children.Add(card);
    }

    private void AddCatalogActionCard(string title, EventHandler<RoutedEventArgs> action)
    {
        CatalogEmptyState.IsVisible = false;
        var button = new Button {
            Content = new TextBlock { Text = title, TextWrapping = Avalonia.Media.TextWrapping.Wrap, TextAlignment = Avalonia.Media.TextAlignment.Center },
            Width = ItemsPanel.ItemWidth - 8, Height = ItemsPanel.ItemHeight - 8, Margin = new Thickness(4),
            Padding = new Thickness(8), CornerRadius = new CornerRadius(12),
            Background = Brush("#F4F5F7"), BorderBrush = Brush("#B3BBC8"),
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center
        };
        button.Click += action;
        ItemsPanel.Children.Add(button);
    }

    private void RefreshCatalogCard(Border card, Garment item)
    {
        bool equipped = _equipped.TryGetValue(item.Part, out var active) && active.Id == item.Id;
        bool hovered = card.IsPointerOver;
        card.Background = Brush(equipped ? "#EEF2F7" : hovered ? "#F8FAFC" : "#FFFFFF");
        card.BorderBrush = Brush(equipped ? "#252A34" : hovered ? "#CBD5E1" : "#E6E9F0");
        card.BorderThickness = new Thickness(equipped ? 2 : 1);
        card.BoxShadow = hovered ? HoverShadow : CardShadow;
        if (card.Tag is Button star)
        {
            bool fav = _favorites.Contains(item.Id);
            star.Opacity = fav ? 1.0 : hovered ? 0.85 : 0.0;
        }
    }

    // Large 100x150 front sprite pipeline adapted from the verified WPF renderer.
    private Bitmap? RenderMainPreview()
    {
        if (_showSmallDirection) return RenderActor();
        using var surface = SKSurface.Create(new SKImageInfo(100, 150, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface == null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        void Draw(string? path, bool whiteMask = false)
        {
            // GetCachedRenderBitmap opens virtual assets and handles missing layers.
            if (string.IsNullOrEmpty(path)) return;
            var bitmap = GetCachedRenderBitmap(path);
            if (bitmap == null) return;
            using var paint = new SKPaint { IsAntialias = false };
            if (bitmap.Width == 100 && bitmap.Height == 150)
                WhiteMaskCompositor.Draw(canvas, bitmap, new SKRect(0, 0, 100, 150), paint, whiteMask);
            else if (bitmap.Width == 40 && bitmap.Height == 60)
            {
#pragma warning disable CS0618
                paint.FilterQuality = SKFilterQuality.None;
#pragma warning restore CS0618
                WhiteMaskCompositor.Draw(canvas, bitmap, new SKRect(0, 0, 100, 150), paint, whiteMask);
            }
        }
        string? Costume(string part, string region)
        {
            int slot = Array.IndexOf(WearParts, part);
            if (slot < 0 || RenderState.Slots[slot] <= 0) return null;
            if (region != "head_back" && region != "wing_mask")
            {
                var dynamicFrame = FindDynamicFrame(slot);
                if (dynamicFrame != null) return dynamicFrame;
            }
            if (region.StartsWith("head_") && (Meta(part)?.useMask ?? false))
            {
                var masked = FindCostumeFile(slot, region + "_masked.png");
                if (masked != null) return masked;
            }
            var staticLayer = FindCostumeFile(slot, region + ".png");
            if (staticLayer != null) return staticLayer;
            // Existing official caches may contain only dir*_head.png for compact 160x60 H5 symbols.
            if (region == "head_front") return FindCostumeFile(slot, "dir3_head.png");
            if (region == "head_back") return FindCostumeFile(slot, "dir7_head.png");
            return null;
        }
        bool suit = RenderState.Slots[0] > 0;
        bool suitHead = suit && (Meta("cset")?.coverHead ?? false);
        bool hairHead = Meta("hair")?.coverHead ?? false;
        string sex = RenderState.Sex == 1 ? "m" : "f";
        if (!suitHead) Draw(Costume("hair", "head_back"));
        Draw(Costume("wing", "body"));
        if ((HasStudioDraft && _studioPart == "cset") || (!suit && (RenderState.Slots[2] == 0 || (Meta("clot")?.displaytemplate ?? false))))
            Draw(ResourceLocator.AssetPath("ActorBase", "model_" + sex + "body.png"));
        if ((HasStudioDraft && _studioPart == "cset") || (!suit && (RenderState.Slots[3] == 0 || (Meta("pant")?.displaytemplate ?? false))))
            Draw(ResourceLocator.AssetPath("ActorBase", "model_" + sex + "leg.png"));
        Draw(ResourceLocator.AssetPath("ActorBase", "model_" + sex + "head.png"));
        var face = CustomFaceStore.IsCustom(RenderState.FaceType)
            ? CustomFaceStore.FileFor(CustomFacesRoot, RenderState.FaceType, "large.png")
            : ResourceLocator.AssetPath("FaceLooks", RenderState.FaceType.ToString("000") + "_" + sex + ".png");
        Draw(File.Exists(face) ? face : ResourceLocator.AssetPath("ActorBase", "face_default_" + sex + ".png"));
        if (!suit)
        {
            Draw(Costume("pant", "body"));
            Draw(Costume("clot", "body"), Meta("clot")?.useMask == true);
            Draw(Costume("coat", "body"), Meta("coat")?.useMask == true);
        }
        Draw(Costume("bear", "head_front"));
        Draw(Costume("glas", "head_front"));
        if (suit) Draw(Costume("cset", "body"), Meta("cset")?.useMask == true && FindDynamicFrame(0) == null);
        if (!suitHead) Draw(Costume("hair", "head_front"));
        Draw(Costume("mask", "head_front"));
        if (!suitHead && !hairHead) Draw(Costume("hats", "head_front"));
        if (!suit) Draw(Costume("wing", "wing_mask"));
        using var snapshot = surface.Snapshot();
        using var pixels = snapshot.PeekPixels();
        return new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul,
            pixels.GetPixels(), new PixelSize(100, 150), new Vector(96, 96), pixels.RowBytes);
    }
    // Port of the original WPF DirectionCompositeRenderer / ActorRenderLayer ordering.
    // Keeps the 40x60 pixel-art canvas and H5 white-to-transparent pass.
    private Bitmap? RenderActor()
    {
        int direction = _previewDirection;
        var state = RenderState;
        using var surface = SKSurface.Create(new SKImageInfo(40, 60, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface == null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        void Draw(string? path)
        {
            // Directional sprites use the same packed-resource URI as the large preview.
            if (string.IsNullOrWhiteSpace(path) || !ResourcePaths.AssetExists(path)) return;
            var bitmap = GetCachedRenderBitmap(path);
            if (bitmap == null || bitmap.Width != 40 || bitmap.Height != 60) return;
            using var paint = new SKPaint { IsAntialias = false };
            canvas.DrawBitmap(bitmap, 0, 0, paint);
        }

        string Base(string layer)
        {
            if (HasStudioActorPose) {
                string posed = Path.Combine(Path.GetDirectoryName(_studioDraft!.Path)!, "actor_dir" + direction + "_" + layer + ".png");
                if (File.Exists(posed)) return posed;
            }
            if (layer == "head" && !CustomFaceStore.IsCustom(state.FaceType) && (direction == 3 || direction == 5))
            {
                var face = ResourceLocator.AssetPath("FaceLooksDirectional",
                    state.FaceType.ToString("000") + "_dir" + direction + ".png");
                if (File.Exists(face)) return face;
            }
            return ResourceLocator.AssetPath("ActorDirections", "dir" + direction + "_" + layer + ".png");
        }

        string? Costume(string part, string layer)
        {
            int slot = Array.IndexOf(WearParts, part);
            if (slot < 0) return null;
            if ((slot == 0 && layer == "body") || (slot != 0 && layer == "head"))
            {
                var dynamicLayer = FindDynamicFrame(slot, layer);
                if (dynamicLayer != null) return dynamicLayer;
            }
            return FindCostumeFile(slot, "dir" + direction + "_" + layer + ".png");
        }

        bool suit = state.Slots[0] > 0;
        var suitMeta = Meta("cset");
        var hairMeta = Meta("hair");
        bool suitCoversHead = suit && (suitMeta?.coverHead ?? false);
        bool hairCoversHead = (!suit || !suitCoversHead) && (hairMeta?.coverHead ?? false);
        bool showHat = !suitCoversHead && !hairCoversHead && state.Slots[5] > 0;
        var hatMeta = Meta("hats");
        bool deferHat = showHat && (hatMeta == null || !hatMeta.useMask);
        string? hatFile = showHat ? Costume("hats", "head") : null;

        bool hasDynamicSuitFrame = false;
        if (suit && suitMeta != null && !string.IsNullOrWhiteSpace(suitMeta.motionName))
        {
            foreach (string prefix in CostumePrefixes(0))
            {
                string code = prefix + "_cset" + state.Slots[0].ToString("000");
                if (File.Exists(Path.Combine(Original, "Assets", "Dynamic", code, "00.png")))
                { hasDynamicSuitFrame = true; break; }
            }
        }

        bool needsFinalMask =
            (suit && (suitMeta?.useMask ?? false) && !hasDynamicSuitFrame) ||
            (!suit && ((Meta("clot")?.useMask ?? false) || (Meta("coat")?.useMask ?? false))) ||
            (showHat && (hatMeta?.useMask ?? false));

        void DrawHeadSprites()
        {
            Draw(Costume("bear", "head"));
            if (suitCoversHead)
            {
                Draw(Costume("cset", "head"));
                return;
            }
            Draw(Costume("hair", "head"));
            Draw(Costume("mask", "head"));
        }

        void DrawBodyCostumes()
        {
            if (suit)
            {
                Draw(Costume("cset", "leg"));
                Draw(Costume("cset", "body"));
            }
            else
            {
                Draw(Costume("pant", "leg"));
                Draw(Costume("clot", "body"));
                Draw(Costume("coat", "body"));
            }
        }

        void DrawArmCostumes()
        {
            if (suit) Draw(Costume("cset", "arm"));
            else
            {
                Draw(Costume("clot", "arm"));
                Draw(Costume("coat", "arm"));
            }
        }

        // The original H5 renderer uses items for directions 3/5 and items2 for 1/7.
        if (direction == 3 || direction == 5)
        {
            Draw(Costume("wing", "wing"));
            Draw(Base("head"));
            if (CustomFaceStore.IsCustom(state.FaceType)) Draw(CustomFaceStore.FileFor(CustomFacesRoot, state.FaceType, $"small{direction}.png"));
            Draw(Costume("glas", "head"));
            DrawHeadSprites();
            Draw(Base("body"));
            Draw(Base("leg"));
            DrawBodyCostumes();
            Draw(Base("arm"));
            DrawArmCostumes();
            if (showHat && !deferHat) Draw(hatFile);
        }
        else
        {
            Draw(Base("head"));
            Draw(Base("body"));
            Draw(Base("leg"));
            DrawBodyCostumes();
            Draw(Base("arm"));
            DrawArmCostumes();
            Draw(Costume("wing", "wing"));
            DrawHeadSprites();
            if (showHat && !deferHat) Draw(hatFile);
        }

        // H5 changes fully opaque white pixels to transparent before drawing deferred hats.
        if (needsFinalMask || deferHat)
        {
            using var snapshot = surface.Snapshot();
            using var bitmap = SKBitmap.FromImage(snapshot);
            if (needsFinalMask)
            {
                for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Alpha == 255 && pixel.Red == 255 && pixel.Green == 255 && pixel.Blue == 255)
                        bitmap.SetPixel(x, y, SKColors.Transparent);
                }
            }
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { IsAntialias = false };
            canvas.DrawBitmap(bitmap, 0, 0, paint);
            if (deferHat) Draw(hatFile);
        }

        using var finalImage = surface.Snapshot();
        using var encoded = finalImage.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(encoded.ToArray());
        return new Bitmap(stream);
    }
    private void UpdateActor()
    {
        UpdateDirectionThumbnails();
        SetActorImageSource(RenderMainPreview());
        _statusTimer.Stop();
        UpdateOutfitSummary();
        UpdateRelatedPartsPanel();
        ActorLabel.Text = (_lastSelected?.Name ?? "基础角色") + (_showSmallDirection ? " · 方向" + _previewDirection : " · 正面");
        if (_wardrobeMode || _relatedMode) Render();
        else foreach (var pair in _visibleCatalogCards) RefreshCatalogCard(pair.Key, pair.Value);
    }

    private void UpdateOutfitSummary()
    {
        if (OutfitStatus == null) return;
        OutfitStatus.Text = _wardrobeMode ? "点击搭配试穿 · 右键管理衣柜" : _relatedMode ? "点击套装试穿" : _equipped.Count == 0 ? "点击服装试穿 · 右键导入工作台" :
            $"已穿戴 {_equipped.Count} 件 · 再次点击可脱下";
        if (CatalogStatusText != null) CatalogStatusText.Text = OutfitStatus.Text;
    }

    private void ShowStatus(string text)
    {
        if (OutfitStatus == null) return;
        OutfitStatus.Text = text;
        if (CatalogStatusText != null) CatalogStatusText.Text = text;
        _statusTimer.Stop();
        _statusTimer.Start();
    }
    private void RefreshHistoryButtons()
    {
        if (UndoButton != null) UndoButton.IsEnabled = _history.CanUndo;
        // Redo history remains internal; its former toolbar slot is now PNG export.
    }
    private void ApplyOutfit(OutfitState next)
    {
        if (next.Slots[0] != 0)
            foreach (int i in new[] {2,3,4}) { next.Slots[i]=0; next.CostumeSexes[i]=0; }
        if (_history.Apply(next)) RestoreOutfit();
    }
    private ILookup<(string Part, int Serial), Garment>? _garmentsBySlot;

    private Dictionary<string, Garment> ResolveEquipped(OutfitState state)
    {
        var result = new Dictionary<string, Garment>();
        for (int i = 0; i < 10; i++)
        {
            if (state.Slots[i] == 0) continue;
            _garmentsBySlot ??= _all.ToLookup(x => (x.Part, x.Serial));
            var candidates = _garmentsBySlot[(WearParts[i], state.Slots[i])];
            var found = candidates.FirstOrDefault(x => x.Sex == state.CostumeSexes[i]);
            // Older wardrobe records may not have variant metadata. Resolve them
            // deterministically rather than allowing the wearer model to change the garment.
            if (found == null && state.CostumeSexes[i] == 0)
                found = candidates.OrderBy(x => x.Sex).ThenBy(x => x.Id).FirstOrDefault();
            if (found != null) result[WearParts[i]] = found;
        }
        return result;
    }

    private void RestoreOutfit()
    {
        _equipped.Clear();
        foreach (var pair in ResolveEquipped(_history.Current)) _equipped[pair.Key] = pair.Value;
        RefreshActorChoiceLabels();
        _lastSelected = null;
        RefreshHistoryButtons();
        UpdateActor();
    }
    private void RefreshActorChoiceLabels()
    {
        _syncingActorChoices = true;
        try
        {
            RefreshSexButtons();
            UpdateFaceLibraryButton();
        }
        finally
        {
            _syncingActorChoices = false;
        }
    }
    private readonly Dictionary<string, Bitmap> _facePreviewBitmaps = new(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, string> FaceNames = LoadFaceNames();

    private static IReadOnlyDictionary<string, string> LoadFaceNames()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "data", "facelook_names.json");
        if (File.Exists(path))
        {
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
                       ?? new Dictionary<string, string>();
            }
            catch (IOException) { }
            catch (JsonException) { }
        }
        return new Dictionary<string, string>();
    }

    private void MaleSexButton_Click(object? sender, RoutedEventArgs e) => SetActorSex(1);
    private void FemaleSexButton_Click(object? sender, RoutedEventArgs e) => SetActorSex(2);

    private void SetActorSex(int sex)
    {
        if (_syncingActorChoices || _history.Current.Sex == sex) return;
        var next = _history.Current.Clone();
        next.Sex = sex;
        ApplyOutfit(next);
    }

    private void RefreshSexButtons()
    {
        if (MaleSexButton is null || FemaleSexButton is null) return;
        bool male = _history.Current.Sex == 1;
        MaleSexButton.Background = Brush(male ? "#E9EDF3" : "#FFFFFF");
        FemaleSexButton.Background = Brush(male ? "#FFFFFF" : "#E9EDF3");
        MaleSexButton.BorderBrush = Brush(male ? "#A7B2C2" : "#E1E5EC");
        FemaleSexButton.BorderBrush = Brush(male ? "#E1E5EC" : "#A7B2C2");
        MaleSexIcon.Opacity = male ? 1.0 : 0.32;
        FemaleSexIcon.Opacity = male ? 0.32 : 1.0;
    }
    private void UndoOutfit_Click(object? sender, RoutedEventArgs e){if(_history.Undo())RestoreOutfit();}
    private void RedoOutfit_Click(object? sender, RoutedEventArgs e){if(_history.Redo())RestoreOutfit();}
    private void Wear(Garment item)
    {
        int index=Array.IndexOf(WearParts,item.Part);
        if(index<0)return;
        var next=_history.Current.Clone();
        if(next.Slots[index]==item.Serial && next.CostumeSexes[index]==item.Sex)
        {next.Slots[index]=0;next.CostumeSexes[index]=0;}
        else
        {
            if(index==0)foreach(var conflict in new[]{2,3,4}){next.Slots[conflict]=0;next.CostumeSexes[conflict]=0;}
            if(index is 2 or 3 or 4){next.Slots[0]=0;next.CostumeSexes[0]=0;}
            next.Slots[index]=item.Serial;next.CostumeSexes[index]=item.Sex;
        }
        ApplyOutfit(next);
        _lastSelected=_equipped.TryGetValue(item.Part,out var chosen)?chosen:null;
        ActorLabel.Text = (_lastSelected?.Name ?? "基础角色") + (_showSmallDirection ? " · 方向" + _previewDirection : " · 正面");
    }
    private void UpdateDirectionThumbnails()
    {
        UpdateDirectionSelection();
        int saved = _previewDirection;
        var views = new[] { Direction1, Direction3, Direction5, Direction7 };
        var directions = new[] { 1, 3, 5, 7 };
        var retired = new List<Bitmap>();
        try
        {
            for (int i = 0; i < directions.Length; i++)
            {
                _previewDirection = directions[i];
                var next = RenderActor();
                if (views[i].Source is Bitmap old && !ReferenceEquals(old, next))
                    retired.Add(old);
                views[i].Source = next;
            }
        }
        finally
        {
            _previewDirection = saved;
        }
        if (retired.Count > 0)
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var old in retired) old.Dispose();
            }, DispatcherPriority.ApplicationIdle);
    }
    private void SetActorPreviewMode(bool small, int direction)
    {
        _previewDirection = direction;
        _showSmallDirection = small;
        UpdateDirectionSelection();
        SetActorImageSource(RenderMainPreview());
        ActorLabel.Text = (_lastSelected?.Name ?? "基础角色") + (small ? " · 方向" + direction : " · 正面");
    }

    private void MainPreview_Click(object? sender, RoutedEventArgs e) => SetActorPreviewMode(false, _previewDirection);
    private void Direction_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !int.TryParse(button.Tag?.ToString(), out int direction)) return;
        if (direction != 1 && direction != 3 && direction != 5 && direction != 7) return;
        SetActorPreviewMode(!(_showSmallDirection && _previewDirection == direction), direction);
    }
    private void DragWindow(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // Only the dedicated title surface routes here; menus and buttons are separate.
        e.Handled = true;
        if (e.ClickCount == 2) MaximizeWindow(sender, new RoutedEventArgs());
        else BeginMoveDrag(e);
    }
    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();
    private void MinimizeWindow(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeWindow(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void AllNav_Click(object? sender, RoutedEventArgs e)
    {
        HideStudioInline();
        SetPreviewStage(false);
        _showFavorites = false;
        _diyMode = false;
        _wardrobeMode = false;
        _relatedMode = false;
        SearchBox.Text = "";
        UpdateCatalogMode();
        _category = Labels[0];
        _page = 0;
        DrawCategories();
        Render();
        UpdateNavState();
    }
    private void FavoritesNav_Click(object? sender, RoutedEventArgs e)
    {
        HideStudioInline();
        SetPreviewStage(false);
        _showFavorites = true;
        _diyMode = false;
        _wardrobeMode = false;
        _relatedMode = false;
        SearchBox.Text = "";
        UpdateCatalogMode();
        _category = Labels[0];
        _page = 0;
        DrawCategories();
        Render();
        UpdateNavState();
    }

    private void DiyNav_Click(object? sender, RoutedEventArgs e)
    {
        HideStudioInline();
        SetPreviewStage(false);
        _diyMode = true;

        _showFavorites = false;
        _wardrobeMode = false;
        _relatedMode = false;
        _page = 0;
        _category = Labels[0];
        SearchBox.Text = "";
        UpdateCatalogMode();
        DrawCategories();
        Render();
        UpdateNavState();
    }
    private void UpdateNavState()
    {
        UpdateOutfitSummary();
        if (NavAll == null || NavFavorites == null || NavDiy == null || NavWardrobe == null || NavRelated == null) return;
        var active = _studioUiState.StudioMode ? NavDiyStudio : _relatedMode ? NavRelated : _wardrobeMode ? NavWardrobe : _diyMode ? NavDiy : _showFavorites ? NavFavorites : NavAll;
        foreach (var button in new[] { NavAll, NavFavorites, NavDiy, NavDiyStudio, NavWardrobe, NavRelated })
        {
            bool selected = ReferenceEquals(button, active);
            button.Background = Brush(selected ? "#252A34" : "Transparent");
            button.Foreground = Brush(selected ? "#FFFFFF" : "#454B56");
            button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            button.BorderThickness = new Thickness(0);
        }
    }

    private void SetPreviewStage(bool enabled)
    {
        if (!enabled && !_previewStageMode && CatalogPanel.IsVisible) return;
        // Sidebar navigation must not reset zoom or pan.
        if (enabled && !_previewStageMode)
        {
            _actorPan.X = 0;
            _actorPan.Y = 0;
            _actorZoom = 100;
        }
        _previewStageMode = enabled;
        if (CatalogPanel != null) CatalogPanel.IsVisible = !enabled;
        if (MainColumns != null)
        {
            _applyingStudioLayout = true;
            MainColumns.ColumnDefinitions[0].Width = enabled ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            MainColumns.ColumnDefinitions[0].MinWidth = 0;
            MainColumns.ColumnDefinitions[2].MinWidth = 0;
            MainColumns.ColumnDefinitions[2].MaxWidth = double.PositiveInfinity;
            MainColumns.ColumnDefinitions[2].Width = enabled ? new GridLength(1, GridUnitType.Star) : new GridLength(296);
            MainColumns.ColumnDefinitions[1].Width = new GridLength(enabled ? 0 : 24);
            StudioInspectorSplitter.IsVisible = false;
            _applyingStudioLayout = false;
        }
        if (InspectorPanel != null)
        {
            InspectorPanel.Width = enabled ? 640 : double.NaN;
            InspectorPanel.HorizontalAlignment = enabled ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Stretch;
            InspectorPanel.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        }
        UpdatePreviewStageMetrics();
        UpdateNavState();
    }

    private void UpdatePreviewStageMetrics()
    {
        if (PreviewStageBorder == null) return;
        if (_studioUiState.StudioMode)
        {
            if (IsStudioPreviewFloating)
            {
                PreviewStageBorder.Height = double.NaN;
                var viewport = ActorViewport.Bounds;
                if (viewport.Width > 0 && viewport.Height > 0)
                    _actorBaseHeight = Math.Max(48, Math.Min(viewport.Height - 16, (viewport.Width - 16) * 1.5));
            }
            else
            {
                double height = Bounds.Height < 740 ? 160 : 192;
                PreviewStageBorder.Height = height;
                _actorBaseHeight = height - 24;
            }
            _actorBaseWidth = Math.Round(_actorBaseHeight * 2.0 / 3.0);
        }
        else if (!_previewStageMode)
        {
            double height = Math.Clamp(Bounds.Height - 564, 192, 440);
            PreviewStageBorder.Height = height;
            _actorBaseHeight = Math.Min(240, height - 24);
            _actorBaseWidth = Math.Round(_actorBaseHeight * 2.0 / 3.0);
        }
        else
        {
            double height = Math.Clamp(Bounds.Height - 355, 260, 620);
            PreviewStageBorder.Height = height;
            _actorBaseHeight = Math.Max(180, height - 20);
            _actorBaseWidth = Math.Round(_actorBaseHeight * 164.0 / 245.0);
        }
        SetActorZoom(_actorZoom);
    }

    private void Window_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (ShowUnavailableResourcesButton != null)
        {
            bool compact = Bounds.Width < 1200;
            Grid.SetRow(ShowUnavailableResourcesButton, compact ? 1 : 0);
            Grid.SetColumn(ShowUnavailableResourcesButton, compact ? 0 : 4);
            Grid.SetColumnSpan(ShowUnavailableResourcesButton, compact ? 4 : 1);
        }
        UpdatePreviewStageMetrics();
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_studioUiState.StudioMode)
        {
            // Host controls can hold focus while an editor document is open.
            // Native-canvas key events still follow the editor's command path.
            if (IsYeGuoNativeCanvasMode && _studioNativeDocument != null &&
                e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (e.Key == Key.Z && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    RunYeGuoNativeHistory("undo");
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Y || (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
                {
                    RunYeGuoNativeHistory("redo");
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.S)
                {
                    SaveYeGuoNativeDocument();
                    if (_studioBridge?.Read()?.Dirty == true)
                        _ = StudioCommandAsync("save");
                    e.Handled = true;
                    return;
                }
            }
            HandleStudioCloseShortcut(e);
            return;
        }
        bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (control && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        // Esc must always exit the full-preview stage, even if the hidden search box retained focus.
        if (e.Key == Key.Escape && _previewStageMode)
        {
            SetPreviewStage(false);
            UpdateNavState();
            e.Handled = true;
            return;
        }

        // Keep native editing and dropdown navigation; otherwise ←/→ would change catalog pages
        // while the user is choosing gender, face, or editing the wardrobe name.
        if (e.Source is ComboBox or ComboBoxItem) return;
        if (e.Source is TextBox textBox)
        {
            if (e.Key == Key.Enter && ReferenceEquals(textBox, SearchBox))
            {
                if (_catalogSearchTimer.IsEnabled) Render();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape && ReferenceEquals(textBox, SearchBox) && !string.IsNullOrEmpty(SearchBox.Text))
            {
                SearchBox.Text = "";
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(SearchBox.Text))
                SearchBox.Text = "";
            else
                Focus();
            e.Handled = true;
            return;
        }
        if (control && e.Key == Key.Z && !shift)
        {
            if (_history.Undo()) RestoreOutfit();
            e.Handled = true;
            return;
        }
        if (control && ((e.Key == Key.Y) || (e.Key == Key.Z && shift)))
        {
            if (_history.Redo()) RestoreOutfit();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Left)
        {
            Previous_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            Next_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void CatalogViewport_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not ScrollViewer viewport) return;
        int columns = Math.Max(1, (int)Math.Floor((viewport.Bounds.Width + 0.1) / ((_wardrobeMode || _relatedMode) ? WardrobeTileWidth : TileWidth)));
        int rows = Math.Max(1, (int)Math.Floor((viewport.Bounds.Height - 8) / ((_wardrobeMode || _relatedMode) ? WardrobeTileHeight : TileHeight)));
        int capacity = columns * rows;
        if (!_wardrobeMode && !_relatedMode) _catalogCapacity = capacity;
        else _outfitCapacity = capacity;
        if (_pageSize == capacity) return;
        // Keep the user's approximate position when a resize changes the page size.
        int firstItem = _page * _pageSize;
        _pageSize = capacity;
        _page = firstItem / _pageSize;
        if (_catalogInitialized) ScheduleCatalogViewportRender();
    }

    private void ScheduleCatalogViewportRender()
    {
        if (!_catalogInitialized || _catalogClosed || _catalogViewportRenderQueued) return;
        _catalogViewportRenderQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _catalogViewportRenderQueued = false;
            if (_catalogClosed) return;
            Render();
            if (_initialCatalogRendered) return;
            _initialCatalogRendered = true;
            StartupProgress.Mark("main catalog ready");
            StartupProgress.Complete();
            RefreshSoftwareUpdateBadge();
            Dispatcher.UIThread.Post(async () =>
            {
                var state = await SoftwareUpdateService.UpdateAsync(false);
                if (!_catalogClosed)
                {
                    SoftwareUpdateDot.IsVisible = SoftwareUpdateService.IsAvailable(state);
                    if (SoftwareUpdateService.IsPrepared(state))
                        ShowStatus($"YeGuo P {state.Latest} 已就绪，退出后自动更新。");
                    else if (state.Stage == SoftwareUpdateService.Phase.Failed)
                        ShowStatus("软件更新暂时失败，可在设置中重试。");
                }
            }, DispatcherPriority.ApplicationIdle);
            Dispatcher.UIThread.Post(() => _ = CheckResourcesAtStartupAsync(), DispatcherPriority.ApplicationIdle);
        }, DispatcherPriority.Loaded);
    }

    private string _renderedSearch = "";
    private void Search_Changed(object? sender, TextChangedEventArgs e)
    {
        _catalogSearchTimer.Stop();
        if ((SearchBox.Text ?? "") == _renderedSearch) return;
        _page = 0;
        _catalogSearchTimer.Start();
    }
    private void ClearCatalogSearch_Click(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
        Render();
    }
    private void PageJumpInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (int.TryParse(PageJumpInput.Text?.Trim(), out int requested) && requested >= 1)
        {
            _page = Math.Clamp(requested, 1, _totalPages) - 1;
            Render();
        }
        else
        {
            PageJumpInput.Text = (_page + 1).ToString();
        }
        PageJumpInput.SelectAll();
    }
    private void Previous_Click(object? sender, RoutedEventArgs e) { if (_catalogSearchTimer.IsEnabled) { Render(); return; } if (_page > 0) { _page--; Render(); } }
    private void Next_Click(object? sender, RoutedEventArgs e) { if (_catalogSearchTimer.IsEnabled) { Render(); return; } if (_page + 1 < _totalPages) { _page++; Render(); } }
    private void Remove_Click(object? sender, RoutedEventArgs e) { var next=_history.Current.Clone(); next.Slots=new int[10];next.CostumeSexes=new int[10];ApplyOutfit(next); }
    private void ToggleFavorite(Garment item)
    {
        if (!_favorites.Add(item.Id)) _favorites.Remove(item.Id);
        SaveFavorites();
        ShowStatus(_favorites.Contains(item.Id) ? "已加入收藏" : "已取消收藏");
        Render();
    }

    private async void ExportPreview_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage == null)
            {
                ShowStatus("当前平台不支持导出文件。");
                return;
            }
            var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "导出当前角色预览",
                SuggestedFileName = "我的穿搭.png",
                DefaultExtension = "png",
                FileTypeChoices = new[]
                {
                    new Avalonia.Platform.Storage.FilePickerFileType("PNG 图片") { Patterns = new[] { "*.png" } }
                }
            });
            if (file == null) return;
            using var preview = RenderMainPreview();
            if (preview == null)
            {
                ShowStatus("导出失败：预览图尚未生成。");
                return;
            }
            await using var stream = await file.OpenWriteAsync();
            preview.Save(stream, PngBitmapEncoderOptions.Default);
            await stream.FlushAsync();
            ShowStatus("角色预览已导出为 PNG。");
        }
        catch (Exception ex)
        {
            ShowStatus("导出失败：" + ex.Message);
        }
    }
    private readonly TranslateTransform _actorPan = new();
    private double _actorZoom = 100;
    private double _actorBaseWidth = 160;
    private double _actorBaseHeight = 240;
    private bool _actorDragging;
    private Point _actorDragStart;
    private double _actorDragOriginX;
    private double _actorDragOriginY;

    private void SetActorZoom(double value)
    {
        _actorZoom = Math.Clamp(value, 60, 200);
        ActorImage.Width = _actorBaseWidth * _actorZoom / 100;
        ActorImage.Height = _actorBaseHeight * _actorZoom / 100;
        ActorImage.RenderTransform = _actorPan;
    }

    private void ActorViewport_Wheel(object? sender, Avalonia.Input.PointerWheelEventArgs e)
    {
        SetActorZoom(_actorZoom + e.Delta.Y * 10);
        e.Handled = true;
    }

    private void ResetActorView_Click(object? sender, RoutedEventArgs e)
    {
        if (_showSmallDirection) SetActorPreviewMode(false, _previewDirection);
        _actorDragging = false;
        _actorPan.X = 0;
        _actorPan.Y = 0;
        SetActorZoom(100);
    }

    private void ActorViewport_Pressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (ActorViewport == null || !e.GetCurrentPoint(ActorViewport).Properties.IsLeftButtonPressed) return;
        _actorDragging = true;
        _actorDragStart = e.GetPosition(ActorViewport);
        _actorDragOriginX = _actorPan.X;
        _actorDragOriginY = _actorPan.Y;
        e.Pointer.Capture(ActorViewport);
        e.Handled = true;
    }

    private void ActorViewport_Moved(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (!_actorDragging || ActorViewport == null) return;
        var delta = e.GetPosition(ActorViewport) - _actorDragStart;
        _actorPan.X = _actorDragOriginX + delta.X;
        _actorPan.Y = _actorDragOriginY + delta.Y;
        e.Handled = true;
    }

    private void ActorViewport_Released(object? sender, Avalonia.Input.PointerReleasedEventArgs e)
    {
        if (!_actorDragging) return;
        _actorDragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void ActorViewport_CaptureLost(object? sender, Avalonia.Input.PointerCaptureLostEventArgs e)
        => _actorDragging = false;
    private void SetBlueprintFeedback(string message, bool error = false)
    {
        BlueprintFeedback.Text = message;
        BlueprintFeedback.Foreground = Brush(error ? "#B54744" : "#547060");
        BlueprintFeedback.IsVisible = true;
    }

    private async void BlueprintCopy_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                SetBlueprintFeedback("当前环境无法访问剪贴板。", true);
                return;
            }

            var share = _history.Current.Clone();
            for (int slot = 0; slot < WearParts.Length; slot++)
                if (_equipped.TryGetValue(WearParts[slot], out var garment))
                    share.CostumeSexes[slot] = garment.Sex;
            var matchingOutfit = _wardrobeStore.List().FirstOrDefault(x => x.Slots.SequenceEqual(share.Slots) && x.CostumeSexes.SequenceEqual(share.CostumeSexes));
            var outfitName = _relatedMode && _selectedRelatedOutfit != null
                ? GetRelatedDisplayName(_selectedRelatedOutfit.Name)
                : matchingOutfit?.Name ?? "未命名穿搭";
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, BlueprintCodec.FormatNamedShare(outfitName, share));
            SetBlueprintFeedback("已复制椰果暗号。");
        }
        catch (Exception ex)
        {
            SetBlueprintFeedback("复制失败：" + ex.Message, true);
        }
    }

    private async void BlueprintPaste_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                SetBlueprintFeedback("当前环境无法访问剪贴板。", true);
                return;
            }

            using var clipboardData = await clipboard.TryGetDataAsync();
            var text = clipboardData is null ? null : await Avalonia.Input.AsyncDataTransferExtensions.TryGetTextAsync(clipboardData);
            if (!BlueprintCodec.TryParse(text ?? string.Empty, out var slots, out var variants))
            {
                SetBlueprintFeedback("蓝图无效、损坏或版本不受支持。", true);
                return;
            }

            bool legacy = variants == null;
            variants ??= new int[10];
            bool ambiguous = false;
            for (int slot = 0; slot < slots.Length; slot++)
            {
                if (slots[slot] == 0) continue;
                var candidates = _all.Where(g => g.Part == WearParts[slot] && g.Serial == slots[slot])
                    .OrderBy(g => g.Sex).ThenBy(g => g.Id).ToList();
                if (legacy)
                {
                    // Old codes lack variant data. Shared > male > female is
                    // deterministic, independent of the currently selected model.
                    if (candidates.Count > 0) variants[slot] = candidates[0].Sex;
                    ambiguous |= candidates.Select(g => g.Sex).Distinct().Count() > 1;
                }
                else if (candidates.Count > 0 && !candidates.Any(g => g.Sex == variants[slot]))
                {
                    SetBlueprintFeedback("蓝图指定的素材版本不在当前索引中；为避免错误匹配，未应用蓝图。", true);
                    return;
                }
            }
            var next = _history.Current.Clone();
            next.Slots = slots;
            next.CostumeSexes = variants;
            ApplyOutfit(next);
            SetBlueprintFeedback(ambiguous
                ? "旧蓝图未记录素材版本，已按固定顺序匹配；建议重新复制新暗号。"
                : "已应用蓝图，可继续换装或撤销。");
        }
        catch (Exception ex)
        {
            SetBlueprintFeedback("粘贴失败：" + ex.Message, true);
        }
    }
    private async void ResourceCenter_Click(object? sender, RoutedEventArgs e)
    {
        var window = new ResourceCenterWindow();
        window.ResourceDataChanged += ReloadResourcesAfterChange;
        await window.ShowDialog(this);
    }

    private void ReloadResourcesAfterChange()
    {
        ClearRenderBitmapCache();
        _catalogThumbnailCache.Clear();
        _garmentsBySlot = null;
        _all.Clear();
        _filteredCatalogCache = null; _filteredCatalogCacheKey = null;
        _diyGarmentIds.Clear();
        _diyRenderMetadata.Clear();
        LoadGarments();
        LoadDiyGarments();
        PrepareRelatedOutfits();
        _meta.Clear();
        LoadRenderMetadata();
        _motionTiming.Clear();
        _dynamicFrameCache.Clear();
        LoadMotionTiming();
        DrawCategories();
        Render();
        RestoreOutfit();
    }

    private async Task CheckResourcesAtStartupAsync()
    {
        if (_startupResourceCheckStarted) return;
        _startupResourceCheckStarted = true;
        if (_catalogClosed) return;
        // Local preview repair is independent of server version checks and
        // runs only after the main catalog has opened.
        try
        {
            int repaired = await ResourceUpdateService.RepairCachedAnimationPreviewsAsync(
                ResourceUpdateService.LastSnapshot, new Progress<string>(text => { if (!_catalogClosed) ShowStatus(text); }),
                CancellationToken.None);
            if (_catalogClosed) return;
            if (repaired > 0) ReloadResourcesAfterChange();
        }
        catch (Exception ex) { CrashLog.Write("Animation preview migration", ex); }
        if (_catalogClosed) return;
        bool hadSnapshot = ResourceUpdateService.VerifiedSnapshot != null;

        try
        {
            StartupProgress.Mark("automatic resource check started");
            var progress = new Progress<string>(text => { if (!_catalogClosed) ShowStatus(text); });
            var result = await ResourceUpdateService.CheckAndUpdateAsync(
                true, progress, CancellationToken.None, automatic: true);
            try { File.Delete(ResourcePaths.LastResourceErrorFile); } catch { }
            if (!_catalogClosed && (result.CatalogChanged || result.RepairedPreviews > 0 || !hadSnapshot)) ReloadResourcesAfterChange();
            if (!_catalogClosed) ShowStatus(result.Message);
            StartupProgress.Mark(result.CatalogChanged ? "automatic resource audit completed" : "automatic resource version unchanged");
        }
        catch (Exception ex)
        {
            try
            {
                ResourcePaths.Ensure();
                File.WriteAllText(ResourcePaths.LastResourceErrorFile, ex.ToString());
            }
            catch { }
            if (!_catalogClosed) ShowStatus("官方资源核验暂时失败，请稍后重试；本地素材仍可使用。");
        }
    }

    private void RelatedNav_Click(object? sender, RoutedEventArgs e)
    {
        HideStudioInline();
        SetPreviewStage(false);
        if (!_relatedOutfitsLoaded && !_relatedLoading) PrepareRelatedOutfits();
        _relatedMode = true;
        _diyMode = false;
        _selectedRelatedOutfit = null;
        _wardrobeMode = false;
        _showFavorites = false;
        _page = 0;
        SearchBox.Text = "";
        UpdateCatalogMode();
        Render();
        UpdateNavState();
    }

    private static string GetRelatedDisplayName(string name)
    {
        // Strip only the generated component suffix; preserve parentheses that belong to the outfit name.
        int marker = name.LastIndexOf('（');
        if (marker >= 0 && name.EndsWith('）') &&
            name[(marker + 1)..^1].Contains(" + ", StringComparison.Ordinal))
            return name[..marker].Trim();
        return name;
    }

    private static string GetRelatedPartName(int slot) => slot switch
    {
        0 => "套装",
        1 => "发型",
        2 => "上衣",
        3 => "下装",
        4 => "外套",
        5 => "帽饰",
        6 => "胡子",
        7 => "眼部装饰",
        8 => "面饰",
        9 => "翅膀",
        _ => "其他部件"
    };

    private void UpdateRelatedPartsPanel()
    {
        if (WornDetailsItems is null) return;

        var state = _history.Current;
        int count = 0;
        WornDetailsItems.Children.Clear();
        WornDetailsItems.RowDefinitions.Clear();
        for (int slot = 0; slot < WearParts.Length && slot < state.Slots.Length; slot++)
        {
            int serial = state.Slots[slot];
            if (serial <= 0) continue;

            count++;
            string part = WearParts[slot];
            string name = _equipped.TryGetValue(part, out var garment)
                ? garment.Name
                : $"{GetRelatedPartName(slot)} #{serial}";

            var cell = new StackPanel
            {
                Spacing = 0,
                Margin = new Thickness(0),
                Background = Brush("#FFFFFF")
            };
            cell.Children.Add(new TextBlock
            {
                Text = GetRelatedPartName(slot),
                FontSize = 10,
                Foreground = Brush("#818795"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            cell.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 11,
                FontWeight = Avalonia.Media.FontWeight.Medium,
                Foreground = Brush("#303642"),
                TextTrimming = TextTrimming.CharacterEllipsis,

            });
            ToolTip.SetTip(cell, name);
            int index = count - 1;
            if (index % 2 == 0) WornDetailsItems.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetColumn(cell, index % 2);
            Grid.SetRow(cell, index / 2);
            WornDetailsItems.Children.Add(cell);
        }

        WornDetailsTitle.Text = $"详情 · {count}/10";
        WornDetailsEmpty.IsVisible = count == 0;

    }
    private WardrobeEntry BuildRelatedCard(RelatedOutfit outfit, int index)
    {
        var slots = new int[10];
        var sexes = new int[10];
        for (int i = 0; i < outfit.Slots.Length; i++)
        {
            slots[outfit.Slots[i]] = outfit.Serials[i];
            sexes[outfit.Slots[i]] = outfit.Sexes[i];
        }
        int sex = _history.Current.Sex;
        return new WardrobeEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = GetRelatedDisplayName(outfit.Name),
            Slots = slots,
            CostumeSexes = sexes,
            Sex = sex,
            FaceType = _history.Current.FaceType
        };
    }
    private void ApplyRelatedOutfit(RelatedOutfit selected)
    {
        var next = selected.ApplyTo(_history.Current, out int removedConflicts);
        _showSmallDirection = false;
        _previewDirection = 5;
        ApplyOutfit(next);
        _selectedRelatedOutfit = selected;
        UpdateRelatedPartsPanel();
        ShowStatus(removedConflicts > 0
            ? $"已补齐「{selected.Name}」，并自动脱下 {removedConflicts} 件冲突服装；可一次撤销。"
            : $"已补齐「{selected.Name}」，其他部位保持不变；可一次撤销。");
    }
    private void WardrobeNav_Click(object? sender, RoutedEventArgs e)
    {
        HideStudioInline();
        SetPreviewStage(false);
        _relatedMode = false;
        _selectedRelatedOutfit = null;
        _wardrobeMode = true;
        _diyMode = false;
        _selectedWardrobeId = null;
        _showFavorites = false;
        _page = 0;
        SearchBox.Text = "";
        UpdateCatalogMode();
        Render();
        UpdateNavState();
    }

    private int _catalogCapacity, _outfitCapacity;
    private void UpdateCatalogMode()
    {
        CatalogTitle.Text = _relatedMode ? "套装搭配" : _wardrobeMode ? "我的衣柜" : _diyMode ? "自制服装" : "服装图鉴";
        UpdateRelatedPartsPanel();
        CatalogHint.Text = _relatedMode ? "点击搭配卡片补齐对应部位，其他已穿戴服装尽量保留" : _wardrobeMode ? "点击卡片选择并穿戴；使用右侧按钮删除或重命名" : _diyMode ? "选中自制服装，可在右侧删除或重命名" : "点击部件即可穿戴 · 星标可收藏";
        WardrobeBatchControls.IsVisible = _wardrobeMode;
        DiyBatchControls.IsVisible = _diyMode;
        CategoryStrip.IsVisible = !_wardrobeMode && !_relatedMode;
        CatalogFilters.IsVisible = !_wardrobeMode && !_relatedMode;
        ShowUnavailableResourcesButton.IsVisible = !_diyMode;
        UpdateWardrobeActionButtons();
        // The viewport still has the previous mode's dimensions until layout.
        bool outfits = _wardrobeMode || _relatedMode;
        int previousCapacity = outfits ? _outfitCapacity : _catalogCapacity;
        if (previousCapacity > 0) _pageSize = previousCapacity;
        else if (CatalogViewport.Bounds.Width > 0 && CatalogViewport.Bounds.Height > 0)
        {
            int columns = Math.Max(1, (int)Math.Floor((CatalogViewport.Bounds.Width + 0.1) / (outfits ? WardrobeTileWidth : TileWidth)));
            int rows = Math.Max(1, (int)Math.Floor((CatalogViewport.Bounds.Height - 8) / (outfits ? WardrobeTileHeight : TileHeight)));
            _pageSize = columns * rows;
        }
        SearchBox.PlaceholderText = _relatedMode ? "搜索套装搭配…" : _wardrobeMode ? "搜索已保存穿搭…" : _diyMode ? "搜索自制服装、编号…" : "搜索服装、编号…";
    }

    private void SaveCurrentWardrobe(string name)
    {
        try
        {
            var entry = _wardrobeStore.Save(name, _history.Current);
            ShowStatus("已保存到我的衣柜：" + entry.Name);
            if (_wardrobeMode) Render();
        }
        catch (Exception ex) { ShowStatus("保存失败：" + ex.Message); }
    }
    // Generate the wardrobe thumbnail from the stored ten-slot outfit code.
    private Bitmap? RenderWardrobePreview(OutfitState state)
    {
        // Bake a static frame through the exact same renderer used by the live actor preview.
        string cacheKey = state.Sex + ":" + state.FaceType + ":" + BlueprintCodec.FormatShare(state);
        if (_bakedWardrobePreviews.TryGetValue(cacheKey, out var baked))
        {
            using var cachedStream = new MemoryStream(baked);
            return new Bitmap(cachedStream);
        }
        if (_renderOverrideState != null) throw new InvalidOperationException("Nested wardrobe render");
        bool previousSmall = _showSmallDirection;
        int previousDirection = _previewDirection;
        long previousTime = _animationClockMs;
        _renderOverrideState = state;
        try
        {
            _renderOverrideEquipped = ResolveEquipped(state);
            _showSmallDirection = false;
            _previewDirection = 5;
            _animationClockMs = 0;
            var composed = RenderMainPreview();
            if (composed == null) return null;
            using var encoded = new MemoryStream();
            try { composed.Save(encoded, PngBitmapEncoderOptions.Default); }
            catch { composed.Dispose(); throw; }
            baked = encoded.ToArray();
            if (_bakedWardrobePreviews.Count >= 128) _bakedWardrobePreviews.Remove(_bakedWardrobePreviews.Keys.First());
            _bakedWardrobePreviews[cacheKey] = baked;
            return composed;
        }
        finally
        {
            _renderOverrideEquipped = null;
            _renderOverrideState = null;
            _showSmallDirection = previousSmall;
            _previewDirection = previousDirection;
            _animationClockMs = previousTime;
        }
    }
    private void RenderWardrobeTiles(IEnumerable<WardrobeEntry> entries, Action<WardrobeEntry>? onSelect = null, bool canDelete = true)
    {
        foreach (var entry in entries)
        {
            var card = new Border
            {
                Width = 168, Height = 208, Margin = new Thickness(4),
                Background = Brush("#FFFFFF"),
                BorderBrush = Brush(canDelete && entry.Id == _selectedWardrobeId ? "#252A34" : "#E6E9F0"),
                BorderThickness = new Thickness(canDelete && entry.Id == _selectedWardrobeId ? 2 : 1),
                CornerRadius = new CornerRadius(12),
                BoxShadow = CardShadow
            };
            var tile = new Grid();
            var stack = new StackPanel
            {
                Spacing = 8, Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
            };
            var preview = new Image { Width = 142, Height = 168, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(preview, BitmapInterpolationMode.None);
            _visibleCatalogImageControls.Add(preview);
            stack.Children.Add(preview);
            int version = _catalogRenderVersion;
            // The actor renderer uses window state. Yield to input/layout between cards.
            Dispatcher.UIThread.Post(() =>
            {
                if (_catalogClosed || version != _catalogRenderVersion) return;
                try
                {
                    var bitmap = RenderWardrobePreview(entry.ToState());
                    if (bitmap != null)
                    {
                        _visibleCatalogThumbnails.Add(bitmap);
                        preview.Source = bitmap;
                        return;
                    }
                }
                catch (Exception ex) { CrashLog.Write("WardrobePreview", ex); }
                stack.Children[0] = new TextBlock { Text = "无法生成预览", Width = 142, Height = 168,
                    TextAlignment = TextAlignment.Center };
            }, DispatcherPriority.Background);
            stack.Children.Add(new TextBlock
            {
                Text = entry.Name, FontSize = 12, MaxWidth = 154,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
            });
            tile.Children.Add(stack);
            card.Child = tile;
            card.PointerPressed += (_, e) =>
            {
                try
                {
                    if (onSelect is not null)
                    {
                        onSelect(entry);
                    }
                    else
                    {
                        _selectedWardrobeId = entry.Id;
                        ApplyOutfit(entry.ToState());
                        _lastSelected = null;
                        UpdateWardrobeActionButtons();
                        Render();
                        ShowStatus("已从衣柜穿上：" + entry.Name);
                    }
                }
                catch (Exception ex) { ShowStatus("读取失败：" + ex.Message); }
                e.Handled = true;
            };
            card.PointerEntered += (_, _) =>
            {
                card.Background = Brush("#F8FAFC");
                card.BoxShadow = BoxShadows.Parse("0 4 12 0 #140F172A, 0 1 3 0 #0A0F172A");
            };
            card.PointerExited += (_, _) =>
            {
                card.Background = Brush("#FFFFFF");
                card.BoxShadow = CardShadow;
            };
            ItemsPanel.Children.Add(card);
        }
    }
    private void RefreshSoftwareUpdateBadge() => SoftwareUpdateDot.IsVisible = SoftwareUpdateService.IsAvailable(SoftwareUpdateService.Read());

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settingsWindow = new StorageSettingsWindow(SoftwareUpdateService.Version);
            settingsWindow.ResourceDataChanged += ReloadResourcesAfterChange;
            await settingsWindow.ShowDialog(this);
            RefreshSoftwareUpdateBadge();
        }
        catch (Exception ex) { CrashLog.Write("Settings_Click", ex); }
    }
    private void OpenYeGuoLight_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "YeGuo.Light.exe");
            if (!File.Exists(exe))
            {
                ShowStatus("YeGuo Light 未安装，请检查游戏组件。");
                return;
            }
            Process.Start(new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            CrashLog.Write("OpenYeGuoLight_Click", ex);
            ShowStatus("YeGuo Light 启动失败：" + ex.Message);
        }
    }
}