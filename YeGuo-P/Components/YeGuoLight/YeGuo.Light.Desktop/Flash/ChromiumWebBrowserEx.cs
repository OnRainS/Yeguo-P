using Yeguo.Cef;
using CefSharp;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;

namespace Yeguo.Flash
{
    public class ChromiumWebBrowserEx : ChromiumWebBrowser
    {
        public event EventHandler FullscreenModeChanged;

        public static readonly DependencyProperty FullscreenModeProperty =
            DependencyProperty.Register(
                nameof(FullscreenMode),
                typeof(bool),
                typeof(ChromiumWebBrowserEx),
                new PropertyMetadata(false));

        public bool FullscreenMode => (bool)GetValue(FullscreenModeProperty);

        public ChromiumWebBrowserEx()
        {
            FocusHandler = null;
            KeyboardHandler = null;
            SetNativeDisplayHandler(new FullscreenDisplayHandler());
            SetNativeRenderProcessMessageHandler(new PicaTownRenderProcessMessageHandler());
        }

        public override IFocusHandler FocusHandler
        {
            get
            {
                var handler = base.FocusHandler;
                return handler is WpfFocusHandler wpfFocusHandler
                    ? wpfFocusHandler.InnerHandler
                    : handler;
            }
            set
            {
                base.FocusHandler = new WpfFocusHandler(value);
            }
        }

        public override IKeyboardHandler KeyboardHandler
        {
            get
            {
                var handler = base.KeyboardHandler;
                return handler is WpfKeyboardHandler wpfKeyboardHandler
                    ? wpfKeyboardHandler.InnerHandler
                    : handler;
            }
            set
            {
                base.KeyboardHandler = new WpfKeyboardHandler(value);
            }
        }

        public void CloseBrowser(bool forceClose)
        {
            GetBrowser().CloseBrowser(forceClose);
        }

        protected virtual void OnFullscreenModeChanged(bool fullscreen)
        {
            SetCurrentValue(FullscreenModeProperty, fullscreen);
            FullscreenModeChanged?.Invoke(this, EventArgs.Empty);
        }

        private sealed class WpfFocusHandler : IFocusHandler
        {
            public IFocusHandler InnerHandler { get; }

            public WpfFocusHandler(IFocusHandler innerHandler)
            {
                InnerHandler = innerHandler;
            }

            public void OnGotFocus(IWebBrowser chromiumWebBrowser, IBrowser browser)
            {
                if (!browser.IsPopup && chromiumWebBrowser is UIElement element)
                {
                    element.Dispatcher.Invoke(() =>
                    {
                        if (!element.Focus() && element.IsFocused)
                        {
                            Keyboard.Focus(element);
                        }
                    });
                }

                InnerHandler?.OnGotFocus(chromiumWebBrowser, browser);
            }

            public bool OnSetFocus(IWebBrowser chromiumWebBrowser, IBrowser browser, CefFocusSource source)
            {
                if (InnerHandler != null)
                {
                    return InnerHandler.OnSetFocus(chromiumWebBrowser, browser, source);
                }

                return source == CefFocusSource.FocusSourceNavigation;
            }

