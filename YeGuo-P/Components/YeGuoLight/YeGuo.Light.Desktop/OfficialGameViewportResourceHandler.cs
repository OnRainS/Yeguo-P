using System;
using System.IO;
using CefSharp;

namespace YeGuo.Light.Desktop
{
    // Local presentation filter for the one verified public homepage GET.
    // It neither changes request data nor touches login/API responses.
    internal sealed class OfficialGameViewportResourceHandler : CefSharp.Handler.ResourceRequestHandler
    {
        private readonly Func<bool> _showFullWebsite;
        internal OfficialGameViewportResourceHandler(Func<bool> showFullWebsite) { _showFullWebsite = showFullWebsite; }

        protected override IResponseFilter GetResourceResponseFilter(IWebBrowser chromiumWebBrowser, IBrowser browser,
            IFrame frame, IRequest request, IResponse response)
        {
            if (_showFullWebsite == null || _showFullWebsite() || request == null || response == null ||
                !OfficialGameViewport.IsHomePage(request.Url) ||
                !string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase) ||
                response.StatusCode != 200 || !string.Equals(response.MimeType, "text/html", StringComparison.OrdinalIgnoreCase))
                return null;

            long length;
            if (long.TryParse(response.Headers["Content-Length"], out length) && length > 2 * 1024 * 1024)
                return null;
            return new HomeHtmlResponseFilter();
        }

        private sealed class HomeHtmlResponseFilter : IResponseFilter
        {
            private readonly MemoryStream input = new MemoryStream();
            private byte[] output;
            private int offset;

            public bool InitFilter() { return true; }

            public FilterStatus Filter(Stream dataIn, out long dataInRead, Stream dataOut, out long dataOutWritten)
            {
                dataInRead = dataOutWritten = 0;
                try
                {
                    if (dataIn != null)
                    {
                        var buffer = new byte[8192];
                        int read;
                        while ((read = dataIn.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            input.Write(buffer, 0, read);
                            dataInRead += read;
                        }
                        return FilterStatus.NeedMoreData;
                    }
                    if (output == null)
                    {
                        bool applied;
                        output = OfficialGameViewport.RewriteHomeHtml(input.ToArray(), out applied);
                        try
                        {
                            string logs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
                            Directory.CreateDirectory(logs);
                            File.AppendAllText(Path.Combine(logs, "game-viewport.log"),
                                DateTime.Now.ToString("HH:mm:ss") + " html-filter applied=" + applied + " bytes=" + input.Length + Environment.NewLine);
                        }
                        catch { }
                    }
                    int count = Math.Min((int)Math.Min(int.MaxValue, dataOut.Length), output.Length - offset);
                    if (count > 0)
                    {
                        dataOut.Write(output, offset, count);
                        offset += count;
                        dataOutWritten = count;
                    }
                    return offset >= output.Length ? FilterStatus.Done : FilterStatus.NeedMoreData;
                }
                catch { return FilterStatus.Error; }
            }

            public void Dispose() { input.Dispose(); }
        }
    }
}
