using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private ContextMenu? _studioDocumentMenu;
    private int _studioContextViewIndex = -1;
    private readonly List<int> _studioDocumentOrder=new();
    private static string StudioTabDisplayName(string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name, @"^yeguo_(cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)_([mf])_compact_\d{8}_\d{6}_[a-f0-9]+\.ase$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? BeginnerStudyGuide.PartName(match.Groups[1].Value) + " · " + (match.Groups[2].Value == "m" ? "男款" : "女款") : name;
    }
    private void AddStudioViewOperations(ContextMenu menu)
    {
        var duplicate = new MenuItem { Header = "复制视图" };
        duplicate.Click += async (_, _) => await StudioCommandAsync("view-duplicate");

        var split = new MenuItem { Header = "分屏" };
        foreach (var item in new[]
        {
            ("向左分屏", "left"),
            ("向右分屏", "right"),
            ("向上分屏", "top"),
            ("向下分屏", "bottom")
        })
        {
            var command = new MenuItem { Header = item.Item1, Tag = item.Item2 };
            command.Click += async (_, _) =>
            {
                if (_studioContextViewIndex < 0) return;
                await StudioCommandAsync("view-split", $"{_studioContextViewIndex} {item.Item2}");
            };
            split.Items.Add(command);
        }

        menu.Items.Insert(0, new Separator());
        menu.Items.Insert(0, split);
        menu.Items.Insert(0, duplicate);
    }

    private void UpdateStudioDocumentCommandVisibility(bool studio)
    {
        bool visible = studio && StudioDocumentTabs.Children.Count > 0;
        // Undo, Redo and Save already exist in the native Edit/File menus and shortcuts.
        // Keep their named controls for state tracking, but remove duplicate top-bar buttons.
        StudioUndoButton.IsVisible = StudioRedoButton.IsVisible = StudioSaveButton.IsVisible = false;
        StudioFocusButton.IsVisible = visible;
        StudioPublishFlyoutButton.IsVisible = StudioPublishShell.IsVisible = visible;
    }

    private void SyncStudioWorkspaceViews(JsonElement views)
    {
        string signature="views:"+views.GetRawText();
        StudioDocumentScroll.IsVisible=views.GetArrayLength()>0;
        UpdateStudioDocumentCommandVisibility(_studioUiState.StudioMode);
        if(signature==_studioDocumentSignature && StudioDocumentTabs.Children.Count>0)return;
        _studioDocumentSignature=signature;
        StudioDocumentTabs.Children.Clear();

        var current=views.EnumerateArray().ToArray();
        var counts=current.Where(x=>x.GetProperty("documentId").GetInt32()>0)
            .GroupBy(x=>x.GetProperty("documentId").GetInt32())
            .ToDictionary(g=>g.Key,g=>g.Count());
        foreach(var view in current)
        {
            int index=view.GetProperty("index").GetInt32();
            int documentId=view.GetProperty("documentId").GetInt32();
            int number=view.TryGetProperty("number",out var numberElement)?numberElement.GetInt32():1;
            bool active=view.GetProperty("active").GetBoolean();
            bool dirty=view.TryGetProperty("dirty",out var changed)&&changed.GetBoolean();
            string name=view.GetProperty("name").GetString()??"未命名工程";
            bool isDocument=documentId>0;
            bool multiple=isDocument&&counts.TryGetValue(documentId,out int count)&&count>1;
            string displayName=StudioTabDisplayName(name);
            string label=multiple?$"{displayName} · 视图 {number}":displayName;

            var tabShell = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Background = Brush(active ? "#252A34" : "#FFFFFF"),
                BorderBrush = Brush(active ? "#252A34" : "#E1E5EC"),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Tag = index
            };
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,30"), ColumnSpacing = 0, Tag = index };
            var select = new Button
            {
                Content = new TextBlock { Text = (dirty ? "● " : "") + label, MaxWidth = 208, TextTrimming = TextTrimming.CharacterEllipsis },
                MinWidth = 96, MaxWidth = 240, Height = 30, MinHeight = 30, Padding = new Thickness(8, 0),
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = Brush(active ? "#FFFFFF" : "#303642")
            };
            AutomationProperties.SetName(select, label + (dirty ? " · 未保存" : ""));
            ToolTip.SetTip(select, name + (dirty ? " · 未保存" : "") + " · 右键文档操作");
            select.Click += async (_, _) => await StudioCommandAsync("view-select", index.ToString(CultureInfo.InvariantCulture));
            if (_studioDocumentMenu != null)
            {
                select.ContextRequested += async (_, e) =>
                {
                    e.Handled = true;
                    _studioContextViewIndex = index;
                    await StudioCommandAsync("view-select", index.ToString(CultureInfo.InvariantCulture));
                    _studioDocumentMenu?.Open(select);
                };
            }
            body.Children.Add(select);

            var close = new Button
            {
                Content = "×", Width = 30, Height = 30, MinHeight = 30, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = Brush(active ? "#CBD5E1" : "#64748B")
            };
            AutomationProperties.SetName(close,"关闭 "+label);
            ToolTip.SetTip(close,!isDocument?"关闭这个工作区视图":multiple?"关闭这个视图，不关闭文档":"关闭 "+name+"；未保存时会询问保存");
            close.Click+=async(_,_)=>
            {
                if(!isDocument || multiple) await StudioCommandAsync("view-close",index.ToString(CultureInfo.InvariantCulture));
                else await CloseStudioDocumentAsync(documentId);
            };
            Grid.SetColumn(close,1);
            body.Children.Add(close);
            tabShell.Child=body;
            StudioDocumentTabs.Children.Add(tabShell);

            if(active)
            {
                if(_studioUiState.StudioMode)
                {
                    ApplyStudioPanelLayout(true);
                    InspectorPanel.IsVisible=!_studioUiState.StudioFocus&&(!IsStudioPreviewFloating||StudioInspectorAuxiliaryOpen);
                }
                Dispatcher.UIThread.Post(()=>select.BringIntoView());
            }
        }
        UpdateStudioDocumentCommandVisibility(_studioUiState.StudioMode);
    }
    private void SyncStudioDocuments(JsonElement root)
    {
        var docs=root.GetProperty("documents");
        if (root.TryGetProperty("views", out var views) && views.ValueKind == JsonValueKind.Array && views.GetArrayLength() > 0)
        {
            SyncStudioWorkspaceViews(views);
            return;
        }
        string signature=docs.GetRawText();
        StudioDocumentScroll.IsVisible=docs.GetArrayLength()>0;
        UpdateStudioDocumentCommandVisibility(_studioUiState.StudioMode);
        if(signature==_studioDocumentSignature && StudioDocumentTabs.Children.Count>0)return;
        _studioDocumentSignature=signature;StudioDocumentTabs.Children.Clear();
        var current=docs.EnumerateArray().ToArray();
        if (_studioUiState.StudioMode && current.Length == 0)
        {
            ApplyStudioPanelLayout(true);
            InspectorPanel.IsVisible = false;
        }
        _studioDocumentOrder.RemoveAll(id=>!current.Any(x=>x.GetProperty("id").GetInt32()==id));
        foreach(var entry in current){int id=entry.GetProperty("id").GetInt32();if(!_studioDocumentOrder.Contains(id))_studioDocumentOrder.Add(id);}
        foreach(var doc in current.OrderBy(x=>_studioDocumentOrder.IndexOf(x.GetProperty("id").GetInt32()))) {
            int id=doc.GetProperty("id").GetInt32();bool active=doc.GetProperty("active").GetBoolean();
            string name=doc.GetProperty("name").GetString()??"未命名工程";
            bool dirty=doc.TryGetProperty("dirty",out var changed)&&changed.GetBoolean();
            var body=new Grid {ColumnDefinitions=new ColumnDefinitions("*,32"),ColumnSpacing=0};
            var select=new Button {Content=new TextBlock {Text=(dirty?"● ":"")+StudioTabDisplayName(name),MaxWidth=208,TextTrimming=TextTrimming.CharacterEllipsis},MinWidth=96,MaxWidth=240,Height=32,MinHeight=32,Padding=new Thickness(8,0),CornerRadius=new CornerRadius(8,0,0,8),Background=Brush(active?"#252A34":"#FFFFFF"),Foreground=Brush(active?"#FFFFFF":"#303642")};
            AutomationProperties.SetName(select,name+(dirty?" · 未保存":""));
            ToolTip.SetTip(select,name+(dirty?" · 未保存":"")+" · 右键文档操作");
            select.Click+=async(_,_)=>await StudioCommandAsync("document",id.ToString(CultureInfo.InvariantCulture));
            // Each tab owns a menu, so a right click always targets that tab's document.
            if(_studioDocumentMenu!=null) {
                select.ContextRequested+=async(_,e)=>{e.Handled=true;_studioContextViewIndex=-1;await StudioCommandAsync("document",id.ToString(CultureInfo.InvariantCulture));
                    foreach(var child in StudioDocumentTabs.Children)if(child is Grid row && row.Tag is int target && target==id && row.Children[0] is Control anchor){_studioDocumentMenu?.Open(anchor);break;}};
            }
            body.Tag=id;body.Children.Add(select);
            var close=new Button {Content="×",Width=32,Height=32,MinHeight=32,Padding=new Thickness(0),CornerRadius=new CornerRadius(0,8,8,0),Background=Brush(active?"#252A34":"#FFFFFF"),Foreground=Brush(active?"#FFFFFF":"#303642")};
            AutomationProperties.SetName(close,"关闭 "+name);
            ToolTip.SetTip(close,"关闭 "+name+"；未保存时会询问保存");
            close.Click+=async(_,_)=>await CloseStudioDocumentAsync(id);
            Grid.SetColumn(close,1);body.Children.Add(close);StudioDocumentTabs.Children.Add(body);
            UpdateStudioDocumentCommandVisibility(_studioUiState.StudioMode);
            if (active && _studioUiState.StudioMode)
            {
                ApplyStudioPanelLayout(true);
                InspectorPanel.IsVisible = !_studioUiState.StudioFocus && (!IsStudioPreviewFloating || StudioInspectorAuxiliaryOpen);
            }
            if(active)Dispatcher.UIThread.Post(()=>select.BringIntoView());

        }
    }
}