            public void OnTakeFocus(IWebBrowser chromiumWebBrowser, IBrowser browser, bool next)
            {
                if (!browser.IsPopup && chromiumWebBrowser is UIElement element)
                {
                    element.Dispatcher.Invoke(() =>
                    {
                        element.MoveFocus(new TraversalRequest(
                            next ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                    });
                }

                InnerHandler?.OnTakeFocus(chromiumWebBrowser, browser, next);
            }
        }

        private sealed class WpfKeyboardHandler : IKeyboardHandler
        {
            public IKeyboardHandler InnerHandler { get; }

            public WpfKeyboardHandler(IKeyboardHandler innerHandler)
            {
                InnerHandler = innerHandler;
            }

            public bool OnKeyEvent(
                IWebBrowser chromiumWebBrowser,
                IBrowser browser,
                KeyType type,
                int windowsKeyCode,
                int nativeKeyCode,
                CefEventFlags modifiers,
                bool isSystemKey)
            {
                return InnerHandler?.OnKeyEvent(
                    chromiumWebBrowser,
                    browser,
                    type,
                    windowsKeyCode,
                    nativeKeyCode,
                    modifiers,
                    isSystemKey) ?? false;
            }

            public bool OnPreKeyEvent(
                IWebBrowser chromiumWebBrowser,
                IBrowser browser,
                KeyType type,
                int windowsKeyCode,
                int nativeKeyCode,
                CefEventFlags modifiers,
                bool isSystemKey,
                ref bool isKeyboardShortcut)
            {
                bool handled = InnerHandler?.OnPreKeyEvent(
                    chromiumWebBrowser,
                    browser,
                    type,
                    windowsKeyCode,
                    nativeKeyCode,
                    modifiers,
                    isSystemKey,
                    ref isKeyboardShortcut) ?? false;

                if (!handled && type == KeyType.RawKeyDown && chromiumWebBrowser is UIElement element)
                {
                    element.Dispatcher.Invoke(() =>
                    {
                        PresentationSource source = PresentationSource.FromVisual(element);
                        if (source == null)
                        {
                            return;
                        }

                        Key key = KeyInterop.KeyFromVirtualKey(windowsKeyCode);
                        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
                        {
                            RoutedEvent = Keyboard.KeyDownEvent,
                        };
                        element.RaiseEvent(args);
                        handled = args.Handled;
                    });
                }

                return handled;
            }
        }
        private sealed class FullscreenDisplayHandler : IDisplayHandler
        {
            public void OnAddressChanged(IWebBrowser chromiumWebBrowser, AddressChangedEventArgs addressChangedArgs)
            {
            }

            public bool OnAutoResize(IWebBrowser chromiumWebBrowser, IBrowser browser, CefSharp.Structs.Size newSize)
            {
                return false;
            }

            public bool OnConsoleMessage(IWebBrowser chromiumWebBrowser, ConsoleMessageEventArgs consoleMessageArgs)
            {
                return false;
            }

            public void OnFaviconUrlChange(IWebBrowser chromiumWebBrowser, IBrowser browser, IList<string> urls)
            {
            }

            public void OnFullscreenModeChange(IWebBrowser chromiumWebBrowser, IBrowser browser, bool fullscreen)
            {
                if (chromiumWebBrowser is ChromiumWebBrowserEx browserEx)
                {
                    browserEx.Dispatcher.InvokeAsync(
                        () => browserEx.OnFullscreenModeChanged(fullscreen));
                }
            }

            public void OnLoadingProgressChange(IWebBrowser chromiumWebBrowser, IBrowser browser, double progress)
            {
            }

            public void OnStatusMessage(IWebBrowser chromiumWebBrowser, StatusMessageEventArgs statusMessageArgs)
            {
            }

            public void OnTitleChanged(IWebBrowser chromiumWebBrowser, TitleChangedEventArgs titleChangedArgs)
            {
            }

            public bool OnTooltipChanged(IWebBrowser chromiumWebBrowser, ref string text)
            {
                return false;
            }
        }

        private sealed class PicaTownRenderProcessMessageHandler : IRenderProcessMessageHandler
        {
            public void OnContextCreated(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame)
            {
                if (frame != null && frame.IsMain)
                {
                    try
                    {
                        frame.ExecuteJavaScriptAsync(YeGuo.Light.Desktop.Channel4399Viewport.Script);

                          // frame.Url can be empty at V8 context creation; JS checks location.href.
                          frame.ExecuteJavaScriptAsync(YeGuo.Light.Desktop.PartnerGameViewport.Script);
                          // Also inject QQ consultation filtering before first paint.
                          // Its own strict URL guard excludes login and other channels.
                          frame.ExecuteJavaScriptAsync(YeGuo.Light.Desktop.PartnerGameViewport.QqConsultScript(true, true));
                        frame.ExecuteJavaScriptAsync(YeGuo.Light.Desktop.OfficialGameViewport.BuildAtDomReadyScript(false));
                    }
                    catch { }
                }

                // Initialize QQ portal chrome filtering at JavaScript-context creation,
                // including dynamically created subframes. FrameLoadEnd remains a fallback.
                // A new document has a new JS context, so this also covers navigation/reloads.
                try
                {
                    if (frame != null &&
                        (YeGuo.Light.Desktop.PartnerGameViewport.IsQqGamePage(frame.Url) ||
                         (!frame.IsMain && browser != null && browser.MainFrame != null &&
                          YeGuo.Light.Desktop.PartnerGameViewport.IsQqGamePage(browser.MainFrame.Url))))
                    {
                        frame.ExecuteJavaScriptAsync(YeGuo.Light.Desktop.PartnerGameViewport.QqConsultScript(
                            frame.IsMain, true));
                    }
                }
                catch { }

                // Known QQ support provider: suppress its child document itself.  This is
                // cheaper and more reliable than continuously scanning the QZone parent DOM.
                try
                {
                    if (frame != null && !frame.IsMain &&
                        YeGuo.Light.Desktop.PartnerGameViewport.IsQqGamePage(browser.MainFrame == null ? null : browser.MainFrame.Url) &&
                        !string.IsNullOrEmpty(frame.Url) &&
                        frame.Url.IndexOf("webpage.qidian.qq.com/qidian/", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        frame.ExecuteJavaScriptAsync("document.documentElement.style.setProperty('display','none','important');document.documentElement.style.setProperty('visibility','hidden','important');");
                    }
                }
                catch { }

                // Preserve GET form parameters when target=_blank is redirected
                // back into YeGuo by MainWindow.OnBeforePopup.
                frame.ExecuteJavaScriptAsync(@"
                    (function() {
                        document.addEventListener('submit', function(e) {
                            if (e.defaultPrevented) return;
                            var form = e.target;
                            var target = form.target;
                            if (!target) {
                                var b = document.querySelector('base[target]');
                                if (b) target = b.target;
                            }
                            if (!target || target.toLowerCase() !== '_blank') return;
                            if (form.method && form.method.toLowerCase() === 'post') return;
                            e.preventDefault();
                            var fd = new FormData(form);
                            var params = new URLSearchParams(fd).toString();
                            var url = form.action;
                            if (params) url += (url.indexOf('?') >= 0 ? '&' : '?') + params;
                            window.open(url, '_blank');
                        }, false);
                    })();
                ");
            }

            public void OnContextReleased(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame)
            {
            }

            public void OnFocusedNodeChanged(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IDomNode node)
            {
            }

            public void OnUncaughtException(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, JavascriptException exception)
            {
            }
        }
    }
}