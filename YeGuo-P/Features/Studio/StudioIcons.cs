using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace YeGuo.UI.Prototype;
internal static class StudioIcons
{
    private static readonly Dictionary<string,Bitmap> Cache = new(StringComparer.Ordinal);
    // Decode LibreSprite's skin atlas once. Loading it separately for every tool icon
    // made first-time workspace creation repeatedly decode the same large PNG/XML.
    private static readonly Lazy<LibreSpriteSkinAtlas> Atlas = new(() =>
        new LibreSpriteSkinAtlas(Path.Combine(AppContext.BaseDirectory,"ThirdParty","LibreSprite","data","skins","default")));
    public static Bitmap GetBitmap(string id)
    {
        if (!Cache.TryGetValue(id,out var bitmap)) {
            using var crop = Atlas.Value.Read(id);
            using var image = SKImage.FromBitmap(crop);
            using var png=image.Encode(SKEncodedImageFormat.Png,100);
            using var stream=new MemoryStream(png.ToArray()); bitmap=new Bitmap(stream); Cache[id]=bitmap;
        }
        return bitmap;
    }
    public static Image Image(string id,int size=24)
    {
        var bitmap = GetBitmap(id);
        int factor=Math.Max(1,size/Math.Max(bitmap.PixelSize.Width,bitmap.PixelSize.Height));
        var control=new Image { Source=bitmap, Width=bitmap.PixelSize.Width*factor, Height=bitmap.PixelSize.Height*factor, Stretch=Stretch.None, UseLayoutRounding=true };
        // Stretch=None keeps native dimensions; use exact integer scaling through Fill.
        control.Stretch=Stretch.Fill;
        RenderOptions.SetBitmapInterpolationMode(control,BitmapInterpolationMode.None);
        return control;
    }
}
