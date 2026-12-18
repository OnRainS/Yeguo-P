using System;

namespace YeGuo.Light.Desktop
{
    // Presentation only. Keep the official document, its login/session flow, and the game DOM intact.
    internal static class OfficialGameViewport
    {
        internal const string GameOnlyCss = @"html[data-yeguo-game-only],html[data-yeguo-game-only] body{background:#222230!important;} html[data-yeguo-game-only],html[data-yeguo-game-only] body#home{margin:0!important;padding:0!important;min-width:0!important;min-height:0!important;width:100%!important;background:#222230!important;overflow:hidden!important;}
html[data-yeguo-game-only] body#home > .header,html[data-yeguo-game-only] body#home > .picatown-home-bg,html[data-yeguo-game-only] body#home > .content_box,html[data-yeguo-game-only] body#home > .footer,html[data-yeguo-game-only] body#home > .foot_box,html[data-yeguo-game-only] body#home > .head_box > .container > .picatown-loader-download,html[data-yeguo-game-only] body#home > .head_box > .container > .picatown-tool-float,html[data-yeguo-game-only] body#home > .head_box > .container > .picatown-customer-float,html[data-yeguo-game-only] body#home > .head_box > .container > .nav_box{display:none!important;}
html[data-yeguo-game-only] body#home > .head_box,html[data-yeguo-game-only] body#home > .head_box > .container{width:100%!important;max-width:none!important;min-width:0!important;height:auto!important;min-height:0!important;margin:0!important;padding:0!important;border:0!important;overflow:visible!important;background:none!important;}
html[data-yeguo-game-only] body#home > .head_box > .container > .game.picatown-front-test-shell{position:relative!important;left:auto!important;right:auto!important;top:auto!important;width:950px!important;max-width:none!important;min-width:0!important;height:562px!important;min-height:0!important;padding:0!important;margin:0 auto!important;border:0!important;background:none!important;}
html[data-yeguo-game-only] #runtimePlayViewport{margin:0!important;width:950px!important;height:562px!important;}
@media(min-width:950px) and (min-height:562px){html[data-yeguo-game-only],html[data-yeguo-game-only] body#home{overflow:hidden!important;}}";

        // Only change the actual official homepage document, never the auth/API traffic.
        // Preserve original UTF-8 bytes except for the small local stylesheet and root marker.
        internal static byte[] RewriteHomeHtml(byte[] source, out bool applied)
        {
            applied = false;
            if (source == null || source.Length == 0 || source.Length > 2 * 1024 * 1024) return source;
            try
            {
                var utf8 = new System.Text.UTF8Encoding(false, true);
                string html = utf8.GetString(source);
                string[] expected = { "id=\"home\"", "class=\"game picatown-front-test-shell\"",
                    "id=\"runtimePlayViewport\"", "id=\"panelFlash\"", "id=\"panelH5\"",
                    "id=\"pkt-login-mask\"", "id=\"pkt-agreement-mask\"" };
                foreach (var item in expected)
                    if (html.IndexOf(item, StringComparison.OrdinalIgnoreCase) < 0) return source;
                if (html.IndexOf("yeguo-game-only-style", StringComparison.OrdinalIgnoreCase) >= 0) return source;
                int root = html.IndexOf("<html", StringComparison.OrdinalIgnoreCase);
                int headEnd = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                if (root < 0 || headEnd <= root + 5 || !(char.IsWhiteSpace(html[root+5]) || html[root+5] == '>')) return source;
                var result = html.Insert(headEnd, "<style id=\"yeguo-game-only-style\">" + GameOnlyCss + "</style>")
                    .Insert(root + 5, " data-yeguo-game-only=\"1\"");
                applied = true;
                return utf8.GetBytes(result);
            }
            catch { return source; }
        }
        internal static bool IsHomePage(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) &&
                uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                string.IsNullOrEmpty(uri.UserInfo) &&
                (string.Equals(uri.Host, "www.picatown.com", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(uri.Host, "picatown.com", StringComparison.OrdinalIgnoreCase)) &&
                (string.Equals(uri.AbsolutePath, "/info/", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(uri.AbsolutePath, "/info", StringComparison.OrdinalIgnoreCase));
        }

        // Apply only to the current, positively identified homepage layout.
        // Never move or recreate the native Flash object, H5 iframe, or login/consent dialogs.
        internal static string BuildScript(bool showFullWebsite)
        {
            string script = @"(function(full){
  if(location.protocol!=='https:' ||
     (location.hostname!=='www.picatown.com' && location.hostname!=='picatown.com') ||
     !/^\/info\/?$/i.test(location.pathname)) return 'unsupported';
  var key='yeguo-game-only-style', root=document.documentElement;
  var old=document.getElementById(key);
  if(full){
    if(old && old.parentNode) old.parentNode.removeChild(old);
    root.removeAttribute('data-yeguo-game-only');
    return 'website';
  }
  var viewport=document.querySelector('body#home > .head_box > .container > .game.picatown-front-test-shell > #runtimePlayViewport');
  if(!viewport || !viewport.querySelector('#panelFlash') || !viewport.querySelector('#panelH5') ||
     !document.getElementById('pkt-login-mask') || !document.getElementById('pkt-agreement-mask')){
    if(old && old.parentNode) old.parentNode.removeChild(old);
    root.removeAttribute('data-yeguo-game-only');
    return 'layout-not-found';
  }
  if(!old){
    var style=document.createElement('style');
    style.id=key;
    style.textContent=__YG_CSS__;
    (document.head||root).appendChild(style);
  }
  root.setAttribute('data-yeguo-game-only','1');
  window.scrollTo(0,0);
  return 'game-only';
})(" + (showFullWebsite ? "true" : "false") + ")";
            return script.Replace("__YG_CSS__", Newtonsoft.Json.JsonConvert.ToString(GameOnlyCss));
        }

        // Context-created runs before the full load event. The official page can keep
        // waiting on unrelated external resources; DOMContentLoaded is sufficient.
        internal static string BuildAtDomReadyScript(bool showFullWebsite)
        {
            return "(function(){function apply(){try{var result=" + BuildScript(showFullWebsite) +
                @";if(result!=='unsupported'){
                    var header=document.querySelector('.header'), game=document.getElementById('runtimePlayViewport');
                    console.info('[YeGuoViewport] '+result+' header='+(header?getComputedStyle(header).display:'missing')+
                        ' game='+(game?game.getBoundingClientRect().width+'x'+game.getBoundingClientRect().height:'missing'));
                }}catch(e){console.info('[YeGuoViewport] early script error');}}
                if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',apply,{once:true});else apply();})()";
        }
    }
}
