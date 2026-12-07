using System.Collections.Generic;

namespace YeGuo.UI.Prototype;

/// <summary>
/// Framework-neutral presentation state for the embedded creation workspace.
/// Keep Avalonia controls, brushes, routed events, and native HWNDs out of this type
/// so another UI adapter can consume the same state later.
/// </summary>
internal sealed record StudioLayerUiItem(int Index, string Name, bool Visible, bool Editable, bool Active);
internal sealed record StudioFrameUiItem(int Index, bool HasContent, int DurationMs, bool IsCurrent, bool IsSelected);
internal sealed record StudioCelLayerUiItem(int Layer, int Identity, string Name, bool Visible, bool Editable, bool Active);
internal sealed record StudioCelUiItem(int Layer, int Frame, int Kind, bool IsActive);
internal sealed record StudioTagUiItem(int Index, string Name, int From, int To);
internal sealed record StudioSettingUiItem(string Id, string Label, string Group, int Min, int Max, string[]? Choices, int[] Values, int Value);

internal sealed class StudioUiState
{
    public string InspectorTab { get; set; } = "preview";
    public bool StudioMode { get; set; }
    public bool CompactWidth { get; set; }
    public bool PreviewFloating { get; set; }
    public string FloatingPreviewMode { get; set; } = "preview";
    public bool PaletteCollapsed { get; set; }
    public bool BridgeAvailable { get; set; }
    public bool StudioFocus { get; set; }
    public bool ToolbarOnLeft { get; set; }
    public double InspectorWidth { get; set; } = 320;
    public bool TimelineExpanded { get; set; } = true;
    public bool TimelineUserSized { get; set; }
    public double TimelineHeight { get; set; } = 208;

    public string ActiveToolId { get; set; } = "pencil";
    public string ActiveToolName { get; set; } = "铅笔";
    public int BrushSize { get; set; } = 1;
    public int InkOpacityPercent { get; set; } = 100;
    public int PivotPosition { get; set; } = 4;
    public int BrushPattern { get; set; }
    public int SymmetryFlags { get; set; }
    public int SymmetryX { get; set; }
    public int SymmetryY { get; set; }
    public bool MovingPixels { get; set; }
    public bool BrushSizeAvailable { get; set; }
    public bool BrushTypeAvailable { get; set; }
    public bool SupportsInk { get; set; }
    public int InkType { get; set; }
    public string ShadeIndices { get; set; } = "";
    public bool OpacityControlsVisible { get; set; }
    public bool AngledBrushVisible { get; set; }
    public bool SymmetryCapable { get; set; }
    public bool SymmetryEnabled { get; set; }
    public bool EyedropperOptionsVisible { get; set; }
    public bool AutoLayerVisible { get; set; }
    public bool SelectionOptionsVisible { get; set; }
    public int EyeChannel { get; set; }
    public int EyeSample { get; set; }
    public bool AutoLayer { get; set; }
    public int SelectionMode { get; set; }
    public bool SelectionOpaque { get; set; }
    public bool SelectionAutoOpaque { get; set; }
    public string SelectionTransparentColor { get; set; } = "";
    public bool SelectionPivot { get; set; }
    public bool SprayOptionsVisible { get; set; }
    public bool FloodOptionsVisible { get; set; }
    public int BrushShape { get; set; }
    public int BrushAngle { get; set; }
    public int SprayWidth { get; set; } = 1;
    public int SpraySpeed { get; set; } = 1;
    public int FillReference { get; set; }
    public int FillGrid { get; set; }
    public int RotationAlgorithm { get; set; }
    public bool TransformHasSelection { get; set; }
    public bool PixelPerfectVisible { get; set; }
    public bool PixelPerfect { get; set; }
    public int FillTolerance { get; set; }
    public bool FillContiguous { get; set; }
    public bool PixelGrid { get; set; }
    public bool OnionSkin { get; set; }

    public string PropertiesToolId { get; set; } = "";
    public string PropertiesToolName { get; set; } = "";
    public string ActiveLayerName { get; set; } = "";
    public List<int> BrushSlots { get; } = new();
    public Dictionary<string, int> SettingValues { get; } = new();
    public List<StudioSettingUiItem> VisibleSettings { get; } = new();

    public bool TimelineVisible { get; set; }
    public bool TimelineEnabled { get; set; }

    public int Frame { get; set; } = 1;
    public int FrameCount { get; set; } = 1;
    public int ZoomPercent { get; set; } = 100;
    public int FrameDurationMs { get; set; } = 100;
    public bool Playing { get; set; }
    public bool MultiFrame { get; set; }
    public bool FrameStripVisible { get; set; }
    public bool CanPlay { get; set; }
    public bool CanDeleteFrame { get; set; }
    public bool CanPreviousFrame { get; set; }
    public bool CanNextFrame { get; set; }
    public string FrameInfoText { get; set; } = "1 / 1 帧";
    public int FramePageStart { get; set; } = 1;
    public int FramePageEnd { get; set; } = 1;
    public List<StudioFrameUiItem> Frames { get; } = new();
    public int TagFrameCount { get; set; }
    public int TagPageStart { get; set; } = 1;
    public List<StudioTagUiItem> Tags { get; } = new();
    public string ForegroundHex { get; set; } = "#000000";
    public string BackgroundHex { get; set; } = "#000000";

    public bool HasActiveLayer { get; set; }
    public int ActiveLayerOpacityPercent { get; set; } = 100;
    public List<StudioLayerUiItem> Layers { get; } = new();

    public int MatrixFrameCount { get; set; }
    public int MatrixLayerCount { get; set; }
    public int MatrixFrameStart { get; set; } = 1;
    public int MatrixFrameEnd { get; set; } = 1;
    public int MatrixCurrentFrame { get; set; } = 1;
    public List<StudioCelLayerUiItem> MatrixLayers { get; } = new();
    public List<StudioCelUiItem> MatrixCels { get; } = new();
    public string MatrixTagSummary { get; set; } = "";

    public int PaletteSize { get; set; } = 32;
    public int SelectedPaletteIndex { get; set; }
    public int PaletteAnchor { get; set; }
    public int PaletteLimit { get; set; } = 4096;
    public HashSet<int> PaletteSelection { get; } = new();
    public bool CanRemapPalette { get; set; }
    public List<string> PaletteColors { get; } = new();
    public List<int> PaletteAlphas { get; } = new();
    public bool HasPaletteRange { get; set; }
    public int PaletteRangeStart { get; set; }
    public int PaletteRangeEnd { get; set; }

    public bool IsAuxiliaryInspector =>
        InspectorTab is "layers" or "colors" or "properties";

    public bool ShowNativePreview =>
        StudioMode && (PreviewFloating
            ? FloatingPreviewMode == "native-preview"
            : InspectorTab == "native-preview");

    public bool ShowTryOnPreview =>
        !StudioMode || (PreviewFloating
            ? FloatingPreviewMode == "preview"
            : InspectorTab == "preview");

    public bool ShowInspectorMainScroll =>
        PreviewFloating || InspectorTab is "native-preview" or "preview";

    public string PreviewPath { get; set; } = "";
    public int PreviewCurrentFrame { get; set; }
    public int PreviewFrameCount { get; set; }
    public bool PreviewPlaying { get; set; }
    public bool PreviewAvailable { get; set; }
    public string PreviewStatusText { get; set; } = "等待绘图内核";
    public int PreviewPixelWidth { get; set; }
    public int PreviewPixelHeight { get; set; }

    public bool ShowQuickColor =>
        StudioMode && BridgeAvailable && !PaletteCollapsed;
}
