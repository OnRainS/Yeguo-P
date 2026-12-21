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
                !(OfficialGameViewport.IsHomePage(request.Url) || QqGameViewport.IsPage(request.Url) || Channel4399Viewport.IsPresentationPage(request.Url) || Channel2144Viewport.Matches(request.Url)) ||
                !string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase) ||
                response.StatusCode != 200 || !string.Equals(response.MimeType, "text/html", StringComparison.OrdinalIgnoreCase))
                return null;

            long length;
            if (long.TryParse(response.Headers["Content-Length"], out length) && length > 2 * 1024 * 1024)
                return null;
            return new HomeHtmlResponseFilter(QqGameViewport.IsPage(request.Url), Channel4399Viewport.IsPresentationPage(request.Url), Channel2144Viewport.Matches(request.Url), request.Url.IndexOf("/gateway/enter/gid/12/sid/", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private sealed class HomeHtmlResponseFilter : IResponseFilter
        {
            private readonly MemoryStream input = new MemoryStream();
            private readonly bool qq;
            private readonly bool channel4399;
            private readonly bool channel2144;
            private readonly bool channel2144Post;
            private byte[] output;
            private int offset;
            internal HomeHtmlResponseFilter(bool qqPage, bool is4399, bool is2144, bool is2144Post) { qq = qqPage; channel4399 = is4399; channel2144 = is2144; channel2144Post = is2144Post; }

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
                        output = qq ? QqGameViewport.RewriteHtml(input.ToArray(), out applied)
                            : channel4399 ? Channel4399Viewport.RewriteHtml(input.ToArray(), out applied)
                            : channel2144 ? Channel2144Viewport.RewriteHtml(input.ToArray(), out applied, channel2144Post)
                            : OfficialGameViewport.RewriteHomeHtml(input.ToArray(), out applied);
                        try
                        {
                            string logs = Path.Combine(LightPaths.ComponentDirectory, "Logs");
                            Directory.CreateDirectory(logs);
                            File.AppendAllText(Path.Combine(logs, "game-viewport.log"),
                                DateTime.Now.ToString("HH:mm:ss") + (qq ? " qq-html-filter applied=" : channel4399 ? " 4399-html-filter applied=" : channel2144 ? " 2144-html-filter applied=" : " html-filter applied=") + applied + " bytes=" + input.Length + Environment.NewLine);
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
