using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Interactivity;

namespace YeGuo.UI.Prototype;

public sealed class PreviewCheckerboard : Control
{
    private static readonly IBrush Light = new SolidColorBrush(Color.Parse("#F2F3F5"));
    private static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#D8DDE4"));
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Light, new Rect(Bounds.Size));
        const int cell = 8;
        for (int y = 0; y < Bounds.Height; y += cell)
            for (int x = ((y / cell) % 2) * cell; x < Bounds.Width; x += 2 * cell)
                context.FillRectangle(Dark, new Rect(x, y, Math.Min(cell, Bounds.Width - x), Math.Min(cell, Bounds.Height - y)));
    }
}

public partial class MainWindow
{
    private int _actorBackgroundMode;
    private void PreviewBackground_Click(object? sender, RoutedEventArgs e)
    {
        _actorBackgroundMode = (_actorBackgroundMode + 1) % 3;
        ActorCheckerboard.IsVisible = _actorBackgroundMode == 1;
        PreviewStageBorder.Background = Brush(_actorBackgroundMode == 2 ? "#363B44" : "#F2F3F5");
        ToolTip.SetTip(PreviewBackgroundButton, "当前背景：" + new[] { "浅灰", "棋盘格", "深色" }[_actorBackgroundMode] + " · 点击切换");
    }
    private void UpdateDirectionSelection()
    {
        MainActorPreviewButton.Background = Brush(_showSmallDirection ? "#FFFFFF" : "#D9E2EE");
        foreach (var b in new[] { DirectionButton1, DirectionButton3, DirectionButton5, DirectionButton7 })
            b.Background = Brush(_showSmallDirection && b.Tag?.ToString() == _previewDirection.ToString() ? "#D9E2EE" : "Transparent");
    }
}
