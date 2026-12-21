using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json.Linq;
using System.Threading.Tasks;
using YeGuo.Light.Protocol.Abstractions;
using CefSharp;
using Yeguo.Flash;
using Yeguo.Flash.Handlers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using YeGuo.Light.Core;

namespace YeGuo.Light.Desktop
{
    public sealed class MainWindow : Window
    {
        private readonly ModuleHost _host;
        private readonly TextBlock _status;
        private readonly TextBox _log;
        private readonly ContentControl _flashPanel;
        private ChromiumFlashBrowser _browser;
        private bool _cefStarted;
        private readonly IGameBridgeFactory _bridgeFactory;
        private readonly IGameBridge _bridge;
        private bool _proxyEnabled;
        private bool _protocolEventsAttached;
        private DressWindow _dressWindow;
        private string _selectedUrl;
        private Border _channelScreen;
        private Grid _gameScreen;
        private TextBlock _titleText;
        private TabControl _tabs;
        private Button _backButton;
        private DockPanel _rootPanel;
        private TabItem _gameTab;
        private int _officialNavigationVersion;
        private volatile bool _partnerViewportEnabled = true;
        private const string GameUrl = "https://www.picatown.com/info/";
        // Official Flash viewport's original CSS-pixel dimensions.
        private const double OfficialGameWidth = 950;
        private const double OfficialGameHeight = 562;
        private const double LauncherWidth = OfficialGameWidth;
        private const double LauncherHeight = OfficialGameHeight + 34;
        public MainWindow(string initialChannel = null, bool embedded = false)
        {
            _bridgeFactory = PrivateBridgeLoader.LoadFactory(); _bridge = _bridgeFactory.Create();
            Title = "YeGuo Light";
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            MinWidth = 800;
            MinHeight = 500;
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Icon.ico"));
            Background = new SolidColorBrush(Color.FromRgb(246,247,249)); WindowStyle = WindowStyle.None;
            var root = new DockPanel { Margin = new Thickness(0), Width = LauncherWidth, Height = LauncherHeight };
            if (embedded)
            {
                SizeToContent = SizeToContent.Manual;
                MinWidth = 0; MinHeight = 0;
                Width = LauncherWidth; Height = LauncherHeight;
                root.Width = double.NaN; root.Height = double.NaN;
            }
            _rootPanel = root;
            Content = root;
            var toolbar = new DockPanel
            {
                Height = 34,
                Background = new SolidColorBrush(Color.FromRgb(246,247,249)),
                LastChildFill = false
            };
            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);
            if (embedded) toolbar.Visibility = Visibility.Collapsed;
            var title = new TextBlock
            {
                Text = "YeGuo Light", Foreground = new SolidColorBrush(Color.FromRgb(54,60,68)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 22, 0)
            };
            _titleText = title;
            // Embedded icon works in both development and clean published builds.
            {
                var decoder = new System.Windows.Media.Imaging.IconBitmapDecoder(new Uri("pack://application:,,,/Assets/Icon.ico"), System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var frame = System.Linq.Enumerable.First(System.Linq.Enumerable.OrderByDescending(decoder.Frames, f => f.PixelWidth));
                var brand = new Image { Source = frame, Width = 24, Height = 24, Margin = new Thickness(10,0,0,0), VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true, UseLayoutRounding = true };
                RenderOptions.SetBitmapScalingMode(brand, BitmapScalingMode.HighQuality);
                toolbar.Children.Add(brand);
                brand.MouseLeftButtonDown += (o,e) => DragMove();
                title.Margin = new Thickness(7,0,22,0);
            }
            toolbar.Children.Add(title); toolbar.MouseLeftButtonDown += (o,e) => { if (e.OriginalSource == toolbar || e.OriginalSource == title) DragMove(); };
            var dressButton = new Button { Content = "换装", Padding = new Thickness(12, 3, 12, 3),
                Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
            dressButton.Click += delegate
            {
                if (!_bridge.CanApplyLocalOutfit)
                {
                    ConsoleStyle.Notice(this, "需要先进入游戏并建立本地协议代理连接，才能执行本地换装。", "本地换装");
                    return;
                }
                if (!_bridge.ActorId.HasValue)
                {
                    ConsoleStyle.Notice(this, "尚未识别当前角色，请进入游戏后重试。", "本地换装");
                    return;
                }
                if (_dressWindow != null)
                {
                    _dressWindow.Activate();
                    return;
                }
                var editor = new DressWindow(_bridge.ActorId.Value, _bridge) { Owner = this };
                _dressWindow = editor;
                editor.Closed += delegate { if (ReferenceEquals(_dressWindow, editor)) _dressWindow = null; };
                editor.ApplyRequested += async command =>
                {
                    try
                    {
                        await _bridge.ApplyLocalOutfitAsync(_bridge.ActorId.Value, command, "Light.Dress.LocalAppearance");
                        Log("Local Dress sent to Flash (not upstream server).");
                    }
                    catch (Exception ex)
                    {
                        Log("Local Dress failed: " + ex.Message);
                        ConsoleStyle.Notice(editor, ex.Message, "本地换装失败");
                    }
                };
                editor.Show();
            };
            IconChrome(dressButton,"shirt","换装"); DockPanel.SetDock(dressButton, Dock.Right); toolbar.Children.Add(dressButton);
            _backButton = new Button
            {
                Content = "返回渠道",
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_backButton, Dock.Right);
            IconChrome(_backButton,"house","返回渠道"); toolbar.Children.Add(_backButton); var close = new Button { Content = "×", Width = 42 }; IconChrome(close,"x","关闭"); DockPanel.SetDock(close, Dock.Right); toolbar.Children.Insert(0, close); close.Click += (o,e) => Close(); var min = new Button { Content = "−", Width = 42 }; IconChrome(min,"minus","最小化"); DockPanel.SetDock(min, Dock.Right); toolbar.Children.Insert(1,min); min.Click += (o,e) => WindowState = WindowState.Minimized;
            var settingsButton = new Button(); IconChrome(settingsButton,"settings","设置"); DockPanel.SetDock(settingsButton,Dock.Right); toolbar.Children.Add(settingsButton); toolbar.Children.Remove(dressButton); toolbar.Children.Add(dressButton); settingsButton.Click += (o,e) => {
                var panel = new StackPanel { Margin = new Thickness(24) };
                panel.Children.Add(new TextBlock { Text="设置", FontSize=24, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,0,16) });
                panel.Children.Add(ConsoleStyle.Action("本地穿搭目录", () => { var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YeGuo Light"); Directory.CreateDirectory(dir); System.Diagnostics.Process.Start("explorer.exe",dir); }));
                panel.Children.Add(ConsoleStyle.Action("运行日志", () => { var logWindow=new Window { Owner=this, Title="运行日志", Width=640, Height=420, Content=new TextBox { Text=_log.Text, IsReadOnly=true, TextWrapping=TextWrapping.Wrap, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(16) } }; ConsoleStyle.Dialog(logWindow);logWindow.ResizeMode=ResizeMode.CanResize;logWindow.Show(); }));
                if (_browser != null && PartnerGameViewport.Matches(_browser.Address))
                    panel.Children.Add(ConsoleStyle.Action("切换原网页 / 精简视图", () => {
                        var browser = _browser;
                        if (browser == null || !PartnerGameViewport.Matches(browser.Address)) return;
                        _partnerViewportEnabled = !_partnerViewportEnabled;
                        browser.ExecuteScriptAsync("if(window.__ygPartnerViewport)window.__ygPartnerViewport.setEnabled(" +
                            (_partnerViewportEnabled ? "true" : "false") + ");");
                        if (!PartnerGameViewport.IsQqGamePage(browser.Address)) return;
                        var cef = browser.GetBrowser();
                        foreach (var id in cef.GetFrameIdentifiers())
                        {
                            using (var frame = cef.GetFrame(id))
                                if (frame != null && frame.IsValid)
                                    frame.ExecuteJavaScriptAsync(PartnerGameViewport.QqConsultScript(frame.IsMain, _partnerViewportEnabled));
                        }
                    }));
                var settingsWindow=new Window { Owner=this, Title="设置", Width=380, Height=(_browser != null && PartnerGameViewport.Matches(_browser.Address)) ? 280 : 230, Content=panel }; ConsoleStyle.Dialog(settingsWindow);settingsWindow.ShowDialog();
            }; toolbar.Children.Remove(settingsButton); toolbar.Children.Remove(_backButton); toolbar.Children.Remove(dressButton); toolbar.Children.Add(settingsButton); toolbar.Children.Add(_backButton); toolbar.Children.Add(dressButton); var tabs = new TabControl { BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            _tabs = tabs;
            var gameTab = new TabItem { Header = "游戏", Padding = new Thickness(0) };
            _gameTab = gameTab;
            _flashPanel = new ContentControl();
            tabs.Items.Add(gameTab);
            var logTab = new TabItem { Header = "运行日志" };
            _log = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                Background = new SolidColorBrush(Color.FromRgb(246, 247, 249))
            };
            tabs.Items.Add(logTab);
            // Tab headers reside within the top toolbar, not above the game viewport.
            var logs = new Button { Content = "日志" }; StyleChrome(logs); logs.Visibility = Visibility.Collapsed; logs.Click += (o,e) => { if (_selectedUrl != null) tabs.SelectedItem = tabs.SelectedItem == logTab ? gameTab : logTab; };
            _status = new TextBlock
            {
                Text = "初始化中",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0)
            };
            var statusBar = new Border { Background = new SolidColorBrush(Color.FromRgb(246, 247, 249)), Height = 24, Child = _status };
            DockPanel.SetDock(statusBar, Dock.Bottom);
            // Status retained for diagnostics only.
            _gameScreen = new Grid { Background = new SolidColorBrush(Color.FromRgb(34, 34, 48)) };
            root.Children.Add(_gameScreen);
            // Game and log content are switched without putting tabs in the game area.
            _gameScreen.Children.Add(_flashPanel);
            BuildChannelSelector(root);
            if (!string.IsNullOrEmpty(initialChannel))
                Loaded += (sender, args) => SelectInitialChannel(initialChannel);
            Action updateChrome = () => { var v = _channelScreen.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; _backButton.Visibility = v; dressButton.Visibility = Visibility.Visible; }; _channelScreen.IsVisibleChanged += (o,e) => updateChrome(); updateChrome();
            tabs.SelectionChanged += delegate
            {
                if (tabs.SelectedItem == logTab)
                {
                    _flashPanel.Visibility = Visibility.Collapsed;
                    if (!_gameScreen.Children.Contains(_log))
                        _gameScreen.Children.Add(_log);
                }
                else
                {
                    _gameScreen.Children.Remove(_log);
                    _flashPanel.Visibility = Visibility.Visible;

                }
            };

            var context = new ModuleContext(new Dictionary<string, string>(), Log);
            _host = new ModuleHost(context);
            _host.Register(new CoreStatusModule());
            Loaded += async delegate
            {
                try
                {
                    _host.Start();
                    Log("Module host started.");
                    _status.Text = "请选择游戏渠道";
                }
                catch (Exception ex)
                {
                    _status.Text = "Startup failed";
                    Log(ex.ToString());
                }
            };
            Closed += delegate
            {
                // Every teardown step must run even if an earlier legacy component fails.
                try
                {
                    if (_browser != null)
                    {
                        _flashPanel.Content = null;
                        _browser.FrameLoadEnd -= OnGameFrameLoadEnd;
                        _browser.Dispose();
                        _browser = null;
                    }
                }
                catch (Exception ex) { Log("Browser shutdown: " + ex.Message); }
                try { _bridge.Stop(); _bridge.Dispose(); }
                catch (Exception ex) { Log("Protocol shutdown: " + ex.Message); }
                try { _host.Dispose(); }
                catch (Exception ex) { Log("Module shutdown: " + ex.Message); }
                try { if (_cefStarted) Cef.Shutdown(); }
                catch (Exception ex) { Log("CEF shutdown: " + ex.Message); }
            };
        }

        private void BuildChannelSelector(DockPanel root)
        {
            var back = _backButton;
            back.Click += delegate
            {
                // CefSharp's native HWND draws above WPF overlays (airspace issue).
                // Detach and dispose it before showing WPF's channel selector.
                if (_browser != null)
                {
                    _flashPanel.Content = null;
                    _browser.FrameLoadEnd -= OnGameFrameLoadEnd;
                    _browser.Dispose();
                    _browser = null;
                }
                _officialNavigationVersion++;
                _selectedUrl = null;
                _tabs.SelectedItem = _gameTab;
                RestoreLauncherWindow();
                _status.Text = "请选择游戏渠道";
                _channelScreen.Visibility = Visibility.Visible;
                Log("Browser closed; returned to channel selection.");
            };


            var channels = new[] {
                new[] { "官方服", "official", GameUrl },
                new[] { "腾讯服", "qq", "https://game.qzone.qq.com/1105053800" },
                new[] { "4399", "4399", "https://my.4399.com/yxpkt/" },
                new[] { "7k7k", "7k7k", "https://news.7k7k.com/pkt/" },
                new[] { "2144", "2144", "https://web.2144.cn/pkt" }
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _channelScreen = new Border { Background = new SolidColorBrush(Color.FromRgb(235,239,243)), Child = row };
            foreach (var channel in channels) AddChannelButton(row, channel[0], channel[1], channel[2]);
            _channelScreen.IsVisibleChanged += (o,e) => { if (_channelScreen.IsVisible && row.Children.Count > 0) ((Button)row.Children[0]).Focus(); };
            _channelScreen.Loaded += (o,e) => ((Button)row.Children[0]).Focus();
            System.Windows.Input.KeyboardNavigation.SetDirectionalNavigation(row, System.Windows.Input.KeyboardNavigationMode.Cycle);
            _gameScreen.Children.Add(_channelScreen);
        }

        private void SelectInitialChannel(string channel)
        {
            var row = _channelScreen.Child as Panel;
            if (row == null) return;
            foreach (var item in row.Children)
            {
                var button = item as Button;
                if (button != null && string.Equals(button.Tag as string, channel, StringComparison.OrdinalIgnoreCase))
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                }
            }
        }
        private void AddChannelButton(Panel container, string name, string host, string url)
        {
            
            
            var visual = new Grid { Width = 150, Height = 196 };
            var tile = new Border { Height = 150, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(20), Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(55,73,95), BlurRadius = 22, ShadowDepth = 5, Opacity = .13 }, Background = new SolidColorBrush(Color.FromRgb(255,255,255)), BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(2) };
            visual.Children.Add(tile);
            var content = new Grid { Margin = new Thickness(12) };
            tile.Child = content;
            var path = Path.Combine(LightPaths.ComponentDirectory, "Assets", "Channels", host + ".png");
            if (File.Exists(path))
            {
                try { content.Children.Add(new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(path)), Stretch = Stretch.Uniform, Height = 92, VerticalAlignment = VerticalAlignment.Center }); }
                catch (Exception ex) { Log("Channel image: " + ex.Message); }
            }
            visual.Children.Add(new TextBlock { Text = name, Foreground = new SolidColorBrush(Color.FromRgb(48,54,62)), FontSize = 15, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0,0,0,12) });
            var button = new Button { Content = visual, Margin = new Thickness(10), Padding = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, RenderTransformOrigin = new Point(.5,.5), RenderTransform = new ScaleTransform(1,1) };
            StyleChrome(button);
            button.Tag = host;
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            Action<bool> animate = selected =>
            {
                var scale = (ScaleTransform)button.RenderTransform;
                var animation = new System.Windows.Media.Animation.DoubleAnimation(selected ? 1.08 : 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
                tile.BorderBrush = selected ? new SolidColorBrush(Color.FromRgb(49,145,170)) : Brushes.Transparent;
                if (selected)
                {
                    var bg = (SolidColorBrush)_channelScreen.Background;
                    var target = Color.FromRgb(235,239,243);
                    bg.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(target, TimeSpan.FromMilliseconds(250)));
                }
            };
            button.MouseEnter += (o,e) => button.Focus();
            button.GotKeyboardFocus += (o,e) => animate(true);
            button.LostKeyboardFocus += (o,e) => animate(false);
            button.Click += async delegate
            {
                _selectedUrl = url;
                _partnerViewportEnabled = true;
                _officialNavigationVersion++;

                _tabs.SelectedItem = _gameTab;
                _channelScreen.Visibility = Visibility.Collapsed;
                if (string.Equals(url, GameUrl, StringComparison.OrdinalIgnoreCase))
                    ConfigureOfficialWindow();
                else
                    RestoreLauncherWindow();
                _status.Text = "正在打开 " + name;
                try
                {
                    if (_browser == null) await InitializeGameAsync();
                    else _browser.Load(url);
                }
                catch (Exception ex) { Log("Channel start failed: " + ex.Message); }
            };
            container.Children.Add(button);
        }

        private static void IconChrome(Button button, string iconName, string label)
        {
            StyleChrome(button);
            button.Width = 38; button.Height = 32; button.Margin = new Thickness(1,0,1,0);
            button.ToolTip = label;
            System.Windows.Automation.AutomationProperties.SetName(button,label);
            var canvas = new Canvas { Width = 24, Height = 24 };
            var xml = new System.Xml.XmlDocument();
            var iconPath=Path.Combine(LightPaths.ComponentDirectory,"Assets","Lucide",iconName+".svg");
            if (!File.Exists(iconPath))
            {
                button.Content=label;
                return;
            }
            try { xml.Load(iconPath); }
            catch (System.Xml.XmlException) { button.Content=label; return; }
            var ink = new SolidColorBrush(Color.FromRgb(61,72,84));
            foreach (System.Xml.XmlElement node in System.Linq.Enumerable.OfType<System.Xml.XmlElement>(xml.DocumentElement.ChildNodes))
            {
                Geometry g;
                switch (node.LocalName)
                {
                    case "path": g = Geometry.Parse(node.GetAttribute("d")); break;
                    case "circle": g = new EllipseGeometry(new Point(double.Parse(node.GetAttribute("cx"),System.Globalization.CultureInfo.InvariantCulture),double.Parse(node.GetAttribute("cy"),System.Globalization.CultureInfo.InvariantCulture)),double.Parse(node.GetAttribute("r"),System.Globalization.CultureInfo.InvariantCulture),double.Parse(node.GetAttribute("r"),System.Globalization.CultureInfo.InvariantCulture)); break;
                    case "line": g = Geometry.Parse("M"+node.GetAttribute("x1")+","+node.GetAttribute("y1")+" L"+node.GetAttribute("x2")+","+node.GetAttribute("y2")); break;
                    case "polyline": g = Geometry.Parse("M"+node.GetAttribute("points")); break;
                    default: throw new NotSupportedException(node.LocalName);
                }
                canvas.Children.Add(new System.Windows.Shapes.Path { Data=g, Stroke=ink, StrokeThickness=1.8, StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round });
            }
            button.Content = new Viewbox { Width=20, Height=20, Child=canvas };
        }

        private static void StyleChrome(Button button)
        {
            button.Foreground = new SolidColorBrush(Color.FromRgb(54,60,68));
            button.Background = Brushes.Transparent;
            button.BorderThickness = new Thickness(0);
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            template.VisualTree = border;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.OpacityProperty, 0.78));
            template.Triggers.Add(hover);
            button.Template = template;
        }

        private void ConfigureOfficialWindow()
        {
            
        }

        private void RestoreLauncherWindow()
        {
            
        }

        // Channel games sometimes open the actual game in a new browser window.
        // Reuse the original YeGuo behavior: cancel the popup and navigate in-place.
        private sealed class ChannelLifeSpanHandler : LifeSpanHandler
        {
            private readonly MainWindow _window;
            public ChannelLifeSpanHandler(MainWindow window) { _window = window; }

            public override bool OnBeforePopup(IWebBrowser chromiumWebBrowser, IBrowser browser,
                IFrame frame, string targetUrl, string targetFrameName,
                WindowOpenDisposition targetDisposition, bool userGesture,
                IPopupFeatures popupFeatures, IWindowInfo windowInfo,
                IBrowserSettings browserSettings, ref bool noJavascriptAccess,
                out IWebBrowser newBrowser)
            {
                newBrowser = null;
                Uri target;
                if (Uri.TryCreate(targetUrl, UriKind.Absolute, out target) &&
                    (target.Scheme == Uri.UriSchemeHttps || target.Scheme == Uri.UriSchemeHttp))
                {
                    _window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_window._browser != null)
                        {
                            _window.Log("Channel window redirected into main view: " + target.Host);
                            _window._browser.Load(targetUrl);
                        }
                    }));
                }
                return true;
            }
        }

        private void StartFlash()
        {
            if (_browser != null) return;
            try
            {
                // Keep the original Flash binary outside the repository.
                // Self-contained local runtime layout; no system Flash installation required.
                string baseDir = LightPaths.ComponentDirectory;
                string assets = Path.Combine(baseDir, "Assets");
                string runtime = Path.Combine(baseDir, "Runtime");
                string flash = Path.Combine(assets, "Plugins", "pepflashplayer.dll");
                if (!File.Exists(flash))
                    flash = Path.Combine(runtime, "Flash", "pepflashplayer.dll");
                if (!File.Exists(flash))
                    throw new FileNotFoundException("Light Flash runtime is missing.", flash);
                if (!_cefStarted)
                {
                    // Original YeGuo suppresses transient console windows opened by the
                    // legacy Flash runtime by substituting its no-op ComSpec executable.
                    var quietShell = Path.Combine(assets, "Helpers", "Yeguo.EmptyExe.exe");
                    if (!File.Exists(quietShell))
                        quietShell = Path.Combine(runtime, "Helpers", "Yeguo.EmptyExe.exe");
                    if (File.Exists(quietShell))
                    {
                        Environment.SetEnvironmentVariable("ComSpec", quietShell, EnvironmentVariableTarget.Process);
                        Log("Legacy Flash console suppression enabled.");
                    }
                    else
                    {
                        Log("No original EmptyExe found; a transient console window may appear.");
                    }
                    var settings = new BundledFlashSettings
                    {
                        BackgroundColor = 0xFF222230u, EnableSystemFlash = false, RemoteDebuggingPort = 9222,
                        PpapiFlashPath = flash,
                        PpapiFlashVersion = FileVersionInfo.GetVersionInfo(flash).FileVersion.Replace(',', '.'),
                        CachePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeGuo-Light", "CefCache"),
                        BrowserSubprocessPath = System.Reflection.Assembly.GetExecutingAssembly().Location,
                        ResourcesDirPath = Path.Combine(baseDir, "Assets", "CefSharp"),
                        LocalesDirPath = Path.Combine(baseDir, "Assets", "CefSharp", "locales")
                    };
                    if (!Directory.Exists(settings.ResourcesDirPath))
                    {
                        settings.ResourcesDirPath = baseDir;
                        settings.LocalesDirPath = Path.Combine(baseDir, "locales");
                    }
                    settings.CefCommandLineArgs["autoplay-policy"] = "no-user-gesture-required";
                    if (!Cef.Initialize(settings)) throw new InvalidOperationException("Cef.Initialize failed.");
                    _cefStarted = true;
                }
                _browser = new ChromiumFlashBrowser();
                // Presentation filtering is required on direct connections too.
                // Keep the bridge handler intact when the protocol proxy is active.
                var presentation = new Func<CefSharp.IResourceRequestHandler>(() => new OfficialGameViewportResourceHandler(() => false));
                if (_proxyEnabled)
                {
                    var bridgeHandler = (CefSharp.IRequestHandler)_bridgeFactory.CreateRequestHandler(_bridge,
                        message => Dispatcher.BeginInvoke(new Action(() => { Log(message); RecordChannelStage(message); })), null);
                    _browser.RequestHandler = new CompositeRequestHandler(bridgeHandler, presentation);
                }
                else _browser.RequestHandler = new PresentationRequestHandler(presentation);
                _browser.FrameLoadEnd += OnGameFrameLoadEnd;
                _browser.LifeSpanHandler = new ChannelLifeSpanHandler(this);
                RecordChannelStage(_proxyEnabled ? "waiting-for-list" : "direct");
                _browser.Address = _selectedUrl ?? GameUrl;
                _flashPanel.Content = _browser;
                _status.Text = _proxyEnabled ? "Flash initialized with proxy" : "Flash initialized (direct connection)";
                Log("Original Flash host created. Flash content still requires runtime verification.");
            }
            catch (Exception ex)
            {
                _status.Text = "Flash initialization failed";
                Log(ex.ToString());
            }
        }

        // Keep the original official login/runtime page; show only its embedded game surface.
        private async void OnGameFrameLoadEnd(object sender, FrameLoadEndEventArgs e)
        {
            if (e == null || e.Frame == null) return;
            if (PartnerGameViewport.IsQqGamePage(_selectedUrl))
            {
                // Only adjusts presentation. Subdocuments with a sign-in or outside the
                // Tencent/provider allowlist are not modified by this script.
                if (e.Frame.IsMain && PartnerGameViewport.IsQqGamePage(e.Url))
                    e.Frame.ExecuteJavaScriptAsync(PartnerGameViewport.QqConsultScript(true, _partnerViewportEnabled));
                else if (!e.Frame.IsMain)
                {
                    using (var mainFrame = e.Browser.MainFrame)
                        if (mainFrame != null && PartnerGameViewport.IsQqGamePage(mainFrame.Url))
                            e.Frame.ExecuteJavaScriptAsync(PartnerGameViewport.QqConsultScript(false, _partnerViewportEnabled));
                }
            }
            if (!e.Frame.IsMain) return;
            if (!OfficialGameViewport.IsHomePage(e.Url))
            {
                if (Channel4399Viewport.Matches(e.Url))
                    e.Frame.ExecuteJavaScriptAsync(Channel4399Viewport.Script);
                else if (PartnerGameViewport.Matches(e.Url))
                    e.Frame.ExecuteJavaScriptAsync(PartnerGameViewport.Script +
                        "if(window.__ygPartnerViewport)window.__ygPartnerViewport.setEnabled(" +
                        (_partnerViewportEnabled ? "true" : "false") + ");");
                return;
            }
            try
            {
                // The response filter already supplies the fixed 950 x 562 layout.
                // This idempotent pass only covers cached or unfiltered documents.
                var response = await e.Frame.EvaluateScriptAsync(OfficialGameViewport.BuildScript(false));
                _ = Dispatcher.BeginInvoke(new Action(() => Log("Official fixed viewport: " + (response != null && response.Success ? Convert.ToString(response.Result) : "script unavailable"))));
            }
            catch (Exception ex)
            {
                _ = Dispatcher.BeginInvoke(new Action(() => Log("Game viewport: " + ex.Message)));
            }
        }

        private async Task InitializeGameAsync()
        {
            try {
                if (!_protocolEventsAttached) {
                    _bridge.StatusChanged += status => Dispatcher.BeginInvoke(new Action(() => Log(status)));
                    _bridge.Error += error => Dispatcher.BeginInvoke(new Action(() => Log("Bridge: " + error)));
                    _bridge.SessionReset += () => Dispatcher.BeginInvoke(new Action(() => Log("Game session reset.")));
                    _bridge.Disconnected += reason => Dispatcher.BeginInvoke(new Action(() => Log("Game session disconnected: " + reason)));
                    _bridge.ActorChanged += id => Dispatcher.BeginInvoke(new Action(() => Log("Current character ID recognized: " + id)));
                    _protocolEventsAttached = true;
                }
                if (_bridge.IsRunning) { _proxyEnabled=true; StartFlash(); return; }
                var proxyTask=Task.Run(()=>_bridge.StartAsync());
                for(int i=0;i<30&&!_bridge.IsRunning&&!proxyTask.IsCompleted;i++) await Task.Delay(100);
                await Task.Delay(200);
                if(proxyTask.IsFaulted) Log("Bridge unavailable: "+proxyTask.Exception.GetBaseException().Message);
                _proxyEnabled=_bridge.IsRunning&&!proxyTask.IsCompleted;
                StartFlash();
            } catch(Exception ex) { _bridge.Stop(); _proxyEnabled=false; Log("Bridge initialization failed: "+ex.Message); StartFlash(); }
        }
        private void RecordChannelStage(string stage)
        {
            try
            {
                var url = _selectedUrl;
                if (url == null) return;
                var dir = Path.Combine(LightPaths.ComponentDirectory, "Logs");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "channel-stages.log");
                if (File.Exists(file) && new FileInfo(file).Length > 65536) File.WriteAllText(file, "");
                File.AppendAllText(file, DateTime.Now.ToString("s") + " " + new Uri(url).Host + " " + stage + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void Log(string message)
        {
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + " " + message + Environment.NewLine);
            _log.ScrollToEnd();
        }
        private sealed class CoreStatusModule : ILightModule, IModuleMetadata
        {
            public string Id { get { return "core.status"; } }
            public string Version { get { return "1.0.0"; } }
            public string MinimumHostVersion { get { return "1.0.0"; } }
            public IEnumerable<string> RequestedCapabilities { get { return new string[0]; } }
            public void Start(IModuleContext context) { context.Log("core.status started"); }
            public void Stop() { }
        }
    }
}