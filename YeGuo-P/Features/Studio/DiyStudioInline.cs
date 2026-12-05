using Avalonia.Interactivity;
namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private void DiyStudioInline_Click(object? sender, RoutedEventArgs e)
    {
        bool wasStudio = _studioUiState.StudioMode;
        if (wasStudio) return;
        EnsureStudioResourcesInitialized();
        // Preserve the user's inspector choice when returning to an open document.
        if (_studioBridge == null && _studioNativeDocument == null) { _studioUiState.StudioFocus = false; _studioUiState.InspectorTab = "preview"; _showSmallDirection = false; UpdateDirectionSelection(); }
        StudioFocusButton.Content = _studioUiState.StudioFocus ? "显示试穿" : "专注";
        _studioUiState.StudioMode = true;
        SetPreviewStage(false);
        AdaptStudioLayout(true);
        StudioPanel.IsVisible = true;
        CatalogPanel.IsVisible = false;
        UpdateNavState();
        RefreshStudioPreview();
        if (_studioBridge != null) _ = PollStudioAsync();
        else if (_studioNativeDocument == null) UpdateStudioResumeButton();
        if (!wasStudio)
        {
            // LibreSprite opens on the canvas. Preview remains available on demand via
            // the existing status-bar button and native View > Preview menu.
            if (IsStudioPreviewFloating) DockStudioPreview();
        }
    }
    private void AdaptStudioLayout(bool studio)
    {
        Title = studio ? "YeGuo P · 创作工作台" : "YeGuo P";
        AppShell.RowDefinitions[0].Height = new Avalonia.Controls.GridLength(56);
        AppHeaderRows.RowDefinitions[0].Height = new Avalonia.Controls.GridLength(56);
        AppHeaderRows.RowDefinitions[1].Height = new Avalonia.Controls.GridLength(0);
        AppHeaderRows.ColumnDefinitions[0].Width = new Avalonia.Controls.GridLength(studio ? (_studioUiState.CompactWidth ? 136 : 160) : 240);
        StudioBrandLabel.IsVisible = !studio;
        StudioWindowCaption.IsVisible = false;
        StudioProjectTitle.IsVisible = studio;
        StudioToolName.MinWidth = _studioUiState.CompactWidth ? 64 : 72;
        StudioBrushSize.Width = _studioUiState.CompactWidth ? 72 : 88;
        StudioInkOpacity.Width = _studioUiState.CompactWidth ? 72 : 88;
        StudioToolGroupButton.Content = _studioUiState.CompactWidth ? "同组 ▾" : "同组工具 ▾";
        StudioFrameCommandRow.ColumnSpacing = _studioUiState.CompactWidth ? 4 : 8;
        StudioFrameNavigation.Spacing = _studioUiState.CompactWidth ? 4 : 8;
        StudioFrame.Width = _studioUiState.CompactWidth ? 64 : 80;
        StudioAddFrame.Content = _studioUiState.CompactWidth ? "＋" : "加帧";
        StudioAddFrame.Width = _studioUiState.CompactWidth ? 32 : double.NaN;
        StudioAddFrame.Padding = _studioUiState.CompactWidth ? new Avalonia.Thickness(0) : new Avalonia.Thickness(8, 0);
        StudioDeleteFrame.Content = _studioUiState.CompactWidth ? "−" : "删除帧";
        StudioDeleteFrame.Width = _studioUiState.CompactWidth ? 32 : double.NaN;
        StudioDeleteFrame.Padding = _studioUiState.CompactWidth ? new Avalonia.Thickness(0) : new Avalonia.Thickness(8, 0);
        StudioFrameInfo.MinWidth = _studioUiState.CompactWidth ? 48 : 72;
        StudioFrameDurationPanel.ColumnSpacing = _studioUiState.CompactWidth ? 4 : 8;
        StudioFrameDurationPanel.ColumnDefinitions[1].Width = new Avalonia.Controls.GridLength(_studioUiState.CompactWidth ? 64 : 80);
        AppShell.ColumnDefinitions[0].Width = new Avalonia.Controls.GridLength(studio ? 48 : 192);
        SidebarNavHost.Margin = studio ? new Avalonia.Thickness(4,24,4,16) : new Avalonia.Thickness(16,24,16,16);
        ContentGrid.Margin = new Avalonia.Thickness(studio ? 8 : 24);
        ApplyStudioPanelLayout(studio);
        if (studio) ApplyResponsiveStudioTimeline();
        if (studio && !_studioPaletteLayoutInitialized) {
            _studioPaletteLayoutInitialized = true;
            // Keep the palette expanded by default; the user can collapse it explicitly.
            ApplyStudioPaletteDock(false);
        }
        InspectorPanel.CornerRadius = new Avalonia.CornerRadius(studio ? 16 : 24);
        InspectorPanel.IsVisible = !studio || (StudioDocumentTabs.Children.Count > 0 && !_studioUiState.StudioFocus && (!IsStudioPreviewFloating || StudioInspectorAuxiliaryOpen));
        StudioMainMenuScroll.IsVisible = studio;
        StudioMainMenu.IsVisible = studio;
        StudioInspectorTabs.IsVisible = studio && !IsStudioPreviewFloating;
        StudioQuickColorShell.IsVisible = studio && _studioBridge != null && !_studioUiState.PaletteCollapsed;
        GlobalResourcesButton.IsVisible = !studio;
        if (!studio) {
            InspectorMainScroll.IsVisible = true;
            StudioNativePreviewView.IsVisible = false;
            StudioTryOnPreviewGrid.IsVisible = true;
            StudioLayerScroll.IsVisible = StudioColorScroll.IsVisible = StudioPropertiesScroll.IsVisible = false;
            StudioAuxiliaryBack.IsVisible = false;
        }
        else if (_studioBridge != null || _studioNativeDocument != null) SelectStudioInspector(_studioUiState.InspectorTab);
        StudioInspectorHeading.IsVisible = StudioInspectorControls.IsVisible = false;
        UpdateStudioDocumentCommandVisibility(studio);
        StudioPublishPanel.IsVisible = studio;
        InspectorIdentity.IsVisible = OutfitActions.IsVisible = OutfitDetails.IsVisible = !studio;
        UpdatePreviewStageMetrics();
        ApplySidebarIcons(studio);
    }
    private void HideStudioInline()
    {
        if (!_studioUiState.StudioMode) return;
        DockStudioPreview();
        _studioUiState.StudioMode = false;
        AdaptStudioLayout(false);
        StudioPanel.IsVisible = false;
        CatalogPanel.IsVisible = true;
        RefreshStudioPreview();
    }
}