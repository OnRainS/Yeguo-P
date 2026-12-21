using System;
using System.Text;
namespace YeGuo.Light.Desktop
{
    internal static class Channel2144Viewport
    {
        internal static bool Matches(string address)
        {
            if(!Uri.TryCreate(address,UriKind.Absolute,out var u)) return false;
            if ((u.Scheme!=Uri.UriSchemeHttp&&u.Scheme!=Uri.UriSchemeHttps) || !string.Equals(u.Host,"web.2144.cn",StringComparison.OrdinalIgnoreCase)) return false;
            var path=u.AbsolutePath.TrimEnd('/');
            return string.Equals(path,"/pkt",StringComparison.OrdinalIgnoreCase) || path.StartsWith("/gateway/enter/gid/12/sid/",StringComparison.OrdinalIgnoreCase);
        }
        internal static byte[] RewriteHtml(byte[] source,out bool applied, bool postServer = false)
        {
            applied=false;if(source==null||source.Length==0||source.Length>2*1024*1024)return source;
            try {
                var utf8=new UTF8Encoding(false,true);var html=utf8.GetString(source);
                if(html.IndexOf("yeguo-2144-viewport",StringComparison.OrdinalIgnoreCase)>=0)return source;
                int root=html.IndexOf("<html",StringComparison.OrdinalIgnoreCase),head=html.IndexOf("</head>",StringComparison.OrdinalIgnoreCase);
                if(root>=0 && !(char.IsWhiteSpace(html[root+5])||html[root+5]=='>')) return source;
                if(head<0){
                    var body=html.IndexOf("<body",StringComparison.OrdinalIgnoreCase);
                    if(body>=0) head=body;
                    else { var h=html.IndexOf("<head",StringComparison.OrdinalIgnoreCase); head=h>=0?html.IndexOf('>',h)+1:0; }
                }
                if(head<0)return source;
                // The /pkt response is filtered before Chromium parses its body.
                // Install the final selector layout here to prevent first-paint
                // flash of the uncropped 2144 portal. Post-server is JS-owned.
                var css = postServer ? "" :
                    "html,body{margin:0!important;padding:0!important;width:100%!important;height:100%!important;overflow:hidden!important;background:#222230!important}"+
                    ".headerbox,#footer,.head .m_eyes,.head .logo,.head .inf,.head .m_adoth,.second,.m_script{display:none!important}"+
                    ".head,.head .w960,.head .m_online{position:static!important;margin:0!important;padding:0!important;width:auto!important;height:auto!important;min-width:0!important;overflow:visible!important;background:transparent!important}"+
                    "iframe#mainiframe{display:block!important;position:fixed!important;left:50%!important;top:50%!important;width:565px!important;height:413px!important;max-width:none!important;max-height:none!important;margin:0!important;padding:0!important;border:0!important;transform:translate(-50%,-50%)!important;transform-origin:center!important;background:transparent!important}";
                var boot="<style id=\"yeguo-2144-viewport\">"+css+"</style>";
                applied=true;
                if(root>=0) html=html.Insert(root+5," data-yeguo-2144=\"1\"");
                // Put CSS at the beginning of HEAD, before any provider scripts or
                // styles can paint the full portal. The response is buffered until
                // this rewrite completes, as for the official channel.
                var headStart = html.IndexOf("<head", StringComparison.OrdinalIgnoreCase);
                if (headStart >= 0)
                {
                    var headOpenEnd = html.IndexOf('>', headStart);
                    if (headOpenEnd >= 0) head = headOpenEnd + 1;
                }
                return utf8.GetBytes(html.Insert(head,boot));
            } catch {return source;}
        }
    }
}
