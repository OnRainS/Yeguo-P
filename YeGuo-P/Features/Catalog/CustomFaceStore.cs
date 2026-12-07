using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

// Imported artwork belongs to the user, not the packaged official faces.
// Integer IDs remain stable across restart, history and saved wardrobe entries.
internal static class CustomFaceStore
{
    public const int FirstId = 100000;
    public static bool IsCustom(int id) => id >= FirstId;
    internal sealed record Entry(int Id, string Name);
    public static string DirectoryFor(string root, int id) => Path.Combine(root, id.ToString());
    public static string FileFor(string root, int id, string file) => Path.Combine(DirectoryFor(root,id),file);
    public static List<Entry> List(string root)
    {
        if (!Directory.Exists(root)) return new();
        var result = new List<Entry>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (!int.TryParse(Path.GetFileName(dir),out int id) || !IsCustom(id) ||
                !File.Exists(Path.Combine(dir,"name.txt")) || !File.Exists(Path.Combine(dir,"large.png"))) continue;
            try { result.Add(new(id, File.ReadAllText(Path.Combine(dir,"name.txt")))); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return result.OrderBy(x => x.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x=>x.Id).ToList();
    }

    public static Entry Import(string source, string root, string actorBase)
    {
        if (!File.Exists(source) || new FileInfo(source).Length > 16 * 1024 * 1024)
            throw new InvalidDataException("请选择不超过 16 MiB 的 PNG 表情。");
        using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("无法读取 PNG 图片。");
        if (codec.EncodedFormat != SKEncodedImageFormat.Png || (codec.Info.Width,codec.Info.Height) is not ((100,150) or (40,60) or (68,68)))
            throw new InvalidDataException("表情图片应为 100×150、40×60 或 68×68 像素的透明 PNG。");
        using var input = SKBitmap.Decode(codec) ?? throw new InvalidDataException("无法解码 PNG 图片。");
        if (input.AlphaType == SKAlphaType.Opaque || !input.Pixels.Any(pixel => pixel.Alpha < 255))
            throw new InvalidDataException("请使用带透明背景的表情 PNG。");
        string name = Path.GetFileNameWithoutExtension(source).Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "自制表情";
        Directory.CreateDirectory(root);
        int id;
        do { id = Random.Shared.Next(FirstId, int.MaxValue); } while (Directory.Exists(DirectoryFor(root,id)));
        string staging = Path.Combine(root, ".import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            using var large = new SKBitmap(100,150,SKColorType.Bgra8888,SKAlphaType.Premul);
            large.Erase(SKColors.Transparent);
            using (var canvas = new SKCanvas(large))
            {
                if (input.Width == 68) canvas.DrawBitmap(input,16,0);
                else DrawNearest(canvas,input,new SKRect(0,0,100,150));
                canvas.Flush();
            }
            Write(large,Path.Combine(staging,"large.png"));
            using var small = new SKBitmap(40,60,SKColorType.Bgra8888,SKAlphaType.Premul);
            small.Erase(SKColors.Transparent);
            using(var c = new SKCanvas(small)) { DrawNearest(c,large,new SKRect(0,0,40,60)); c.Flush(); }
            Write(small,Path.Combine(staging,"small3.png"));
            using var mirror = new SKBitmap(40,60,SKColorType.Bgra8888,SKAlphaType.Premul);
            mirror.Erase(SKColors.Transparent);
            using(var c = new SKCanvas(mirror)) { c.Translate(40,0); c.Scale(-1,1); c.DrawBitmap(small,0,0); c.Flush(); }
            Write(mirror,Path.Combine(staging,"small5.png"));
            foreach (string sex in new[]{"m","f"})
            {
                using var composite = new SKBitmap(100,150,SKColorType.Bgra8888,SKAlphaType.Premul);
                composite.Erase(SKColors.Transparent);
                using(var c = new SKCanvas(composite))
                {
                    string headPath = Path.Combine(actorBase,"model_"+sex+"head.png");
                    if (File.Exists(headPath))
                    {
                        using var head=SKBitmap.Decode(headPath);
                        if (head != null) c.DrawBitmap(head,0,0);
                    }
                    c.DrawBitmap(large,0,0); c.Flush();
                }
                using var preview = new SKBitmap(68,68,SKColorType.Bgra8888,SKAlphaType.Premul);
                preview.Erase(SKColors.Transparent);
                using(var c = new SKCanvas(preview)) { c.DrawBitmap(composite,new SKRect(16,0,84,68),new SKRect(0,0,68,68)); c.Flush(); }
                Write(preview,Path.Combine(staging,"preview_"+sex+".png"));
                using var icon = new SKBitmap(28,28,SKColorType.Bgra8888,SKAlphaType.Premul);
                icon.Erase(SKColors.Transparent);
                using(var c = new SKCanvas(icon))
                {
#pragma warning disable CS0618
                    using var paint = new SKPaint { IsAntialias=false, FilterQuality=SKFilterQuality.None };
#pragma warning restore CS0618
                    c.DrawBitmap(preview,new SKRect(13,18,55,60),new SKRect(0,0,28,28),paint); c.Flush();
                }
                Write(icon,Path.Combine(staging,"icon_"+sex+".png"));
            }
            File.WriteAllText(Path.Combine(staging,"name.txt"),name);
            Directory.Move(staging,DirectoryFor(root,id));
            return new(id,name);
        }
        finally { if(Directory.Exists(staging)) Directory.Delete(staging,true); }
    }
    private static void DrawNearest(SKCanvas canvas,SKBitmap bitmap,SKRect destination)
    {
#pragma warning disable CS0618
        using var paint = new SKPaint { IsAntialias=false, FilterQuality=SKFilterQuality.None };
#pragma warning restore CS0618
        canvas.DrawBitmap(bitmap,new SKRect(0,0,bitmap.Width,bitmap.Height),destination,paint);
    }
    private static void Write(SKBitmap bitmap,string path)
    {
        using var image=SKImage.FromBitmap(bitmap);
        using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        using var file=File.Create(path); encoded.SaveTo(file);
    }
}
