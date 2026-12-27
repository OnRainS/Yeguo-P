using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YeGuo.Light.Core;
using YeGuo.Light.Protocol.Abstractions;

namespace YeGuo.Light.Desktop
{
    internal sealed class DressWindow : Window
    {
        private readonly IGameBridge _service;
        private readonly long _actorId;
        private readonly TextBox _code = new TextBox { TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 64 };
        private readonly TextBox _name = new TextBox { Text = "我的穿搭" };
        private readonly WrapPanel _cards = new WrapPanel();
        private int _previewGeneration;
        private string _selectedName; private Button _deleteAction; private bool _confirmDelete; private readonly TextBlock _status=new TextBlock { TextWrapping=TextWrapping.Wrap, FontSize=12, Margin=new Thickness(0,4,0,4) };
        private readonly string _root = LightPaths.Personal;
        public string Command { get; private set; }
        public event Action<int[]> ApplyRequested;

        public DressWindow(long actorId, IGameBridge service)
        {
            _actorId = actorId; _service = service;
            Title = "我的穿搭"; Width = 880; Height = 600; MinHeight=570; MinWidth=760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ConsoleStyle.Background; FontSize = 14;
            var root = new DockPanel { Margin = new Thickness(24) };
            var heading = new TextBlock { Text = "我的穿搭", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,18) };
            DockPanel.SetDock(heading,Dock.Top); root.Children.Add(heading);
            var editor = new StackPanel { Width = 230, Margin = new Thickness(20,0,0,0) };
            var sidebar = new DockPanel { Width=246, Margin=new Thickness(20,0,0,0), LastChildFill=true };
            DockPanel.SetDock(sidebar,Dock.Right); root.Children.Add(sidebar);
            editor.Width=double.NaN; editor.Margin=new Thickness(0);
            var footer=new StackPanel { Margin=new Thickness(0,12,0,0) };
            DockPanel.SetDock(footer,Dock.Bottom); sidebar.Children.Add(footer);
            footer.Children.Add(new Border { Height=1, Background=new SolidColorBrush(Color.FromRgb(211,219,227)), Margin=new Thickness(0,0,0,8) });
            _deleteAction=IconAction("删除","trash",()=>{if(_selectedName!=null)DeleteOutfit(_selectedName);});
            _deleteAction.Background=new SolidColorBrush(Color.FromRgb(250,229,229));
            _deleteAction.Foreground=new SolidColorBrush(Color.FromRgb(166,52,57));
            _deleteAction.IsEnabled=false;
            footer.Children.Add(_status); var bottom=new System.Windows.Controls.Primitives.UniformGrid { Columns=2 }; bottom.Children.Add(IconAction("恢复","restore",RestoreOriginal)); bottom.Children.Add(_deleteAction); footer.Children.Add(bottom);
            sidebar.Children.Add(new ScrollViewer { Content=editor, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
            editor.Children.Add(new TextBlock { Text = "穿搭名称", Margin = new Thickness(0,0,0,6) });
            ConsoleStyle.Field(_name); editor.Children.Add(_name); _name.TextChanged += (sender,e)=>{CancelDelete();};
            editor.Children.Add(new TextBlock { Text = "换装口令", Margin = new Thickness(0,16,0,6) });
            ConsoleStyle.Field(_code); editor.Children.Add(_code);
            _code.TextChanged += (sender,e) => { string parsedName, parsedCode; if(BlueprintCodec.TryExtractNamedShare(_code.Text,out parsedName,out parsedCode) && BlueprintCodec.TryParse(parsedCode,out _)) { _name.Text=parsedName; _code.Text=parsedCode; } };
            int[] current;
            if (_service.TryGetEffectiveOutfit(actorId,out current)) _code.Text = BlueprintCodec.FormatShare(new OutfitState { Slots=current },false);
            var primary=new System.Windows.Controls.Primitives.UniformGrid { Columns=2, Margin=new Thickness(0,8,0,0) };
            primary.Children.Add(IconAction("应用","check",()=>Run(()=>{int[] ids;string name,code;if(BlueprintCodec.TryExtractNamedShare(_code.Text,out name,out code)){_name.Text=name;_code.Text=code;}if(!BlueprintCodec.TryParse(_code.Text,out ids))throw new InvalidDataException("口令无效");Accept(ids);}),true));
            primary.Children.Add(IconAction("保存","save",SaveOutfit));
            editor.Children.Add(primary);
            root.Children.Add(new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Closed += (_, __) => ++_previewGeneration;
            Content = root; RefreshCards();
        }
        private static StackPanel IconLabel(string label,string icon) {
            string geometry=icon=="check"?"M5,12 L10,17 L19,7":icon=="save"?"M5,3 H16 L21,8 V21 H3 V3 Z M7,3 V9 H16 V3 M7,21 V14 H17 V21":icon=="restore"?"M3,12 A9,9 0 1 1 6,19 M3,4 V12 H11":"M3,6 H21 M9,6 V3 H15 V6 M5,6 L6,21 H18 L19,6 M10,10 V17 M14,10 V17";
            var path=new System.Windows.Shapes.Path { Data=Geometry.Parse(geometry), Width=16,Height=16,Stretch=Stretch.Uniform,StrokeThickness=1.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Margin=new Thickness(0,0,6,0) };
            path.SetBinding(System.Windows.Shapes.Path.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});
            var panel=new StackPanel { Orientation=Orientation.Horizontal }; panel.Children.Add(path); panel.Children.Add(new TextBlock { Text=label,VerticalAlignment=VerticalAlignment.Center }); return panel;
        }
        private static Button IconAction(string label,string icon,Action action,bool primary=false) {
            var button=ConsoleStyle.Action(label,action,primary); button.Content=IconLabel(label,icon);button.Margin=new Thickness(3,4,3,0);button.Height=36;return button;
        }
        private void RefreshCards()
        {
            _cards.Children.Clear(); _selectedName=null; _deleteAction.IsEnabled=false; CancelDelete();
            int generation = ++_previewGeneration;
            foreach (var name in DressBlueprint.List(_root,_actorId))
            {
                string share;
                try { share = DressBlueprint.LoadShare(_root, _actorId, name); }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException ||
                    ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    // One damaged file must not prevent the remaining cards from loading.
                    _cards.Children.Add(new TextBlock { Text = name + "\n穿搭文件无法读取",
                        ToolTip = ex.Message, Width = 168, Height = 208, Margin = new Thickness(4),
                        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                        TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.Gray });
                    continue;
                }
                var item = ConsoleStyle.Action(name, () => { _selectedName=name; _code.Text = share; _name.Text = name; _deleteAction.IsEnabled=true; CancelDelete(); _status.Text=""; foreach(var child in _cards.Children) if(child is Button card) card.Background=Equals(card.Tag,name)?new SolidColorBrush(Color.FromRgb(211,232,239)):Brushes.White; });
                item.Width = 168; item.Height = 208; item.Margin = new Thickness(4); item.Tag=name;
                var content = new StackPanel { Width = 154, HorizontalAlignment = HorizontalAlignment.Center };
                var preview = new Grid { Width = 142, Height = 168, Margin = new Thickness(0,0,0,8) };
                var image = new Image { Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                var cache = PreviewCachePath(share);
                image.Source = LoadCachedPreview(cache);
                if (image.Source != null) preview.Children.Add(image);
                else
                {
                    // A local lookup can complete synchronously. Install a single status
                    // first, then replace it on success or change its text on failure.
                    var status = new TextBlock { Text = "正在生成预览…", Foreground = Brushes.Gray,
                        FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center, MaxWidth = 136 };
                    preview.Children.Add(status);
                    QueuePreview(share, cache, image, preview, status, generation);
                }
                content.Children.Add(preview);
                content.Children.Add(new TextBlock { Text = name, FontSize = 12, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 154 });
                item.Content = content;
                _cards.Children.Add(item);
            }
            if (_cards.Children.Count == 0) _cards.Children.Add(new TextBlock { Text = "暂无收藏", Foreground = Brushes.Gray, Margin = new Thickness(8) });
        }
        private void RestoreOriginal() {
            Run(()=>{
                int[] ids;
                if(!_service.TryGetOriginalOutfit(_actorId,out ids) || ids==null || ids.Length!=10)
                    throw new InvalidOperationException("尚未记录原始穿搭，请重新进入游戏后重试");
                _selectedName=null;
                _name.Text="我的穿搭";
                _code.Text=BlueprintCodec.FormatShare(new OutfitState { Slots=ids },false);
                _deleteAction.IsEnabled=false;
                CancelDelete();
                foreach(var child in _cards.Children) if(child is Button card)card.Background=Brushes.White;
                Accept(ids);
                Status("已恢复原始穿搭");
            });
        }
        private void SaveAsOutfit() { SaveOutfitCore(true); }
        private void SaveOutfit() { SaveOutfitCore(false); }
        private void SaveOutfitCore(bool saveAs) {
            try {
                string name=_name.Text.Trim();
                string file=DressBlueprint.GetFile(_root,_actorId,name);
                // Saving a new outfit must never silently overwrite or rename the
                // selected card. Explicitly reject duplicate names instead.
                if(File.Exists(file)) { Status("名称已存在，请换一个名称",true); return; }
                DressBlueprint.SaveShare(_root,_actorId,name,_code.Text);
                RefreshCards();SelectSaved(name);Status("已保存");
            } catch(Exception ex) { Status(ex.Message,true); }
        }
        private void Status(string message,bool error=false) {
            _status.Text=message; _status.Foreground=new SolidColorBrush(error?Color.FromRgb(166,52,57):Color.FromRgb(43,81,113));
        }
        private void CancelDelete() { _confirmDelete=false; _deleteAction.Content=IconLabel("删除","trash"); }
        private void SelectSaved(string name) {
            foreach(var child in _cards.Children) if(child is Button card && Equals(card.Tag,name)) { card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break; }
        }
        private void RenameOutfit(string oldName) {
            try {
                string next=_name.Text.Trim(); if(next==oldName)return;
                string source=DressBlueprint.GetFile(_root,_actorId,oldName), target=DressBlueprint.GetFile(_root,_actorId,next);
                if(File.Exists(target)) { Status("已存在同名穿搭，请修改名称。",true); return; }
                File.Move(source,target); RefreshCards(); SelectSaved(next); Status("名称已保存");
            } catch(Exception ex) { Status(ex.Message,true); }
        }
        private void DeleteOutfit(string name) {
            if(!_confirmDelete) { _confirmDelete=true; _deleteAction.Content=IconLabel("确认删除","trash"); Status("再次点击确认删除；选择其他穿搭可取消。",true); return; }
            try { File.Delete(DressBlueprint.GetFile(_root,_actorId,name)); RefreshCards(); Status("已删除穿搭"); }
            catch(Exception ex) { CancelDelete(); Status(ex.Message,true); }
        }
        private static BitmapSource LoadCachedPreview(string cache)
        {
            if (!File.Exists(cache)) return null;
            try
            {
                using (var stream = File.OpenRead(cache))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap.PixelWidth == 100 && bitmap.PixelHeight == 150 ? bitmap : null;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException ||
                ex is FileFormatException || ex is ArgumentException || ex is System.Runtime.InteropServices.COMException)
            { return null; }
        }

        private async void QueuePreview(string share, string cache, Image image, Grid preview,
            TextBlock status, int generation)
        {
            try
            {
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (generation != _previewGeneration) return;
                bool rendered = await OutfitPreviewRenderer.Render(share, cache);
                if (generation != _previewGeneration) return;
                if (!rendered) { status.Text = "素材缺失"; return; }
                image.Source = LoadCachedPreview(cache);
                if (image.Source == null) { status.Text = "预览读取失败"; return; }
                preview.Children.Clear();
                preview.Children.Add(image);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Outfit preview: " + ex);
                if (generation != _previewGeneration) return;
                status.Text = "预览失败";
                status.ToolTip = ex.Message;
            }
        }
        private string PreviewCachePath(string share)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var key = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(share))).Replace("-", "");
                return Path.Combine(LightPaths.Cache, "OutfitPreviews", "p-layers-v3", key + ".png");
            }
        }
        private void Run(Action action) { try { action(); } catch(Exception ex) { Status(ex.Message,true); } }
        private void Accept(int[] slots) { ApplyRequested?.Invoke(slots); }
    }

    internal static class ConsoleStyle
    {
        internal static readonly Brush Background = new SolidColorBrush(Color.FromRgb(235,239,243));
        internal static void Field(TextBox field) { field.Padding = new Thickness(10,7,10,7); field.BorderBrush = new SolidColorBrush(Color.FromRgb(210,219,226)); field.Background = Brushes.White; }

        internal static void Dialog(Window window)
        {
            window.Background=Background;
            window.FontFamily=new FontFamily("Microsoft YaHei UI");
            window.FontSize=13;
            window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            window.ResizeMode=ResizeMode.NoResize;
        }
        internal static void Notice(Window owner, string message, string title="提示")
        {
            var window=new Window { Owner=owner,Title=title,Width=400,SizeToContent=SizeToContent.Height,MinHeight=164 };
            Dialog(window);
            var body=new StackPanel { Margin=new Thickness(24) };
            body.Children.Add(new TextBlock { Text=title,FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,12) });
            body.Children.Add(new TextBlock { Text=message,TextWrapping=TextWrapping.Wrap,Foreground=new SolidColorBrush(Color.FromRgb(70,79,90)),Margin=new Thickness(0,0,0,12) });
            var button=Action("确定",()=>window.Close(),true);
            button.Width=96;button.HorizontalAlignment=HorizontalAlignment.Right;
            body.Children.Add(button);window.Content=body;window.ShowDialog();
        }
        internal static Button Action(string label, Action action, bool primary = false)
        {
            var b = new Button { Content=label, Height=38, Margin=new Thickness(0,8,0,0), Background=primary ? new SolidColorBrush(Color.FromRgb(49,145,170)) : Brushes.White, Foreground=primary ? Brushes.White : new SolidColorBrush(Color.FromRgb(48,54,62)), Cursor=System.Windows.Input.Cursors.Hand };
            var t = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.CornerRadiusProperty,new CornerRadius(10)); border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter)); cp.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center); cp.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center); border.AppendChild(cp); t.VisualTree=border;
            var hover = new Trigger { Property=UIElement.IsMouseOverProperty, Value=true }; hover.Setters.Add(new Setter(UIElement.OpacityProperty,.8)); t.Triggers.Add(hover); var disabled=new Trigger { Property=UIElement.IsEnabledProperty,Value=false }; disabled.Setters.Add(new Setter(UIElement.OpacityProperty,.42)); t.Triggers.Add(disabled); b.Template=t; if (action != null) b.Click += (o,e) => action(); return b;
        }
    }
}
