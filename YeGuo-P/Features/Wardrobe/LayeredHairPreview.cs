using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private async void PreviewLayeredHair_Click(object? sender, RoutedEventArgs e)
    {
        if (TemplatePart != "hair" || _lastTemplate == null || !File.Exists(_lastTemplate))
        {
            LibreSpriteStatus.Text = "先选择发型并导出 LibreSprite 模板。";
            return;
        }
        string source = _lastTemplate;
        string manifest = Path.ChangeExtension(source, ".yeguo.json");
        if (!File.Exists(manifest))
        {
            LibreSpriteStatus.Text = "缺少图层模板元数据。";
            return;
        }
        if (_studioBridge == null || !_studioSessionProject)
        {
            LibreSpriteStatus.Text = "请先在 YeGuo P 内置绘图工作台中打开当前发型工程。";
            return;
        }
        var window = new Window
        {
            Title = "头发分层叠加预览", Width = 430, Height = 540,
            MinWidth = 320, MinHeight = 420, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        DialogUiStyles.Apply(window);
        var picture = new Image { Width = 250, Height = 375, Stretch = Stretch.Uniform };
        var hint = new TextBlock { Text = "保存 LibreSprite 工程后自动刷新。叠加顺序：后发 → 人物头部 → 前发",
            TextWrapping = TextWrapping.Wrap, Foreground = Brush("#64748B"), FontSize = 12 };
        var status = new TextBlock { Text = "正在生成预览…", Foreground = Brush("#64748B"), FontSize = 12,
            TextWrapping = TextWrapping.Wrap };
        var refresh = new Button { Content = "立即刷新", HorizontalAlignment = HorizontalAlignment.Center };
        window.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { hint, picture, status, refresh }
        };
        string output = Path.Combine(ManagedCache.TemporaryDirectory, "yeguo-hair-preview-" + Guid.NewGuid().ToString("N") + ".png");
        DateTime lastWrite = DateTime.MinValue;
        bool busy = false;
        async Task Update(bool force = false)
        {
            if (busy || !File.Exists(source) || !window.IsVisible) return;
            var stamp = File.GetLastWriteTimeUtc(source);
            if (!force && stamp <= lastWrite) return;
            busy = true;
            try
            {
                string snapshotDirectory = await CaptureStudioSnapshotDirectoryAsync(saveDocument: false);
                var rendered = await Task.Run(() =>
                {
                    PicaLayerExporter.Export(manifest, output, snapshotDirectory);
                    string sex = Path.GetFileName(source).Contains("_hair_m_", StringComparison.OrdinalIgnoreCase) ? "m" : "f";
                    return ComposeHairPreview(output, sex);
                });
                var old = picture.Source as Bitmap;
                picture.Source = rendered;
                old?.Dispose();
                lastWrite = stamp;
                status.Text = "预览已更新 · 保存工程后自动同步";
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[YeGuo 发型预览异常] " + ex.Message); status.Text = "预览失败，无法生成当前发型预览，请检查图层和模板后重试。"; }
            finally { busy = false; }
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        timer.Tick += async (_, _) => await Update();
        refresh.Click += async (_, _) => await Update(true);
        window.Opened += async (_, _) => { timer.Start(); await Update(true); };
        window.Closed += (_, _) =>
        {
            timer.Stop();
            var current = picture.Source as Bitmap;
            picture.Source = null;
            current?.Dispose();
            try { if (File.Exists(output)) File.Delete(output); } catch (IOException) { }
        };
        await window.ShowDialog(this);
    }

    private static Bitmap ComposeHairPreview(string atlasPath, string sex)
    {
        using var atlas = SKBitmap.Decode(atlasPath)
            ?? throw new InvalidDataException("无法读取发型图集。");
        using var composite = new SKBitmap(100, 150, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(composite);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = false };
        // Exactly the same back -> head -> face -> front ordering as RenderMainPreview.
        canvas.DrawBitmap(atlas, new SKRect(600, 150, 700, 300), new SKRect(0, 0, 100, 150), paint);
        string basePath = ResourceLocator.AssetPath("ActorBase", "model_" + sex + "head.png");
        if (File.Exists(basePath))
        {
            using var head = SKBitmap.Decode(basePath);
            if (head != null) canvas.DrawBitmap(head, 0, 0, paint);
        }
        string facePath = ResourceLocator.AssetPath("FaceLooks", "001_" + sex + ".png");
        if (!File.Exists(facePath)) facePath = ResourceLocator.AssetPath("ActorBase", "face_default_" + sex + ".png");
        if (File.Exists(facePath))
        {
            using var face = SKBitmap.Decode(facePath);
            if (face != null) canvas.DrawBitmap(face, 0, 0, paint);
        }
        canvas.DrawBitmap(atlas, new SKRect(600, 0, 700, 150), new SKRect(0, 0, 100, 150), paint);
        canvas.Flush();
        using var image = SKImage.FromBitmap(composite);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new Bitmap(new MemoryStream(png.ToArray()));
    }
}
