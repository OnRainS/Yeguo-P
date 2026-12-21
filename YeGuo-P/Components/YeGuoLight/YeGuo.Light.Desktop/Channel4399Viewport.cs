using System;

namespace YeGuo.Light.Desktop
{
    internal static class Channel4399Viewport
    {
        internal static bool Matches(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Host == "my.4399.com" && uri.AbsolutePath.StartsWith("/yxpkt/", StringComparison.Ordinal);


        internal static bool IsPresentationPage(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Host, "my.4399.com", StringComparison.OrdinalIgnoreCase)) return false;
            var path = uri.AbsolutePath.TrimEnd('/');
            return string.Equals(path, "/yxpkt", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("/yxpkt/tpl-", StringComparison.OrdinalIgnoreCase);
        }

        internal static byte[] RewriteHtml(byte[] source, out bool applied)
        {
            applied = false;
            if (source == null || source.Length == 0 || source.Length > 2 * 1024 * 1024) return source;
            try
            {
                var utf8 = new System.Text.UTF8Encoding(false, true);
                var html = utf8.GetString(source);
                if (html.IndexOf("yeguo-4399-viewport", StringComparison.OrdinalIgnoreCase) >= 0) return source;
                var root = html.IndexOf("<html", StringComparison.OrdinalIgnoreCase);
                var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                if (root < 0 || head <= root + 5 || !(char.IsWhiteSpace(html[root + 5]) || html[root + 5] == '>')) return source;
                const string css = "html,body{background:#222230!important;margin:0!important;min-width:0!important;overflow:hidden!important}"+
                    "#xfk #j-sfgg_mod,#xfk .allTxt_box,.my_topbar,.my_footer,.frm_header>.hd-nav,.frm_header>.hd-start,.frm_header>.m-info{display:none!important}"+
                    ".my_ftop{visibility:hidden!important}.my_ftop,.my_fbtm,.view,.wg-head,.layer-opt,.frm_header{background:none!important;transform:none!important;overflow:visible!important}"+
                    ".frm_header>#xfk,.frm_header>.GameDiv{visibility:visible!important;position:fixed!important;left:50%!important;top:50%!important;margin:0!important;transform:translate(-50%,-50%)!important}"+
                    ".frm_header>#xfk{width:622px!important;opacity:1!important}.frm_header>.GameDiv,#GameFrame{width:950px!important;height:562px!important;padding:0!important;border:0!important;background:#222230!important}#GameFrame{display:block!important;margin:0!important}";
                var boot = "<style id=\"yeguo-4399-viewport\">" + css + "</style><script>document.documentElement.setAttribute('data-yeguo-4399','1');</script>";
                applied = true;
                return utf8.GetBytes(html.Insert(head, boot));
            }
            catch { return source; }
        }

        // Retain the native nodes and their handlers. GameDiv visibility is controlled by 4399.
        internal const string Script = @"(function(){
 if(location.hostname!=='my.4399.com'||!/^\/yxpkt\/(?:tpl-[^/]*)?$/.test(location.pathname)||window.__yg4399)return;
 window.__yg4399=true;
 const style=document.createElement('style');
 style.textContent='html,body{background:#222230!important;margin:0!important;min-width:0!important;overflow:hidden!important}'+
 '#xfk #j-sfgg_mod,#xfk .allTxt_box,.my_topbar,.my_footer,.frm_header>.hd-nav,.frm_header>.hd-start,.frm_header>.m-info{display:none!important}'+
 '.my_ftop{visibility:hidden!important}'+
 '.my_ftop,.my_fbtm,.view,.wg-head,.layer-opt,.frm_header{background:none!important;transform:none!important;overflow:visible!important}'+
 '.frm_header>#xfk,.frm_header>.GameDiv{visibility:visible!important;position:fixed!important;left:50%!important;top:50%!important;margin:0!important;transform:translate(-50%,-50%)!important}'+
 '.frm_header>#xfk{width:622px!important;opacity:1!important}'+
 'html[data-yg-select] #xfk .m_all_ser,html[data-yg-select] .frm_header>#xfk{display:block!important}'+
 'html[data-yg-play] .frm_header>#xfk{display:none!important}'+
 '.frm_header>.GameDiv,#GameFrame{width:950px!important;height:562px!important;padding:0!important;border:0!important;background:#222230!important}'+
 '#GameFrame{display:block!important;margin:0!important}';
 function install(){
   if(!document.documentElement)return;
   if(!style.isConnected)(document.head||document.documentElement).appendChild(style);
   const panel=document.querySelector('.frm_header>#xfk');
   const frame=document.querySelector('.frm_header>.GameDiv>#GameFrame');
   if(!panel||!frame)return;
   scan.disconnect();
   const box=frame.parentElement;
   function update(){
     const playing=getComputedStyle(box).display!=='none';
     document.documentElement.toggleAttribute('data-yg-play',playing);
     document.documentElement.toggleAttribute('data-yg-select',!playing);
   }
   new MutationObserver(update).observe(box,{attributes:true,attributeFilter:['style','class']});
   update();
 }
 const scan=new MutationObserver(install);
 scan.observe(document,{childList:true,subtree:true});
 install();
})();";
    }
}
