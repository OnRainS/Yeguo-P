using System;
using System.Text;

namespace YeGuo.Light.Desktop
{
    internal static class QqGameViewport
    {
        internal const string Css = @"html[data-yeguo-qq-game],html[data-yeguo-qq-game] body{margin:0!important;padding:0!important;min-width:0!important;min-height:0!important;width:100%!important;height:100%!important;background:#222230!important;overflow:hidden!important;}
html[data-yeguo-qq-game] iframe[src*='tencent.picatown.com']{position:fixed!important;left:50%!important;top:50%!important;right:auto!important;bottom:auto!important;width:950px!important;height:562px!important;max-width:none!important;max-height:none!important;margin:0!important;padding:0!important;border:0!important;transform:translate(-50%,-50%)!important;transform-origin:center!important;z-index:2147483000!important;}
html[data-yeguo-qq-game] iframe[src*='webpage.qidian.qq.com/qidian/chatv3/'],html[data-yeguo-qq-game] iframe[src*='webpage.qidian.qq.com'][src*='/qidian/'],html[data-yeguo-qq-game] [data-yg-qq-consult-chrome]{display:none!important;visibility:hidden!important;}
html[data-yeguo-qq-game] body>header,html[data-yeguo-qq-game] body>nav,html[data-yeguo-qq-game] .qz-topbar,html[data-yeguo-qq-game] .qz-top-bar,html[data-yeguo-qq-game] .qz_topbar,html[data-yeguo-qq-game] #qz-topbar,html[data-yeguo-qq-game] #qz_topbar,html[data-yeguo-qq-game] .qzone-topbar,html[data-yeguo-qq-game] .qzone-top-bar,html[data-yeguo-qq-game] .qzone_topbar,html[data-yeguo-qq-game] #qzone-topbar,html[data-yeguo-qq-game] #qzone_topbar,html[data-yeguo-qq-game] #top_toolbar,html[data-yeguo-qq-game] #qz_head,html[data-yeguo-qq-game] #qz_footer,html[data-yeguo-qq-game] #qzone_header,html[data-yeguo-qq-game] #qzoneHeader,html[data-yeguo-qq-game] #qzone_top,html[data-yeguo-qq-game] #app_sidebar,html[data-yeguo-qq-game] .app-sidebar,html[data-yeguo-qq-game] .game-recommend,html[data-yeguo-qq-game] .qz-ad{display:none!important;}";

        internal static bool IsPage(string address)
        {
            Uri u;
            return Uri.TryCreate(address, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
                string.Equals(u.Host, "game.qzone.qq.com", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(u.AbsolutePath.TrimEnd('/'), "/1105053800", StringComparison.OrdinalIgnoreCase);
        }

        internal static byte[] RewriteHtml(byte[] source, out bool applied)
        {
            applied=false;
            if(source==null || source.Length==0 || source.Length>2*1024*1024) return source;
            try {
                var utf8=new UTF8Encoding(false,true); var html=utf8.GetString(source);
                if(html.IndexOf("yeguo-qq-game-style",StringComparison.OrdinalIgnoreCase)>=0) return source;
                int root=html.IndexOf("<html",StringComparison.OrdinalIgnoreCase), head=html.IndexOf("</head>",StringComparison.OrdinalIgnoreCase);
                if(root<0 || head<=root+5 || !(char.IsWhiteSpace(html[root+5])||html[root+5]=='>')) return source;
                const string consultGuard = "";
                var result=html.Insert(head,"<style id=\"yeguo-qq-game-style\">"+Css+"</style>"+consultGuard).Insert(root+5," data-yeguo-qq-game=\"1\"");
                applied=true; return utf8.GetBytes(result);
            } catch { return source; }
        }
    }
}
