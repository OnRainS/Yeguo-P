using System;
using CefSharp;
using System.Security.Cryptography.X509Certificates;
namespace YeGuo.Light.Desktop
{
    // Preserve the private bridge request handler, but guarantee the same response-level
    // presentation filter used by the official server is available for every request.
    internal sealed class CompositeRequestHandler : Yeguo.Flash.Handlers.RequestHandler
    {
        readonly IRequestHandler inner; readonly Func<IResourceRequestHandler> presentation;
        internal CompositeRequestHandler(IRequestHandler inner, Func<IResourceRequestHandler> presentation){this.inner=inner;this.presentation=presentation;}
        public override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser w,IBrowser b,IFrame f,IRequest r,bool nav,bool dl,string initiator,ref bool disable){
            var p=presentation==null?null:presentation();
            var q=inner==null?null:inner.GetResourceRequestHandler(w,b,f,r,nav,dl,initiator,ref disable);
            return q==null?p:new CompositeResourceRequestHandler(q,p);
        }
        public override bool OnBeforeBrowse(IWebBrowser w,IBrowser b,IFrame f,IRequest r,bool u,bool red){return inner!=null&&inner.OnBeforeBrowse(w,b,f,r,u,red);}
        public override bool OnOpenUrlFromTab(IWebBrowser w,IBrowser b,IFrame f,string u,WindowOpenDisposition d,bool g){return inner!=null&&inner.OnOpenUrlFromTab(w,b,f,u,d,g);}
        public override bool GetAuthCredentials(IWebBrowser w,IBrowser b,string o,bool p,string h,int port,string realm,string scheme,IAuthCallback cb){return inner!=null&&inner.GetAuthCredentials(w,b,o,p,h,port,realm,scheme,cb);}
        public override bool OnCertificateError(IWebBrowser w,IBrowser b,CefErrorCode e,string u,ISslInfo s,IRequestCallback cb){return inner!=null&&inner.OnCertificateError(w,b,e,u,s,cb);}
    }
    internal sealed class CompositeResourceRequestHandler : IResourceRequestHandler
    {
        readonly IResourceRequestHandler inner,presentation; internal CompositeResourceRequestHandler(IResourceRequestHandler i,IResourceRequestHandler p){inner=i;presentation=p;}
        public ICookieAccessFilter GetCookieAccessFilter(IWebBrowser w,IBrowser b,IFrame f,IRequest r){return inner.GetCookieAccessFilter(w,b,f,r)??presentation?.GetCookieAccessFilter(w,b,f,r);}
        public CefReturnValue OnBeforeResourceLoad(IWebBrowser w,IBrowser b,IFrame f,IRequest r,IRequestCallback c){return inner.OnBeforeResourceLoad(w,b,f,r,c);}
        public IResourceHandler GetResourceHandler(IWebBrowser w,IBrowser b,IFrame f,IRequest r){return inner.GetResourceHandler(w,b,f,r)??presentation?.GetResourceHandler(w,b,f,r);}
        public void OnResourceRedirect(IWebBrowser w,IBrowser b,IFrame f,IRequest r,IResponse resp,ref string u){inner.OnResourceRedirect(w,b,f,r,resp,ref u);}
        public bool OnResourceResponse(IWebBrowser w,IBrowser b,IFrame f,IRequest r,IResponse resp){return inner.OnResourceResponse(w,b,f,r,resp);}
        public IResponseFilter GetResourceResponseFilter(IWebBrowser w,IBrowser b,IFrame f,IRequest r,IResponse resp){return presentation?.GetResourceResponseFilter(w,b,f,r,resp)??inner.GetResourceResponseFilter(w,b,f,r,resp);}
        public void OnResourceLoadComplete(IWebBrowser w,IBrowser b,IFrame f,IRequest r,IResponse resp,UrlRequestStatus st,long n){inner.OnResourceLoadComplete(w,b,f,r,resp,st,n);}
        public bool OnProtocolExecution(IWebBrowser w,IBrowser b,IFrame f,IRequest r){return inner.OnProtocolExecution(w,b,f,r);}
        public void Dispose(){inner.Dispose();presentation?.Dispose();}
    }
}
