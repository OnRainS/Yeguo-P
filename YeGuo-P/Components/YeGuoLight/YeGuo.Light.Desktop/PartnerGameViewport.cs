using System;
using System.IO;
using System.Text;

namespace YeGuo.Light.Desktop
{
    // Host and app route are checked a second time inside the resource, at execution time.
    internal static class PartnerGameViewport
    {
        private static string ReadSource(string name)
        {
            using (var input = typeof(PartnerGameViewport).Assembly.GetManifestResourceStream(name))
            using (var reader = new StreamReader(input ?? throw new InvalidDataException("Missing partner viewport resource"), Encoding.UTF8))
                return reader.ReadToEnd();
        }
        private static readonly Lazy<string> Resource = new Lazy<string>(() => ReadSource("YeGuo.Light.PartnerViewport.js")
            + "(window, document, location.href);");
        private static readonly Lazy<string> Consultation = new Lazy<string>(() => ReadSource("YeGuo.Light.PartnerQqConsult.js"));

        internal static bool Matches(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                return false;
            var path = u.AbsolutePath.TrimEnd('/');
            return ((u.Host == "www.7k7k.com" || u.Host == "7k7k.com") && path == "/special/pikatang")
                || (u.Host == "news.7k7k.com" && (path == "/pkt" || path == "/pkt/index.html"))
                || (u.Host == "web.2144.cn" && (path == "/pkt" || path.StartsWith("/gateway/enter/gid/12/sid/", StringComparison.OrdinalIgnoreCase)))
                || (u.Host == "game.qzone.qq.com" && path == "/1105053800");
        }

        internal static string Script => Resource.Value;
        internal static bool IsQqGamePage(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) &&
            (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) &&
            u.Host == "game.qzone.qq.com" && u.AbsolutePath.TrimEnd('/') == "/1105053800";
        internal static string QqConsultScript(bool main, bool enabled) => Consultation.Value + "(window,document,location.href," +
            (main ? "true" : "false") + ");if(window.__ygQqConsultChrome)window.__ygQqConsultChrome.setEnabled(" +
            (enabled ? "true" : "false") + ");";
    }
}
