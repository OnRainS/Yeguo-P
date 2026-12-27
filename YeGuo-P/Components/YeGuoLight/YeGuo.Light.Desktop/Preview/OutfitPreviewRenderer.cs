using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YeGuo.Light.Core;
using YeguoModules.Services.Catalog;
using Newtonsoft.Json.Linq;

namespace YeGuo.Light.Desktop
{
    // Standalone port of YeGuo P's standing-preview layer order.
    internal static class OutfitPreviewRenderer
    {
        private static readonly string[] Parts = {"cset","hair","clot","pant","coat","hats","bear","glas","mask","wing"};
        private static readonly string[] Layers = {"hair:head_back","wing:body","base","pant:body","clot:body","coat:body","bear:head_front","glas:head_front","cset:body","hair:head_front","mask:head_front","hats:head_front","wing:wing_mask"};
        private static readonly string BaseRoot = Path.Combine(LightPaths.Cache, "PreviewAssets");
        private static readonly string ResourceRoot = ResolveResourceRoot(AppDomain.CurrentDomain.BaseDirectory);
        private static readonly string Catalog = File.Exists(Path.Combine(ResourceRoot,"data","official_costume_config.json"))
            ? Path.Combine(ResourceRoot,"data","official_costume_config.json")
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Assets","Preview","costumeConfig.json");

        internal static string ResolveResourceRoot(string baseDirectory) =>
            Path.Combine(LightPaths.ResolveDataRoot(baseDirectory), "Resources");

        private static readonly Lazy<JObject> RenderMeta = new Lazy<JObject>(() =>
        {
            var path = Path.Combine(ResourceRoot, "data", "costume_render_meta.json");
            try { if (File.Exists(path)) return JObject.Parse(File.ReadAllText(path)); }
            catch (Exception ex) when (ex is IOException || ex is Newtonsoft.Json.JsonException || ex is UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("Preview metadata: " + ex.Message); }
            return new JObject();
        });

        private static bool Flag(string code, string property) =>
            code != null && (bool?)RenderMeta.Value[code]?[property] == true;

