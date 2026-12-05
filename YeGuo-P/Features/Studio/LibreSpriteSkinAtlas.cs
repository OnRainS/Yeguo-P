using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SkiaSharp;

namespace YeGuo.UI.Prototype;
// Read the original skin atlas without redrawing, recoloring or resampling its pixels.
internal sealed class LibreSpriteSkinAtlas : IDisposable
{
    private readonly SKBitmap _sheet;
    private readonly Dictionary<string, SKRectI> _regions = new(StringComparer.Ordinal);
    public LibreSpriteSkinAtlas(string directory)
    {
        _sheet = SKBitmap.Decode(Path.Combine(directory,"sheet.png")) ?? throw new InvalidDataException("原版图标表无法读取。");
        var root = XDocument.Load(Path.Combine(directory,"skin.xml")).Root ?? throw new InvalidDataException("原版图标索引为空。");
        foreach (var category in new[] { "tools", "parts" }) foreach (var node in root.Element(category)?.Elements() ?? Enumerable.Empty<XElement>()) {
            if (!int.TryParse((string?)node.Attribute("w"),out int width) || !int.TryParse((string?)node.Attribute("h"),out int height)) continue;
            int x=(int?)node.Attribute("x") ?? -1, y=(int?)node.Attribute("y") ?? -1;
            string? id=(string?)node.Attribute("id");
            if (id == null || x<0 || y<0 || width<=0 || height<=0 || x+width>_sheet.Width || y+height>_sheet.Height)
                throw new InvalidDataException("原版图标坐标不正确："+id);
            _regions[(category=="tools"?"tool:":"part:")+id]=new SKRectI(x,y,x+width,y+height);
        }
    }
    public SKBitmap Read(string id)
    {
        if (!_regions.TryGetValue(id,out var region)) throw new InvalidDataException("未找到原版图标："+id);
        var result = new SKBitmap(region.Width,region.Height,SKColorType.Bgra8888,SKAlphaType.Unpremul);
        for (int y=0;y<region.Height;y++) for (int x=0;x<region.Width;x++) result.SetPixel(x,y,_sheet.GetPixel(region.Left+x,region.Top+y));
        return result;
    }
    public void Dispose() => _sheet.Dispose();
}
