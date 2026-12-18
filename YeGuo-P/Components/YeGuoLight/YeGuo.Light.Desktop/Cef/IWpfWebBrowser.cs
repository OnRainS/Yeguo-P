using CefSharp;
using System.Windows;
using System.Windows.Threading;

namespace Yeguo.Cef
{
    public interface IWpfWebBrowser : IWebBrowser, IInputElement
    {
        Dispatcher Dispatcher { get; }
        string Title { get; }
    }
}