        private static readonly string Manifest = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Assets","Preview","resource_list.txt");
        private static readonly System.Threading.SemaphoreSlim Downloads = new System.Threading.SemaphoreSlim(3);
        private static readonly Lazy<System.Collections.Generic.HashSet<string>> Metadata = new Lazy<System.Collections.Generic.HashSet<string>>(() => new System.Collections.Generic.HashSet<string>((File.Exists(Catalog) ? JArray.Parse(File.ReadAllText(Catalog)) : new JArray()).OfType<JObject>().Select(x => Code((int?)x["sex"]??0,(string)x["part"]??"",(int?)x["serial"]??0)),StringComparer.OrdinalIgnoreCase));
        private static readonly Lazy<System.Collections.Generic.Dictionary<string,string>> Hashes = new Lazy<System.Collections.Generic.Dictionary<string,string>>(() => {
            var map=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if(File.Exists(Manifest)) foreach(var line in File.ReadLines(Manifest)) { int comma=line.IndexOf(','); if(comma>0) map[line.Substring(0,comma).Trim()]=line.Substring(comma+1).Trim(); }
            return map;
        });
        private static string Code(int sex,string part,int serial) => (sex==1?"m":sex==2?"f":"u")+"_"+part+serial.ToString("000");
        private static string Folder(int sex) => sex==1?"boy":sex==2?"girl":"all";
        private static string ResolveCode(string part,int serial,int? variant) {
            var zipRoot=Path.Combine(BaseRoot,"zips");
            // Explicit variants must never borrow the other model's same-number garment.
            var candidates = variant.HasValue ? new[] { variant.Value } : new[] { 2, 0, 1 };
            foreach(int candidate in candidates) {
                var code=Code(candidate,part,serial);
                if(PackedCostume(code)!=null || Directory.Exists(LooseDirectory(code)))return code;
                var flash=FlashCostume(code);
                if(flash!=null && flash.IsAvailable)return code;
                if(Directory.Exists(zipRoot) && (Directory.GetFiles(zipRoot,code+"_*.zip").Length>0 || File.Exists(Path.Combine(zipRoot,code+".zip"))))return code;

            }
            return candidates.Select(x => Code(x,part,serial)).FirstOrDefault(Metadata.Value.Contains)
                ?? Code(candidates[0],part,serial);
        }
        private static GameVisualAssetSource FlashCostume(string code) {
            string folder=Folder(code.StartsWith("m_",StringComparison.OrdinalIgnoreCase)?1:code.StartsWith("f_",StringComparison.OrdinalIgnoreCase)?2:0);
            string key="actorCostume/"+folder+"/"+code+".swf";
            return GameVisualAssetCache.OpenSource(AppDomain.CurrentDomain.BaseDirectory,"Flash/"+key,key);
        }
        private static string LooseDirectory(string code) => Path.Combine(ResourceRoot, "h5_costumes", code);
        private static string PackedCostume(string code) {
            var root=Path.Combine(ResourceRoot,"CostumePacks");
            var file=Path.Combine(root,code+".ygc");
            return File.Exists(file)?file:null;
        }
        private static async Task<string> Resource(string code) {
            // YeGuo P already indexes extracted costume layers in .ygc packs.
            // Prefer the shared resource store instead of a second downloader.
            var packed=PackedCostume(code);
            if (File.Exists(Path.Combine(LooseDirectory(code), "player_override.flag"))) return null;
            if(packed!=null)return packed;
            if (Directory.Exists(LooseDirectory(code)) && Directory.EnumerateFiles(LooseDirectory(code), "*.png").Any()) return null;
            // Previously downloaded costume archives are valid even without a
            // release manifest; use them before attempting any network lookup.
            var zipRoot=Path.Combine(BaseRoot,"zips");
            if(Directory.Exists(zipRoot)) {
                var matches=Directory.GetFiles(zipRoot,code+"_*.zip");
                if(matches.Length>0)return matches[0];
                var plain=Path.Combine(zipRoot,code+".zip");
                if(File.Exists(plain))return plain;
            }
            var relative="actorCostume/"+Folder(code[0]=='m'?1:code[0]=='f'?2:0)+"/"+code+".zip";
            var source=GameVisualAssetCache.OpenSource(AppDomain.CurrentDomain.BaseDirectory,"Display/"+relative,relative);
            if(source!=null && source.IsAvailable) {
                string file=Path.Combine(BaseRoot,"zips",code+".zip");
                if(!File.Exists(file)) { Directory.CreateDirectory(Path.GetDirectoryName(file)); var data=source.ReadAllBytes(); if(data!=null) File.WriteAllBytes(file,data); }
                if(File.Exists(file))return file;
            }
            string hash;
            if(!Hashes.Value.TryGetValue(relative,out hash) || hash.Length!=32)return null;
            string target=Path.Combine(BaseRoot,"zips",code+"_"+hash+".zip");
            if(File.Exists(target))return target;
            await Downloads.WaitAsync();
            try {
                if(File.Exists(target))return target;
                var uri="https://web.picatown.com/release/res/"+relative.Substring(0,relative.LastIndexOf('/')+1)+hash+"_"+code+".zip";
                byte[] bytes;
                using(var client=new WebClient()) bytes=await client.DownloadDataTaskAsync(uri);
                if(bytes.Length<4 || bytes.Length>32*1024*1024 || bytes[0]!=80 || bytes[1]!=75)return null;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.WriteAllBytes(temp,bytes); File.Move(temp,target);
                return target;
            } catch(WebException) {return null;} finally {Downloads.Release();}
        }
        private static BitmapSource FromFlash(string code,string layer) {
            try {
                var source=FlashCostume(code);
                if(source==null || !source.IsAvailable)return null;
                string className=layer=="head_back"?code+"_back":code;
                SwfCatalogExtractor.SwfBitmapFrame frame; string diagnostic;
                if(!SwfCatalogExtractor.TryReadFlashSymbolSourceFrame(source,className,false,out frame,out diagnostic) || frame==null || frame.Bgra32==null)return null;
                var bitmap=BitmapSource.Create(frame.Width,frame.Height,96,96,PixelFormats.Bgra32,null,frame.Bgra32,frame.Width*4);
                bitmap.Freeze();
                Int32Rect crop;
                if(bitmap.PixelWidth>=700 && bitmap.PixelHeight>=780) {
                    int y=layer=="head_front"?0:layer=="head_back"?150:layer=="body"?300:layer=="wing_mask"?450:-1;
                    if(y<0)return null; crop=new Int32Rect(600,y,100,150);
                } else if(bitmap.PixelWidth==160 && bitmap.PixelHeight==60 && (layer=="head_front"||layer=="head_back")) {
                    crop=new Int32Rect(layer=="head_front"?40:120,0,40,60);
                } else if(bitmap.PixelWidth>=100 && bitmap.PixelHeight==150) crop=new Int32Rect(0,0,100,150); else return null;
                var cropped=new CroppedBitmap(bitmap,crop);cropped.Freeze();return cropped;
            } catch(Exception ex) when(ex is InvalidDataException || ex is IOException || ex is NotSupportedException || ex is ArgumentException) { return null; }
        }
        private static BitmapSource Layer(string path, string code, string layer)
        {
            var folder = LooseDirectory(code);
            bool masked = layer.StartsWith("head_") && Flag(code, "useMask");
            var file = Path.Combine(folder, layer + ".png");
            if (masked && File.Exists(Path.Combine(folder, layer + "_masked.png")))
                file = Path.Combine(folder, layer + "_masked.png");
            if (File.Exists(file))
            {
                using (var stream = File.OpenRead(file))
                {
                    var source = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
                    source.Freeze();
                    return source;
                }
            }
            if (File.Exists(Path.Combine(folder, "player_override.flag"))) return null;
            return FromZip(path, code, layer) ?? FromFlash(code, layer);
        }

