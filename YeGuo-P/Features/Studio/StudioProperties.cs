using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private readonly Dictionary<string,Control> _studioSettingControls=new();
    private string _studioDocumentSignature="",_studioMatrixSignature="";
    private int _studioRangeLayer=-1,_studioRangeFrame=-1;

    private ContextMenu? _studioCelMenu;

    private JsonElement _studioLatestLayers;

    private void ResetStudioProperties()
    {
        _studioDocumentSignature=_studioMatrixSignature="";
        _studioUiState.PropertiesToolId = "";
        _studioUiState.PropertiesToolName = "";
        _studioUiState.ActiveLayerName = "";
        _studioUiState.BrushSlots.Clear();
        _studioUiState.SettingValues.Clear();
        _studioUiState.VisibleSettings.Clear();
        _studioRangeLayer=_studioRangeFrame=-1; _studioSettingControls.Clear();
        _studioNativeCelRange = null;
        StudioPropertiesBody.Children.Clear(); StudioCelMatrix.Children.Clear(); StudioMatrixHeader.Children.Clear();
        _studioLayerRowLabels.Clear(); _studioMatrixActiveLayer = -1;
    }
    private void ApplyStudioPropertiesHeaderState()
    {
        StudioPropertiesToolName.Text = _studioUiState.PropertiesToolName;
    }

    private void ApplyStudioBrushSlotsState()
    {
        StudioBrushSlots.ItemsSource = _studioUiState.BrushSlots.Select(x => "笔刷 " + x).ToArray();
        StudioBrushSlots.SelectedIndex = _studioUiState.BrushSlots.Count > 0 ? 0 : -1;
    }

    private void ApplyStudioSettingControlsState(bool rebuild)
    {
        if (rebuild)
        {
            _studioSettingControls.Clear();
            StudioPropertiesBody.Children.Clear();
            foreach (var group in _studioUiState.VisibleSettings.GroupBy(x => x.Group))
            {
                var body = new StackPanel { Spacing = 8 };
                foreach (StudioSettingUiItem spec in group)
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,136"), ColumnSpacing = 8 };
                    var label = new TextBlock
                    {
                        Text = spec.Label,
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap
                    };
                    row.Children.Add(label);

                    Control control;
                    if (spec.Choices is { Length: 0 })
                    {
                        var toggle = new ToggleButton { Content = "关闭", Height = 32, Padding = new Thickness(8, 0) };
                        toggle.Click += async (_, _) =>
                        {
                            if (!_studioUiSync)
                                await SendStudioToggleAsync(toggle, "setting", spec.Id + "=" + (toggle.IsChecked == true ? "1" : "0"), stateLabel: true);
                        };
                        control = toggle;
                    }
                    else if (spec.Choices is { Length: > 0 })
                    {
                        var combo = new ComboBox
                        {
                            ItemsSource = spec.Choices,
                            Height = 32,
                            MinHeight = 32,
                            HorizontalAlignment = HorizontalAlignment.Stretch
                        };
                        combo.SelectionChanged += async (_, _) =>
                        {
                            if (!_studioUiSync && combo.SelectedIndex >= 0)
                                await StudioCommandAsync("setting",
                                    spec.Id + "=" + spec.Values[combo.SelectedIndex].ToString(CultureInfo.InvariantCulture));
                        };
                        control = combo;
                    }
                    else
                    {
                        var number = new NumericUpDown
                        {
                            Minimum = spec.Min,
                            Maximum = spec.Max,
                            Height = 32,
                            MinHeight = 32,
                            FormatString = "0"
                        };
                        number.ValueChanged += async (_, e) =>
                        {
                            if (!_studioUiSync)
                                await StudioCommandAsync("setting",
                                    spec.Id + "=" + ((int)(e.NewValue ?? spec.Min)).ToString(CultureInfo.InvariantCulture));
                        };
                        control = number;
                    }

                    AutomationProperties.SetName(control, spec.Label);
                    Grid.SetColumn(control, 1);
                    row.Children.Add(control);
                    body.Children.Add(row);
                    _studioSettingControls[spec.Id] = control;
                }

                if (group.Key == "对称作画")
                {
                    var alignButton = new Button
                    {
                        Content = "对称轴对齐当前绘制区",
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    ToolTip.SetTip(alignButton, "按当前模板绘制层的导出区域计算轴心，不修改像素；异形角色仍需手工调整");
                    alignButton.Click += StudioAlignSymmetry_Click;
                    body.Children.Add(alignButton);
                }
                if (group.Key == "动画残影")
                {
                    var resetOnionButton = new Button
                    {
                        Content = "恢复 LibreSprite 默认残影设置",
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    ToolTip.SetTip(resetOnionButton,
                        "恢复颜色模式、透明度、透明度步进、标签循环、当前层限制和叠放位置；保留前/后帧数量，与 LibreSprite 原版 Reset 一致");
                    resetOnionButton.Click += async (_, _) => await StudioCommandAsync("onion-reset", "");
                    body.Children.Add(resetOnionButton);
                }

                StudioPropertiesBody.Children.Add(new Expander
                {
                    Header = group.Key,
                    Content = body,
                    IsExpanded = group.Key is "笔刷" or "填色" or "吸色" or "喷枪" or "移动" or "选区",
                    HorizontalAlignment = HorizontalAlignment.Stretch
                });
            }
        }

        foreach (StudioSettingUiItem spec in _studioUiState.VisibleSettings)
        {
            if (!_studioSettingControls.TryGetValue(spec.Id, out Control? control)) continue;
            int value = spec.Value;
            if (control is ToggleButton toggle)
            {
                ApplyStudioOptionToggle(toggle, value != 0, stateLabel: true);
            }
            else if (control is ComboBox combo)
                combo.SelectedIndex = Array.IndexOf(spec.Values, value);
            else if (control is NumericUpDown number && !number.IsKeyboardFocusWithin)
                number.Value = value;
        }
    }
    private void SyncStudioProperties(JsonElement root,string tool)
    {
        var values=root.GetProperty("settings");
        if (values.TryGetProperty("color-selector", out var selectorValue))
        {
            StudioSpectrum.SelectedSelectorMode = selectorValue.GetInt32() switch
            {
                2 => StudioColorSpectrum.SelectorMode.RgbWheel,
                3 => StudioColorSpectrum.SelectorMode.RybWheel,
                4 => StudioColorSpectrum.SelectorMode.TintShadeTone,
                _ => StudioColorSpectrum.SelectorMode.Spectrum
            };
        }
        if (values.TryGetProperty("color-wheel-model", out var wheelModel))
            StudioSpectrum.UseRybHueWheel = wheelModel.GetInt32() == 1;
        if (values.TryGetProperty("color-wheel-discrete", out var discreteWheel))
            StudioSpectrum.DiscreteWheel = discreteWheel.GetInt32() != 0;
        if (values.TryGetProperty("color-wheel-harmony", out var harmonyMode))
            StudioSpectrum.SelectedHarmony = (StudioColorSpectrum.HarmonyMode)Math.Clamp(harmonyMode.GetInt32(), 0, 7);
        var slots=root.GetProperty("brushSlots").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        bool brushSlotsChanged = !slots.SequenceEqual(_studioUiState.BrushSlots);
        if (brushSlotsChanged)
        {
            _studioUiState.BrushSlots.Clear();
            _studioUiState.BrushSlots.AddRange(slots);
            ApplyStudioBrushSlotsState();
        }
        _studioLatestLayers=root.GetProperty("layers").Clone();
        var activeLayers=_studioLatestLayers.EnumerateArray().Where(x=>x.GetProperty("active").GetBoolean()).ToArray();
        _studioUiState.ActiveLayerName=activeLayers.Length>0 ? activeLayers[0].GetProperty("name").GetString() ?? "" : "";
        bool propertyToolChanged = _studioUiState.PropertiesToolId != tool;
        _studioUiState.PropertiesToolId = tool;
        _studioUiState.PropertiesToolName = StudioToolLabel(tool);
        ApplyStudioPropertiesHeaderState();

        _studioUiState.SettingValues.Clear();
        foreach (var spec in StudioSettingCatalog.All)
            if (values.TryGetProperty(spec.Id, out var settingValue))
                _studioUiState.SettingValues[spec.Id] = settingValue.GetInt32();

        _studioUiState.VisibleSettings.Clear();
        foreach (var spec in StudioSettingCatalog.All.Where(x => StudioSettingCatalog.Visible(x, tool)))
        {
            int value = _studioUiState.SettingValues.TryGetValue(spec.Id, out int current)
                ? current : spec.Min;
            _studioUiState.VisibleSettings.Add(new StudioSettingUiItem(
                spec.Id, spec.Label, spec.Group, spec.Min, spec.Max,
                spec.Choices, spec.Values, value));
        }
        ApplyStudioSettingControlsState(propertyToolChanged);
    }
    private async void StudioAlignSymmetry_Click(object? sender,RoutedEventArgs e)
    {
        try {
            if(_lastTemplate==null)throw new InvalidOperationException("请先打开制作模板。");
            using var data=JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(_lastTemplate,".yeguo.json")));
            var regions=data.RootElement.GetProperty("regions").EnumerateArray().Where(x=>x.GetProperty("name").GetString()==_studioUiState.ActiveLayerName).ToArray();
            if(regions.Length==0)throw new InvalidOperationException("当前图层没有模板绘制区，请先选择有映射的绘制层，或手动输入轴位置。");
            var source=regions[0].GetProperty("source");int x=source[0].GetInt32()+source[2].GetInt32()/2,y=source[1].GetInt32()+source[3].GetInt32()/2;
            await StudioCommandAsync("setting","symmetry-x="+x);await StudioCommandAsync("setting","symmetry-y="+y);
            LibreSpriteStatus.Text=$"对称轴已对齐当前绘制区：X={x}，Y={y}。可选择对称模式开始绘制。";
        }catch(Exception ex){SetStudioStatusMessage("操作未完成：" + ex.Message);}
    }
    private void BuildStudioContextMenus(JsonElement menus)
    {
        _studioRemapMenus.Clear();
        ContextMenu Make(params string[] ids) {
            var result=new ContextMenu();foreach(string id in ids){
                var group=new MenuItem {Header=id switch {"frame"=>"帧管理","cel"=>"画格操作","tag"=>"动画标签","palette"=>"调色板","ink"=>"绘画模式",_=>id}};
                foreach(var node in menus.GetProperty(id).EnumerateArray()) {
                    var item=StudioMenuNode(node);
                    if(item is MenuItem commandItem) {
                        string commandId=node.GetProperty("id").GetString() ?? "";
                        string sourceText=node.GetProperty("text").GetString() ?? "";
                        commandItem.Header=(id,commandId) switch {
                            ("frame","FrameProperties") => "当前帧属性",
                            ("frame","NewFrame") => sourceText.Contains("空", StringComparison.Ordinal) || sourceText.Contains("Empty", StringComparison.OrdinalIgnoreCase) ? "新建空白帧" : "新建帧",
                            ("frame","RemoveFrame") => "删除帧",
                            ("frame","NewFrameTag") => "创建动画标签",
                            ("frame","SetLoopSection") => "设置循环范围",
                            ("cel","CelProperties") => "画格属性",
                            ("cel","ClearCel") => "清空所选画格",
                            ("cel","UnlinkCel") => "解除画格链接",
                            ("cel","LinkCels") => "链接所选画格",
                            ("cel","NewFrame") => sourceText.Contains("链接", StringComparison.Ordinal) || sourceText.Contains("Linked", StringComparison.OrdinalIgnoreCase) ? "复制并链接画格" : "复制画格到新帧",
                            ("tag","FrameTagProperties") => "动画标签属性",
                            ("tag","RemoveFrameTag") => "删除动画标签",
                            _ => commandItem.Header
                        };
                    }
                    if(ids.Length==1)result.Items.Add(item);else group.Items.Add(item);
                }
                if(ids.Length>1)result.Items.Add(group);
            }return result;
        }
        StudioPaletteMenuButton.ContextMenu=Make("palette","ink");
        StudioInkMoreButton.ContextMenu=Make("ink");
        StudioInkIconButton.ContextMenu=Make("ink");
        AddStudioPaletteOperations(StudioPaletteMenuButton.ContextMenu);
        StudioPaletteSortTop.ContextMenu = new ContextMenu();
        AddStudioPaletteOperations(StudioPaletteSortTop.ContextMenu, wrap: false);
        StudioPaletteOptionsTop.ContextMenu = Make("palette");
        StudioFrameMenuButton.ContextMenu=Make("frame","cel","tag");
        // Jumping to a distant frame is deliberately in the menu, not a permanent input.
        var gotoFrameMenu = new MenuItem { Header = "跳转到指定帧…" };
        gotoFrameMenu.Click += async (_, _) => await RunStudioNamedCommandAsync("GotoFrame");
        var frameGroup = StudioFrameMenuButton.ContextMenu.Items.OfType<MenuItem>()
            .FirstOrDefault(item => item.Header?.ToString() == "帧管理");
        frameGroup?.Items.Insert(0, gotoFrameMenu);
        // Keep YeGuo's optional thumbnails in the menu, not the native timeline bar.
        var frameThumbnails = new MenuItem { Header = "显示帧缩略图" };
        frameThumbnails.Click += (_, _) =>
        {
            StudioFramePreviewToggle.IsChecked = !(StudioFramePreviewToggle.IsChecked == true);
            frameThumbnails.Header = StudioFramePreviewToggle.IsChecked == true ? "隐藏帧缩略图" : "显示帧缩略图";
            _studioInterfaceText = "";
            _ = PollStudioAsync();
        };
        frameGroup?.Items.Add(frameThumbnails);
        StudioLayerList.ContextMenu=Make("layer");
        _studioDocumentMenu=Make("document");
        AddStudioViewOperations(_studioDocumentMenu);
        _studioCelMenu=Make("cel");
        _studioMatrixSignature="";
    }
    private void StudioPaletteTopAction_Click(object? sender, RoutedEventArgs e)
    {
        string action = (sender as Button)?.Tag?.ToString() ?? "";
        if (action == "edit")
        {
            StudioQuickColorExpander.IsExpanded = true;
            StudioSpectrum.Focus();
        }
        else if (action == "presets" && sender is Button button)
        {
            OpenStudioPresetMenu(button);
        }
    }
    private void StudioContextMenu_Click(object? sender,RoutedEventArgs e)
    {if(sender is Button button)button.ContextMenu?.Open(button);}
    private void ApplyStudioPaletteEditorState()
    {
        StudioUiState state = _studioUiState;
        int count = state.PaletteColors.Count;
        StudioPaletteIndex.Maximum = Math.Max(1, count);
        StudioPaletteIndex.Value = state.SelectedPaletteIndex + 1;
        StudioPaletteAppend.IsEnabled = count < 256;
        StudioPaletteRangeEnd.Maximum = Math.Max(1, count);
        foreach (var button in StudioPalette.Children.OfType<Button>())
        {
            if (button.Tag is not int index) continue;
            bool selected = state.HasPaletteRange &&
                            index >= state.PaletteRangeStart &&
                            index <= state.PaletteRangeEnd;
            button.BorderThickness = new Thickness(selected ? 2 : 1);
            button.BorderBrush = Brush(selected ? "#607089" : "#E1E5EC");
        }
        if (!StudioPaletteAlpha.IsKeyboardFocusWithin &&
            state.SelectedPaletteIndex >= 0 &&
            state.SelectedPaletteIndex < state.PaletteAlphas.Count)
            StudioPaletteAlpha.Value = state.PaletteAlphas[state.SelectedPaletteIndex];
        if (!StudioBackgroundColor.IsKeyboardFocusWithin)
            StudioBackgroundColor.Text = state.BackgroundHex;
    }

    private void SyncStudioPaletteEditor(JsonElement root)
    {
        InitializeStudioPresets();
        SyncStudioPaletteOperations(root);
        _studioUiState.PaletteColors.Clear();
        _studioUiState.PaletteColors.AddRange(root.GetProperty("palette").EnumerateArray().Select(x=>x.GetString() ?? "#000000"));
        _studioUiState.PaletteAlphas.Clear();
        _studioUiState.PaletteAlphas.AddRange(root.GetProperty("paletteAlpha").EnumerateArray().Select(x=>x.GetInt32()));
        _studioUiState.SelectedPaletteIndex=Math.Clamp(_studioUiState.SelectedPaletteIndex,0,Math.Max(0,_studioUiState.PaletteColors.Count-1));
        _studioUiState.BackgroundHex = root.GetProperty("backgroundColor").GetString() ?? "#000000";
        var picked=root.GetProperty("paletteRange");
        _studioUiState.HasPaletteRange = picked.GetArrayLength() == 2;
        _studioUiState.PaletteRangeStart = _studioUiState.HasPaletteRange ? picked[0].GetInt32() : 0;
        _studioUiState.PaletteRangeEnd = _studioUiState.HasPaletteRange ? picked[1].GetInt32() : 0;
        ApplyStudioPaletteEditorState();
        SyncStudioPaletteEditorWindow(root);
    }
    private async void StudioPaletteIndex_Changed(object? sender,NumericUpDownValueChangedEventArgs e)
    {
        if(_studioUiSync || _studioUiState.PaletteColors.Count==0)return;
        _studioUiState.SelectedPaletteIndex=Math.Clamp((int)(e.NewValue??1)-1,0,_studioUiState.PaletteColors.Count-1);
        if (_studioUiState.SelectedPaletteIndex < _studioUiState.PaletteAlphas.Count)
            StudioPaletteAlpha.Value=_studioUiState.PaletteAlphas[_studioUiState.SelectedPaletteIndex];
        await StudioCommandAsync("palette-pick",_studioUiState.SelectedPaletteIndex.ToString(CultureInfo.InvariantCulture));
    }
    private async Task ApplyStudioPaletteColor(bool append)
    {
        string color=StudioColorCode.Text ?? "#000000";
        int alpha=(int)(StudioPaletteAlpha.Value??255),index=append?_studioUiState.PaletteColors.Count:_studioUiState.SelectedPaletteIndex;
        await StudioCommandAsync("palette-entry",index.ToString(CultureInfo.InvariantCulture)+" "+color+alpha.ToString("X2",CultureInfo.InvariantCulture));
    }
    private async void StudioPaletteApply_Click(object? sender,RoutedEventArgs e)=>await ApplyStudioPaletteColor(false);
    private async void StudioPaletteAppend_Click(object? sender,RoutedEventArgs e)=>await ApplyStudioPaletteColor(true);
    private async void StudioPaletteRange_Click(object? sender,RoutedEventArgs e)
    {await StudioCommandAsync("palette-range",$"{_studioUiState.SelectedPaletteIndex} {Math.Clamp((int)(StudioPaletteRangeEnd.Value??1)-1,0,Math.Max(0,_studioUiState.PaletteColors.Count-1))}");}
    private async void StudioShadeApply_Click(object? sender,RoutedEventArgs e)=>await StudioCommandAsync("shade",(StudioShadeIndices.Text??"").Trim());
    private async void StudioBrushSlot_Click(object? sender,RoutedEventArgs e)
    {if(StudioBrushSlots.SelectedIndex>=0 && StudioBrushSlots.SelectedIndex<_studioUiState.BrushSlots.Count)await StudioCommandAsync((sender as Button)?.Tag?.ToString()??"brush-load",_studioUiState.BrushSlots[StudioBrushSlots.SelectedIndex].ToString(CultureInfo.InvariantCulture));}
    private async void StudioBackgroundColor_Click(object? sender,RoutedEventArgs e)=>await StudioCommandAsync("background-color",(StudioBackgroundColor.Text??"").Trim());
    private readonly Dictionary<(int Layer,int Frame),Button> _studioCelButtons=new();
    private readonly Dictionary<int, Button> _studioLayerRowLabels = new();
    private readonly Dictionary<int, Button> _studioLayerVisibilityButtons = new();
    private readonly Dictionary<int, Button> _studioLayerLockButtons = new();
    private int _studioMatrixActiveLayer = -1;
    private async Task ToggleAllStudioLayerStateAsync(bool visibility)
    {
        if (IsYeGuoNativeCanvasMode && _studioNativeDocument != null)
        {
            var document = _studioNativeDocument;
            bool targetState = visibility
                ? !document.Layers.All(layer => layer.Visible)
                : !document.Layers.All(layer => layer.Editable);
            for (int i = 0; i < document.Layers.Count; i++)
            {
                if (visibility && document.Layers[i].Visible != targetState) document.ToggleLayerVisible(i);
                if (!visibility && document.Layers[i].Editable != targetState) document.ToggleLayerEditable(i);
            }
            if (visibility) RefreshYeGuoNativeComposite();
            SyncStudioCelMatrix(BuildYeGuoNativeTimelineState());
            return;
        }
        var bridge=_studioBridge;
        if(bridge==null) return;
        var states=_studioUiState.MatrixLayers.Select(layer => visibility ? layer.Visible : layer.Editable).ToArray();
        bool target=!states.All(x=>x);
        string command=visibility?"layer-visible":"layer-lock";
        for(int i=0;i<states.Length;i++)
            if(states[i]!=target) await bridge.SendAsync(command,i.ToString(CultureInfo.InvariantCulture));
        if(ReferenceEquals(_studioBridge,bridge)) await PollStudioAsync();
    }

    private void ApplyStudioCelMatrixState()
    {
        StudioUiState state = _studioUiState;
        int start = state.MatrixFrameStart, end = state.MatrixFrameEnd, frame = state.MatrixCurrentFrame;
        var matrixLayers = state.MatrixLayers;
        var matrixCels = state.MatrixCels.ToDictionary(x => (x.Layer, x.Frame));
        string signature=start+":"+end+":"+string.Join("|", matrixLayers.Select(x => x.Identity + ":" + x.Name));
        if(signature!=_studioMatrixSignature){
            StudioCelMatrix.Children.Clear();StudioCelMatrix.RowDefinitions.Clear();StudioCelMatrix.ColumnDefinitions.Clear();_studioCelButtons.Clear();
            StudioMatrixHeader.Children.Clear(); StudioMatrixHeader.ColumnDefinitions.Clear(); _studioLayerRowLabels.Clear(); _studioLayerVisibilityButtons.Clear(); _studioLayerLockButtons.Clear(); _studioMatrixActiveLayer=-1;
            foreach (var grid in new[] { StudioCelMatrix, StudioMatrixHeader }) {
                grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(232)));
                for(int f=start;f<=end;f++) grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(24)));
            }
            void AddHeader(Control control,int column) { Grid.SetColumn(control,column); StudioMatrixHeader.Children.Add(control); }
            void Add(Control control,int row,int col){Grid.SetRow(control,row);Grid.SetColumn(control,col);StudioCelMatrix.Children.Add(control);}
            var layerHeader=new Grid {ColumnDefinitions=new ColumnDefinitions("24,24,*"),Height=24};
            bool allVisible = _studioUiState.MatrixLayers.All(x => x.Visible);
            var headerEye=new Button {Content=StudioIcons.Image(allVisible?"part:timeline_open_eye_normal":"part:timeline_closed_eye_normal",12),Width=24,Height=24,MinHeight=24,Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=Brush("#EEF1F5"),Focusable=false};
            ToolTip.SetTip(headerEye,allVisible?"隐藏全部图层":"显示全部图层"); AutomationProperties.SetName(headerEye,"切换全部图层可见性");
            headerEye.Click+=async(_,_)=>await ToggleAllStudioLayerStateAsync(true);
            layerHeader.Children.Add(headerEye);
            bool allEditable = _studioUiState.MatrixLayers.All(x => x.Editable);
            var headerLock=new Button {Content=StudioIcons.Image(allEditable?"part:timeline_open_padlock_normal":"part:timeline_closed_padlock_normal",12),Width=24,Height=24,MinHeight=24,Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=Brush("#EEF1F5"),Focusable=false};
            ToolTip.SetTip(headerLock,allEditable?"锁定全部图层":"解锁全部图层"); AutomationProperties.SetName(headerLock,"切换全部图层锁定");
            headerLock.Click+=async(_,_)=>await ToggleAllStudioLayerStateAsync(false); Grid.SetColumn(headerLock,1); layerHeader.Children.Add(headerLock);
            var layerHeaderText=new TextBlock {Text="图层",FontSize=11,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,0,0)}; Grid.SetColumn(layerHeaderText,2); layerHeader.Children.Add(layerHeaderText);
            AddHeader(layerHeader,0);
            for(int f=start;f<=end;f++){int target=f;var header=new Button {Tag=f,Content=f.ToString(),Padding=new Thickness(0),Height=24,MinHeight=24,CornerRadius=new CornerRadius(0),BorderThickness=new Thickness(0),Background=Brush(f==frame?"#DDE6F2":"#EEF1F5")};header.Click+=async(_,_)=>await StudioCommandAsync("frame",target.ToString(CultureInfo.InvariantCulture));AddHeader(header,f-start+1);}
            for(int row=0;row<matrixLayers.Count;row++){
                StudioCelLayerUiItem layerState = matrixLayers[matrixLayers.Count-1-row];
                int l=layerState.Layer, layer=l;StudioCelMatrix.RowDefinitions.Add(new RowDefinition(new GridLength(24)));
                bool layerVisible=layerState.Visible, layerEditable=layerState.Editable;
                var layerCell=new Grid { ColumnDefinitions=new ColumnDefinitions("24,24,*"), ColumnSpacing=0, Height=24 };
                var visibility=new Button { Content=StudioIcons.Image(layerVisible?"part:timeline_open_eye_normal":"part:timeline_closed_eye_normal",18),Width=24,Height=24,MinHeight=24,Padding=new Thickness(0),CornerRadius=new CornerRadius(0),BorderThickness=new Thickness(0),Background=Brush("#F7F8FA") };
                ToolTip.SetTip(visibility,layerVisible?"隐藏图层":"显示图层"); visibility.Click+=async(_,_)=>await StudioCommandAsync("layer-visible",layer.ToString(CultureInfo.InvariantCulture)); layerCell.Children.Add(visibility); _studioLayerVisibilityButtons[l]=visibility;
                var lockButton=new Button { Content=StudioIcons.Image(layerEditable?"part:timeline_open_padlock_normal":"part:timeline_closed_padlock_normal",18),Width=24,Height=24,MinHeight=24,Padding=new Thickness(0),CornerRadius=new CornerRadius(0),BorderThickness=new Thickness(0),Background=Brush("#F7F8FA") };
                ToolTip.SetTip(lockButton,layerEditable?"锁定图层":"解锁图层"); lockButton.Click+=async(_,_)=>await StudioCommandAsync("layer-lock",layer.ToString(CultureInfo.InvariantCulture)); Grid.SetColumn(lockButton,1); layerCell.Children.Add(lockButton); _studioLayerLockButtons[l]=lockButton;
                string layerTitle = layerState.Name.Replace("绘制_", "").Replace("_", " · ");
                if (layerState.Name == "参考_底模" && matrixLayers.Count - row < matrixLayers.Count)
                {
                    string nextName = matrixLayers[matrixLayers.Count - row].Name;
                    foreach (string role in new[] { "大人物", "小人正面", "小人背面" })
                        if (nextName.StartsWith("绘制_" + role + "_", StringComparison.Ordinal)) { layerTitle = "参考 · " + role; break; }
                }
                var label=new Button {Content=new TextBlock {Text=layerTitle,TextTrimming=TextTrimming.CharacterEllipsis},CornerRadius=new CornerRadius(0),BorderThickness=new Thickness(0),Background=Brush(layerState.Active?"#DDE6F2":"#F7F8FA"),Height=24,MinHeight=24,Padding=new Thickness(4,0),HorizontalContentAlignment=HorizontalAlignment.Stretch,ClipToBounds=true};
                ToolTip.SetTip(label,layerState.Name);label.Click+=async(_,_)=>await StudioCommandAsync("layer-index",layer.ToString(CultureInfo.InvariantCulture));
                var layerMenu=new ContextMenu();
                foreach(var operation in new[] { ("图层属性","LayerProperties"), ("复制图层","DuplicateLayer"), ("删除图层","RemoveLayer"), ("向下合并","MergeDownLayer") }) { var menuItem=new MenuItem { Header=operation.Item1 }; menuItem.Click+=async(_,_)=>{ await StudioCommandAsync("layer-index",layer.ToString(CultureInfo.InvariantCulture)); await RunStudioNamedCommandAsync(operation.Item2); }; layerMenu.Items.Add(menuItem); }
                label.ContextMenu=layerMenu; Grid.SetColumn(label,2); layerCell.Children.Add(label); Add(layerCell,row,0); _studioLayerRowLabels[l]=label;
                for(int f=start;f<=end;f++){
                    int target=f,kind=matrixCels[(l,f)].Kind;var cell=new Button {Content=StudioIcons.Image(kind==2?"part:timeline_both_links_active":kind==1?"part:timeline_keyframe_normal":"part:timeline_empty_frame_normal",12),Height=24,MinHeight=24,Padding=new Thickness(0),CornerRadius=new CornerRadius(0),BorderThickness=new Thickness(0),ContextMenu=_studioCelMenu};
                    ToolTip.SetTip(cell,$"第 {f} 帧 · "+(kind==2?"链接帧":kind==1?"有内容":"空白")+" · 拖动移动画格；Ctrl+拖动复制；Shift 连选；右键画格操作");
                    cell.Tag = (layer, target, kind);
                    cell.AddHandler(InputElement.PointerPressedEvent, StudioCelDrag_Pressed, RoutingStrategies.Tunnel, true);
                    cell.AddHandler(InputElement.PointerMovedEvent, StudioCelDrag_Moved, RoutingStrategies.Tunnel, true);
                    cell.AddHandler(InputElement.PointerReleasedEvent, StudioCelDrag_Released, RoutingStrategies.Tunnel, true);
                    cell.PointerCaptureLost += StudioCelDrag_CaptureLost;
                    Add(cell,row,f-start+1);_studioCelButtons[(l,f)]=cell;
                }
            }
            _studioMatrixSignature=signature;
        }
        int selected=matrixLayers.Where(x=>x.Active).Select(x=>x.Layer).DefaultIfEmpty(-1).First();
        foreach (StudioCelLayerUiItem layerState in matrixLayers) {
            int l = layerState.Layer;
            bool layerVisible=layerState.Visible;
            bool layerEditable=layerState.Editable;
            bool layerActive=layerState.Active;
            if (_studioLayerVisibilityButtons.TryGetValue(l,out var visibility)) {
                visibility.Content=StudioIcons.Image(layerVisible?"part:timeline_open_eye_normal":"part:timeline_closed_eye_normal",18);
                ToolTip.SetTip(visibility,layerVisible?"隐藏图层":"显示图层");
            }
            if (_studioLayerLockButtons.TryGetValue(l,out var lockButton)) {
                lockButton.Content=StudioIcons.Image(layerEditable?"part:timeline_open_padlock_normal":"part:timeline_closed_padlock_normal",18);
                ToolTip.SetTip(lockButton,layerEditable?"锁定图层":"解锁图层");
            }
            if (_studioLayerRowLabels.TryGetValue(l,out var rowLabel))
                rowLabel.Background=Brush(layerActive?"#DDE6F2":"#F7F8FA");
            for(int f=start;f<=end;f++) {
                if (!_studioCelButtons.TryGetValue((l,f),out var cell) ||
                    !matrixCels.TryGetValue((l,f), out StudioCelUiItem? celState)) continue;
                int kind=celState.Kind;
                bool activeCel=celState.IsActive;
                if (cell.Tag is not ValueTuple<int,int,int> old || old.Item3!=kind || cell.Classes.Contains("active-cel")!=activeCel) {
                    cell.Content=StudioIcons.Image(kind==2?"part:timeline_both_links_active":kind==1?(activeCel?"part:timeline_keyframe_active":"part:timeline_keyframe_normal"):(activeCel?"part:timeline_empty_frame_active":"part:timeline_empty_frame_normal"),12);
                    if(activeCel) cell.Classes.Add("active-cel"); else cell.Classes.Remove("active-cel");
                    cell.Tag=(l,f,kind);
                    cell.Background=Brush(activeCel?"#C7D9F1":"#F7F8FA");
                    ToolTip.SetTip(cell,$"第 {f} 帧 · "+(kind==2?"链接帧":kind==1?"有内容":"空白")+" · 拖动移动画格；Ctrl+拖动复制；Shift 连选；右键画格操作");
                }
            }
        }
        foreach (var header in StudioMatrixHeader.Children.OfType<Button>()) {
            if (header.Tag is int target) header.Background=Brush(target==frame?"#C7D9F1":"#EEF1F5");
        }
        if (_studioMatrixActiveLayer != selected && _studioLayerRowLabels.TryGetValue(selected, out var activeLabel)) {
            _studioMatrixActiveLayer=selected;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                if (_studioUiState.TimelineExpanded && _studioMatrixActiveLayer==selected) activeLabel.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
        // Paint the base cel selection once and preserve a live drag target.
        // Frame ranges are highlighted on the frame strip, never on cels.
        if (_studioCelCapturedButton is not null)
            PaintStudioCelDragTarget(_studioCelDrop);
        else
            PaintStudioNativeCelRange();
        string tags=state.MatrixTagSummary;
        ToolTip.SetTip(StudioCelMatrix,"时间轴画格支持 Shift 连选、拖动跨图层移动、Ctrl 拖动复制；点击帧编号切换帧。"+(tags.Length>0?"动画标签："+tags:""));
    }
    private void SyncStudioCelMatrix(JsonElement root)
    {
        if (IsYeGuoNativeCanvasMode && _studioNativeDocument != null)
            root = BuildYeGuoNativeTimelineState();
        UpdateStudioNativeCelRange(root);
        _studioUiState.MatrixFrameCount = root.GetProperty("frames").GetInt32();
        int previousLayerCount = _studioUiState.MatrixLayerCount;
        _studioUiState.MatrixLayerCount = root.GetProperty("layers").GetArrayLength();
        if (!_studioUiState.TimelineUserSized && previousLayerCount != _studioUiState.MatrixLayerCount) ApplyResponsiveStudioTimeline();
        if (!_studioUiState.TimelineExpanded) return;
        int frame=root.GetProperty("frame").GetInt32(),count=root.GetProperty("frames").GetInt32(),start=(Math.Max(1,frame)-1)/16*16+1,end=Math.Min(count,start+15);
        var layers=root.GetProperty("layers");var cells=root.GetProperty("celMatrix");
        _studioUiState.MatrixFrameStart = start;
        _studioUiState.MatrixFrameEnd = end;
        _studioUiState.MatrixCurrentFrame = frame;
        _studioUiState.MatrixLayers.Clear();
        _studioUiState.MatrixCels.Clear();
        for (int l=0;l<layers.GetArrayLength();l++)
        {
            _studioUiState.MatrixLayers.Add(new StudioCelLayerUiItem(
                l,
                layers[l].TryGetProperty("id", out var layerId) ? layerId.GetInt32() : layers[l].GetProperty("index").GetInt32(),
                layers[l].GetProperty("name").GetString() ?? "",
                layers[l].GetProperty("visible").GetBoolean(),
                layers[l].GetProperty("editable").GetBoolean(),
                layers[l].GetProperty("active").GetBoolean()));
            for (int f=start;f<=end;f++)
            {
                int kind = cells[l][f-1].GetInt32();
                _studioUiState.MatrixCels.Add(new StudioCelUiItem(l, f, kind, layers[l].GetProperty("active").GetBoolean() && f == frame));
            }
        }
        SyncYeGuoNativeLayerState(layers);
        _studioUiState.MatrixTagSummary = string.Join(" · ", root.GetProperty("tags").EnumerateArray().Select(x => (x.GetProperty("name").GetString() ?? "标签") + " " + x.GetProperty("from").GetInt32() + "–" + x.GetProperty("to").GetInt32()));
        ApplyStudioCelMatrixState();
    }
}
