using System;
using System.IO;
using System.Threading.Tasks;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private string _studioNewRequest="";
    private bool _studioNewDialogOpen;
    private void CheckStudioNewDocumentRequest(LibreSpriteBridge bridge)
    {
        try {
            string request=LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath,"new-document-request.txt"));
            if(request.Length==0 || request==_studioNewRequest)return;
            _studioNewRequest=request;_ = ShowStudioNewDocumentAsync();
        }catch(IOException){}
    }
    private (int Width,int Height,int Mode,int Background) StudioNewDocumentDefaults()
    {
        int width=240,height=250,mode=0,background=0;
        try
        {
            if(!string.IsNullOrWhiteSpace(_studioInterfaceText))
            {
                using var json=JsonDocument.Parse(_studioInterfaceText);
                if(json.RootElement.TryGetProperty("settings",out var settings))
                {
                    if(settings.TryGetProperty("new-file-width",out var w)) width=Math.Clamp(w.GetInt32(),1,65535);
                    if(settings.TryGetProperty("new-file-height",out var h)) height=Math.Clamp(h.GetInt32(),1,65535);
                    if(settings.TryGetProperty("new-file-mode",out var m)) mode=Math.Clamp(m.GetInt32(),0,2);
                    if(settings.TryGetProperty("new-file-background",out var b)) background=Math.Clamp(b.GetInt32(),0,2);
                }
            }
        }
        catch(JsonException) { }
        return (width,height,mode,background);
    }
    private async Task ShowStudioNewDocumentAsync()
    {
        if(_studioNewDialogOpen)return;_studioNewDialogOpen=true;
        try {
            var dialog=new Window {Title="新建画布",Width=432,Height=448,MinWidth=352,MinHeight=352,WindowStartupLocation=WindowStartupLocation.CenterOwner,CanResize=true,Background=Brush("#F4F5F7")};
            DialogUiStyles.Apply(dialog);
            var defaults=StudioNewDocumentDefaults();
            var width=new NumericUpDown {Minimum=1,Maximum=65535,Value=defaults.Width,Height=32,MinHeight=32,FormatString="0"};
            var height=new NumericUpDown {Minimum=1,Maximum=65535,Value=defaults.Height,Height=32,MinHeight=32,FormatString="0"};
            var mode=new ComboBox {ItemsSource=new[]{"RGBA（推荐）","灰度","索引色"},SelectedIndex=defaults.Mode,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=32};
            var background=new ComboBox {ItemsSource=new[]{"透明（推荐）","白色","黑色"},SelectedIndex=defaults.Background,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=32};
            var content=new StackPanel {Spacing=8};
            content.Children.Add(new TextBlock {Text="新建空白画布",FontSize=18,FontWeight=Avalonia.Media.FontWeight.SemiBold});
            content.Children.Add(new TextBlock {Text="用于自由绘画；不会替换已经打开的工程。",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
            var dimensions=new Grid {ColumnDefinitions=new ColumnDefinitions("*,*"),ColumnSpacing=8};
            var w=new StackPanel {Spacing=8};w.Children.Add(new TextBlock {Text="宽度（像素）"});w.Children.Add(width);
            var h=new StackPanel {Spacing=8};h.Children.Add(new TextBlock {Text="高度（像素）"});h.Children.Add(height);Grid.SetColumn(h,1);dimensions.Children.Add(w);dimensions.Children.Add(h);content.Children.Add(dimensions);
            content.Children.Add(new TextBlock {Text="颜色模式"});content.Children.Add(mode);content.Children.Add(new TextBlock {Text="背景"});content.Children.Add(background);
            content.Children.Add(new TextBlock {Text="制作可试穿服装请使用工作台的分层模板。空白画布不直接参与试穿。",TextWrapping=Avalonia.Media.TextWrapping.Wrap,Foreground=Brush("#727B8A")});
            var buttons=new StackPanel {Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=new Button {Content="取消",MinWidth=80,Height=32};var create=new Button {Content="创建画布",MinWidth=104,Height=32,Background=Brush("#252A34"),Foreground=Brush("#FFFFFF")};
            cancel.Click+=(_,_)=>dialog.Close(false);create.Click+=(_,_)=>dialog.Close(true);buttons.Children.Add(cancel);buttons.Children.Add(create);
            var layout=new Grid {RowDefinitions=new RowDefinitions("*,Auto"),RowSpacing=16,Margin=new Thickness(24)};
            layout.Children.Add(new ScrollViewer {Content=content,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto});Grid.SetRow(buttons,1);layout.Children.Add(buttons);dialog.Content=layout;
            dialog.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){dialog.Close(false);e.Handled=true;}};
            if(await dialog.ShowDialog<bool>(this)) await StudioCommandAsync("new-document",$"{(int)(width.Value??240)} {(int)(height.Value??250)} {mode.SelectedIndex} {background.SelectedIndex}");
        }finally{_studioNewDialogOpen=false;}
    }
}