        private static BitmapSource FromZip(string path,string code,string layer) {
            if(path==null)return null;
            try {
                using(var zip=ZipFile.OpenRead(path)) {
                    if(path.EndsWith(".ygc",StringComparison.OrdinalIgnoreCase)) {
                        var layerEntry=layer.StartsWith("head_") && Flag(code,"useMask")
                            ? zip.GetEntry(layer+"_masked.png") : null;
                        layerEntry=layerEntry ?? zip.GetEntry(layer+".png");
                        if(layerEntry==null)return null;
                        using(var input=layerEntry.Open()) using(var memory=new MemoryStream()) {
                            input.CopyTo(memory);memory.Position=0;
                            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=memory;image.EndInit();image.Freeze();
                            return image;
                        }
                    }
                    var dataEntry=zip.GetEntry("data.json"); if(dataEntry==null)return null;
                    JObject data; using(var reader=new StreamReader(dataEntry.Open())) data=JObject.Parse(reader.ReadToEnd());
                    var symbols=data["symbols"] as JArray; if(symbols==null)return null;
                    string className=code;
                    if(layer=="head_back") className=code+"_back";
                    var symbol=symbols.OfType<JObject>().FirstOrDefault(x=>string.Equals((string)x["className"],className,StringComparison.OrdinalIgnoreCase) && x["path"]!=null)
                        ?? symbols.OfType<JObject>().FirstOrDefault(x=>string.Equals((string)x["className"],code,StringComparison.OrdinalIgnoreCase) && x["path"]!=null);
                    if(symbol==null)return null; var entry=zip.GetEntry((string)symbol["path"]); if(entry==null)return null;
                    BitmapSource source; using(var input=entry.Open()) using(var memory=new MemoryStream()) {input.CopyTo(memory);memory.Position=0;var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=memory;image.EndInit();image.Freeze();source=image;}
                    Int32Rect crop;
                    if(source.PixelWidth>=700 && source.PixelHeight>=780) {
                        int y=layer=="head_front"?0:layer=="head_back"?150:layer=="body"?300:layer=="wing_mask"?450:-1;
                        if(y<0)return null; crop=new Int32Rect(600,y,100,150);
                    } else if(source.PixelWidth==160 && source.PixelHeight==60 && (layer=="head_front"||layer=="head_back")) {
                        crop=new Int32Rect(layer=="head_front"?40:120,0,40,60);
                    } else if(source.PixelWidth>=100 && source.PixelHeight==150) crop=new Int32Rect(0,0,100,150); else return null;
                    var cropped=new CroppedBitmap(source,crop);cropped.Freeze();return cropped;
                }
            }catch(Exception ex) when(ex is InvalidDataException || ex is IOException || ex is NotSupportedException){return null;}
        }
        private static BitmapSource Base(string name) {
            // Formal Light packages share YeGuo P's ActorBase directly under current/Assets.
            // Keep the historical Preview path and the outer-layout fallback for compatibility.
            var candidates=new[]{
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Assets","ActorBase",name),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Assets","Preview","ActorBase",name),
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","Assets","ActorBase",name))
            };
            string path=candidates.FirstOrDefault(File.Exists); if(path==null)return null;
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.UriSource=new Uri(path);image.EndInit();image.Freeze();return image;
        }
        public static async Task<bool> Render(string share,string target) {
            int[] slots,variants;
            if(!BlueprintCodec.TryParse(share,out slots,out variants))return false;
            var codes = new string[10];
            var paths = new string[10];
            bool suit = slots[0] > 0;
            for (int i = 0; i < 10; i++)
            {
                if (slots[i] <= 0 || (suit && (i == 2 || i == 3 || i == 4 || i == 9))) continue;
                if (i == 1 && Flag(codes[0], "coverHead")) continue;
                if (i == 5 && (Flag(codes[0], "coverHead") || Flag(codes[1], "coverHead"))) continue;
                codes[i] = ResolveCode(Parts[i], slots[i], variants == null ? (int?)null : variants[i]);
                paths[i] = await Resource(codes[i]);
            }
            var group = new DrawingGroup();
            var bounds = new Rect(0, 0, 100, 150);
            string model = (codes[0] ?? codes[1] ?? codes[2] ?? "").StartsWith("m_") ? "m" : "f";
            using (var context = group.Open())
            {
                foreach (var spec in Layers)
                {
                    if (spec == "base")
                    {
                        var head = Base("model_" + model + "head.png");
                        if (head == null) return false;
                        if (!suit && (slots[2] == 0 || Flag(codes[2], "displaytemplate")))
                            context.DrawImage(Base("model_" + model + "body.png"), bounds);
                        if (!suit && (slots[3] == 0 || Flag(codes[3], "displaytemplate")))
                            context.DrawImage(Base("model_" + model + "leg.png"), bounds);
                        context.DrawImage(head, bounds);
                        context.DrawImage(Base("face_default_" + model + ".png"), bounds);
                        continue;
                    }
                    var split = spec.Split(':');
                    int index = Array.IndexOf(Parts, split[0]);
                    string code = codes[index];
                    if (code == null) continue;
                    string layer = split[1];
                    var bitmap = Layer(paths[index], code, layer);
                    if (bitmap == null)
                    {
                        if (layer == "head_back" || layer == "wing_mask") continue;
                        return false; // Do not cache a half-dressed model as a complete preview.
                    }
                    context.DrawImage(bitmap, bounds);
                }
            }
            group.Freeze();

            var visual=new DrawingVisual();using(var context=visual.RenderOpen())context.DrawDrawing(group);
            var output=new RenderTargetBitmap(100,150,96,96,PixelFormats.Pbgra32);output.Render(visual);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(output));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {using(var file=File.Create(tmp))encoder.Save(file);if(File.Exists(target))File.Delete(target);File.Move(tmp,target);}finally{if(File.Exists(tmp))File.Delete(tmp);}
            return true;
        }
    }
}
