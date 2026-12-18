using Yeguo.Cef.Internals;
using CefSharp;
using CefSharp.Internals;
using SimpleMvvm.Command;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Yeguo.Cef
{
    public class ChromiumWebBrowser : HwndHost, IWebBrowserInternal, IWebBrowser, IWpfWebBrowser, IDisposable
    {
        /// <summary>
        /// Flag used to determine whether the address change is notified by the base browser
        /// </summary>
        private bool onNotifyAddressChanged = false;
        private readonly object onNotifyAddressChangedLock = new object();

        /// <summary>
        /// The base browser
        /// </summary>
        private readonly CefSharp.WinForms.ChromiumWebBrowser browser;
        protected void SetNativeDisplayHandler(IDisplayHandler handler)
        {
            browser.DisplayHandler = handler;
        }

        protected void SetNativeRenderProcessMessageHandler(IRenderProcessMessageHandler handler)
        {
            browser.RenderProcessMessageHandler = handler;
        }

        private string title;



        private const double ZOOMLEVELMAX = 4d; // 500%
        private const double ZOOMLEVELMIN = -4d; // 20%
        private const double ZOOMLEVELDEFAULT = 0d;
        private const double ZOOMLEVELINCREMENTDEFAULT = 0.1d;



        public event EventHandler<JavascriptMessageReceivedEventArgs> JavascriptMessageReceived
        {
            add => browser.JavascriptMessageReceived += value;
            remove => browser.JavascriptMessageReceived -= value;
        }
        public event EventHandler<ConsoleMessageEventArgs> ConsoleMessage;
        public event EventHandler<StatusMessageEventArgs> StatusMessage
        {
            add => browser.StatusMessage += value;
            remove => browser.StatusMessage -= value;
        }
        public event EventHandler<FrameLoadStartEventArgs> FrameLoadStart;
        public event EventHandler<FrameLoadEndEventArgs> FrameLoadEnd
        {
            add => browser.FrameLoadEnd += value;
            remove => browser.FrameLoadEnd -= value;
        }
        public event EventHandler<LoadErrorEventArgs> LoadError
        {
            add => browser.LoadError += value;
            remove => browser.LoadError -= value;
        }
        public event EventHandler<LoadingStateChangedEventArgs> LoadingStateChanged
        {
            add => browser.LoadingStateChanged += value;
            remove => browser.LoadingStateChanged -= value;
        }

        public event EventHandler<AddressChangedEventArgs> AddressChanged;
        public event EventHandler<TitleChangedEventArgs> TitleChanged;
        public event EventHandler IsBrowserInitializedChanged;



        public IJavascriptObjectRepository JavascriptObjectRepository
        {
            get => browser.JavascriptObjectRepository;
        }

        public virtual IAudioHandler AudioHandler
        {
            get => browser.AudioHandler;
            set => browser.AudioHandler = value;
        }

        public virtual IDialogHandler DialogHandler
        {
            get => browser.DialogHandler;
            set => browser.DialogHandler = value;
        }

        public virtual ILoadHandler LoadHandler
        {
            get => browser.LoadHandler;
            set => browser.LoadHandler = value;
        }

        public virtual IResourceRequestHandlerFactory ResourceRequestHandlerFactory
        {
            get => browser.ResourceRequestHandlerFactory;
            set => browser.ResourceRequestHandlerFactory = value;
        }

        public virtual IFindHandler FindHandler
        {
            get => browser.FindHandler;
            set => browser.FindHandler = value;
        }

        private IRequestHandler requestHandler = null;
        public virtual IRequestHandler RequestHandler
        {
            get => requestHandler;
            set
            {
                requestHandler = value;
                browser.RequestHandler = value == null ? null : new RequestHandlerWrapper(requestHandler, this);
            }
        }

        public virtual IDisplayHandler DisplayHandler
        {
            get => browser.DisplayHandler;
            set => browser.DisplayHandler = value;
        }

        private ILifeSpanHandler lifeSpanHandler = null;
        public virtual ILifeSpanHandler LifeSpanHandler
        {
            get => lifeSpanHandler;
            set
            {
                lifeSpanHandler = value;
                browser.LifeSpanHandler = value == null ? null : new LifeSpanHandlerWrapper(lifeSpanHandler, this);
            }
        }

        private IKeyboardHandler keyboardHandler = null;
        public virtual IKeyboardHandler KeyboardHandler
        {
            get => keyboardHandler;
            set
            {
                keyboardHandler = value;
                browser.KeyboardHandler = value == null ? null : new KeyboardHandlerWrapper(keyboardHandler, this);
            }
        }

        private IJsDialogHandler jsDialogHandler = null;
        public virtual IJsDialogHandler JsDialogHandler
        {
            get => jsDialogHandler;
            set
            {
                jsDialogHandler = value;
                browser.JsDialogHandler = value == null ? null : new JsDialogHandlerWrapper(jsDialogHandler, this);
            }
        }

        public virtual IDragHandler DragHandler
        {
            get => browser.DragHandler;
            set => browser.DragHandler = value;
        }
        private IDownloadHandler downloadHandler = null;
        public virtual IDownloadHandler DownloadHandler
        {
            get => downloadHandler;
            set
            {
                downloadHandler = value;
                browser.DownloadHandler = value == null ? null : new DownloadHandlerWrapper(downloadHandler, this);
            }
        }

        private IContextMenuHandler menuHandler = null;
        public virtual IContextMenuHandler MenuHandler
        {
            get => menuHandler;
            set
            {
                menuHandler = value;
                browser.MenuHandler = value == null ? null : new ContextMenuHandlerWrapper(menuHandler, this);
            }
        }

        private IFocusHandler focusHandler = null;
        public virtual IFocusHandler FocusHandler
        {
            get => focusHandler;
            set
            {
                focusHandler = value;
                browser.FocusHandler = value == null ? null : new FocusHandlerWrapper(focusHandler, this);
            }
        }

        public virtual IRenderProcessMessageHandler RenderProcessMessageHandler
        {
            get => browser.RenderProcessMessageHandler;
            set => browser.RenderProcessMessageHandler = value;
        }

        public string TooltipText
        {
            get => browser.TooltipText;
        }

        public bool CanExecuteJavascriptInMainFrame
        {
            get => browser.CanExecuteJavascriptInMainFrame;
        }

        public IRequestContext RequestContext
        {
            get => browser.RequestContext;
        }

        public bool IsBrowserInitialized
        {
            get => (bool)GetValue(IsBrowserInitializedProperty);
        }

        public bool IsDisposed
        {
            get => browser.IsDisposed;
        }

        public bool IsLoading
        {
            get => browser.IsLoading;
        }

        public bool CanGoBack
        {
            get => browser.CanGoBack;
        }

        public bool CanGoForward
        {
            get => browser.CanGoForward;
        }

        public string Address
        {
            get => (string)GetValue(AddressProperty);
            set => SetValue(AddressProperty, value);
        }

        public string Title
        {
            get => title;
        }

        public double ZoomLevel
        {
            get => (double)GetValue(ZoomLevelProperty);
            set => SetValue(ZoomLevelProperty, Math.Min(ZOOMLEVELMAX, Math.Max(ZOOMLEVELMIN, value)));
        }

        public double ZoomLevelIncrement
        {
            get => (double)GetValue(ZoomLevelIncrementProperty);
            set => SetValue(ZoomLevelIncrementProperty, value);
        }

        IBrowserAdapter IWebBrowserInternal.BrowserAdapter
        {
            get => ((IWebBrowserInternal)browser).BrowserAdapter;
        }

        bool IWebBrowserInternal.HasParent
        {
            get => ((IWebBrowserInternal)browser).HasParent;
            set => ((IWebBrowserInternal)browser).HasParent = value;
        }

        public static readonly DependencyProperty AddressProperty;

        public static readonly DependencyProperty IsBrowserInitializedProperty;

        public static readonly DependencyProperty ZoomLevelProperty;

        public static readonly DependencyProperty ZoomLevelIncrementProperty;



        private static void OnZoomLevelPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            (sender as ChromiumWebBrowser)?.OnZoomLevelChanged(e);
        }

        private static void OnAddressPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            (sender as ChromiumWebBrowser)?.OnAddressChanged(e);
        }



        static ChromiumWebBrowser()
        {

            AddressProperty = DependencyProperty.Register(
                nameof(Address), typeof(string), typeof(ChromiumWebBrowser), new UIPropertyMetadata(null, OnAddressPropertyChanged));

            IsBrowserInitializedProperty = DependencyProperty.Register(
                nameof(IsBrowserInitialized), typeof(bool), typeof(ChromiumWebBrowser), new PropertyMetadata(false));

            ZoomLevelProperty = DependencyProperty.Register(
                nameof(ZoomLevel), typeof(double), typeof(ChromiumWebBrowser), new UIPropertyMetadata(ZOOMLEVELDEFAULT, OnZoomLevelPropertyChanged));

            ZoomLevelIncrementProperty = DependencyProperty.Register(
                nameof(ZoomLevelIncrement), typeof(double), typeof(ChromiumWebBrowser), new PropertyMetadata(ZOOMLEVELINCREMENTDEFAULT));
        }

        public ChromiumWebBrowser()
        {
#pragma warning disable CS0618 // type or member is obsolete
            browser = new CefSharp.WinForms.ChromiumWebBrowser();
            browser.BackColor = System.Drawing.Color.FromArgb(34, 34, 48);  browser.CreateControl();
#pragma warning restore CS0618 // type or member is obsolete

            CefSharp.Cef.AddDisposable(this);
            Focusable = true;
            FocusVisualStyle = null;
            browser.ConsoleMessage += OnConsoleMessage;
            browser.FrameLoadStart += OnFrameLoadStart;
            browser.AddressChanged += OnAddressChanged;
            browser.TitleChanged += OnTitleChanged;
            browser.IsBrowserInitializedChanged += OnIsBrowserInitializedChanged;
        }



        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            Win32.SetParent(browser.Handle, hwndParent.Handle);
            return new HandleRef(this, browser.Handle);
        }

        protected override void DestroyWindowCore(HandleRef hwnd)
        {
            if (!browser.IsDisposed)
            {
                browser.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (!browser.IsDisposed)
            {
                browser.ConsoleMessage -= OnConsoleMessage;
                browser.FrameLoadStart -= OnFrameLoadStart;
                browser.AddressChanged -= OnAddressChanged;
                browser.TitleChanged -= OnTitleChanged;
                browser.IsBrowserInitializedChanged -= OnIsBrowserInitializedChanged;

                browser.Dispose();
            }

            CefSharp.Cef.RemoveDisposable(this);
            base.Dispose(disposing);
        }

        protected override bool TabIntoCore(TraversalRequest request)
        {
            if (browser.IsBrowserInitialized)
            {
                var host = browser.GetBrowserHost();
                host?.SetFocus(true);
                return true;
            }

            return base.TabIntoCore(request);
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            if (!e.Handled)
            {
                if (browser.IsBrowserInitialized)
                {
                    var host = browser.GetBrowserHost();
                    host?.SetFocus(true);
                }
            }

            base.OnGotKeyboardFocus(e);
        }

        protected override void OnLostFocus(RoutedEventArgs e)
        {
            if (!e.Handled)
            {
                if (browser.IsBrowserInitialized)
                {
                    var host = browser.GetBrowserHost();
                    host?.SetFocus(false);
                }
            }

            base.OnLostFocus(e);
        }

        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case 0x0007: // WM_SETFOCUS
                case 0x0021: // WM_MOUSEACTIVATE
                    {
                        if (browser.IsBrowserInitialized)
                        {
                            var host = browser.GetBrowserHost();
                            host?.SetFocus(true);
                            handled = true;
                            return IntPtr.Zero;
                        }
                        break;
                    }
            }
            return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        }



        private void InvokeOnUIThread(Action action, bool invokeAsync = true)
        {
            if (action == null)
                return;

            if (invokeAsync)
            {
                Dispatcher.InvokeAsync(action);
            }
            else
            {
                if (Dispatcher.CheckAccess())
                {
                    action();
                }
                else
                {
                    Dispatcher.Invoke(action);
                }
            }
        }

        protected virtual void OnZoomLevelChanged(DependencyPropertyChangedEventArgs e)
        {
            if (browser.IsBrowserInitialized)
            {
                browser.SetZoomLevel((double)e.NewValue);
            }
        }

        protected virtual void OnAddressChanged(DependencyPropertyChangedEventArgs e)
        {
            if (onNotifyAddressChanged)
            {
                return;
            }

            var url = (string)e.NewValue;

            if (string.IsNullOrEmpty(url))
            {
                url = e.OldValue as string ?? "about:blank";
            }

            browser.Load(url);
        }

        private void OnConsoleMessage(object sender, ConsoleMessageEventArgs e)
        {
            InvokeOnUIThread(delegate { OnConsoleMessage(e); });
        }

        protected virtual void OnConsoleMessage(ConsoleMessageEventArgs e)
        {
            ConsoleMessage?.Invoke(this, e);
        }

        private void OnFrameLoadStart(object sender, FrameLoadStartEventArgs e)
        {
            double zoomLevel = 0;

            InvokeOnUIThread(delegate
            {
                OnFrameLoadStart(e);
                zoomLevel = ZoomLevel;
            }, invokeAsync: false);

            if (e.Frame.IsMain)
            {
                // sync the zoom level when the main frame starts loading
                browser.SetZoomLevel(zoomLevel);
            }
        }

        protected virtual void OnFrameLoadStart(FrameLoadStartEventArgs e)
        {
            FrameLoadStart?.Invoke(this, e);
        }

        private void OnAddressChanged(object sender, AddressChangedEventArgs e)
        {
            InvokeOnUIThread(delegate { OnAddressChanged(e); });
        }

        protected virtual void OnAddressChanged(AddressChangedEventArgs e)
        {
            lock (onNotifyAddressChangedLock)
            {
                onNotifyAddressChanged = true;
                try
                {
                    SetCurrentValue(AddressProperty, e.Address);
                }
                finally
                {
                    onNotifyAddressChanged = false;
                }
            }
            AddressChanged?.Invoke(this, e);
        }

        private void OnTitleChanged(object sender, TitleChangedEventArgs e)
        {
            InvokeOnUIThread(delegate { OnTitleChanged(e); });
        }

        protected virtual void OnTitleChanged(TitleChangedEventArgs e)
        {
            title = e.Title;
            TitleChanged?.Invoke(this, e);
        }

        private void OnIsBrowserInitializedChanged(object sender, EventArgs e)
        {
            InvokeOnUIThread(delegate { OnIsBrowserInitializedChanged(e); });
        }

        protected virtual void OnIsBrowserInitializedChanged(EventArgs e)
        {
            SetCurrentValue(IsBrowserInitializedProperty, browser.IsBrowserInitialized);
            IsBrowserInitializedChanged?.Invoke(this, e);
        }



        public void Load(string url)
        {
            SetCurrentValue(AddressProperty, url);
        }

        public IBrowser GetBrowser()
        {
            return browser.GetBrowser();
        }



        void IWebBrowserInternal.OnAfterBrowserCreated(IBrowser browser)
        {
            ((IWebBrowserInternal)this.browser).OnAfterBrowserCreated(browser);
        }

        void IWebBrowserInternal.SetAddress(AddressChangedEventArgs args)
        {
            ((IWebBrowserInternal)browser).SetAddress(args);
        }

        void IWebBrowserInternal.SetLoadingStateChange(LoadingStateChangedEventArgs args)
        {
            ((IWebBrowserInternal)browser).SetLoadingStateChange(args);
        }

        void IWebBrowserInternal.SetTitle(TitleChangedEventArgs args)
        {
            ((IWebBrowserInternal)browser).SetTitle(args);
        }

        void IWebBrowserInternal.SetTooltipText(string tooltipText)
        {
            ((IWebBrowserInternal)browser).SetTooltipText(tooltipText);
        }

        void IWebBrowserInternal.SetJavascriptMessageReceived(JavascriptMessageReceivedEventArgs args)
        {
            ((IWebBrowserInternal)browser).SetJavascriptMessageReceived(args);
        }

        void IWebBrowserInternal.OnFrameLoadStart(FrameLoadStartEventArgs args)
        {
            ((IWebBrowserInternal)browser).OnFrameLoadStart(args);
        }

        void IWebBrowserInternal.OnFrameLoadEnd(FrameLoadEndEventArgs args)
        {
            ((IWebBrowserInternal)browser).OnFrameLoadEnd(args);
        }

        void IWebBrowserInternal.OnConsoleMessage(ConsoleMessageEventArgs args)
        {
            ((IWebBrowserInternal)browser).OnConsoleMessage(args);
        }

        void IWebBrowserInternal.OnStatusMessage(StatusMessageEventArgs args)
        {
            ((IWebBrowserInternal)browser).OnStatusMessage(args);
        }

        void IWebBrowserInternal.OnLoadError(LoadErrorEventArgs args)
        {
            ((IWebBrowserInternal)browser).OnLoadError(args);
        }

        void IWebBrowserInternal.SetCanExecuteJavascriptOnMainFrame(long frameId, bool canExecute)
        {
            ((IWebBrowserInternal)browser).SetCanExecuteJavascriptOnMainFrame(frameId, canExecute);
        }
    }
}
