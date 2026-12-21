using System;
using CefSharp;
namespace YeGuo.Light.Desktop
{
    // The bundled CefFlashBrowser uses its own IRequestHandler interface wrapper,
    // so derive from that implementation rather than CefSharp.Handler.RequestHandler.
    internal sealed class PresentationRequestHandler : Yeguo.Flash.Handlers.RequestHandler
    {
        private readonly Func<IResourceRequestHandler> factory;
        internal PresentationRequestHandler(Func<IResourceRequestHandler> factory){this.factory=factory;}
        public override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool isNavigation, bool isDownload, string requestInitiator, ref bool disableDefaultHandling)
        { return factory == null ? null : factory(); }
    }
}
