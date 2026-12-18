using CefSharp;

namespace Yeguo.Cef.Internals
{
    internal interface IHandlerWrapper<THandler>
    {
        THandler Handler { get; }
        IWebBrowser TargetBrowser { get; }
    }
}
