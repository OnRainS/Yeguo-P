using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private void ApplySidebarIcons(bool compact)
    {
        var buttons = new[] { NavAll, NavFavorites, NavDiy, NavDiyStudio, NavWardrobe, NavRelated };
        string[] names = { "所有服装", "我的收藏", "自制服装", "素材制作", "我的衣柜", "套装搭配" };
        // All six use the same 24-unit outline vocabulary, rather than system font glyphs.
        string[] paths = {
            "M 3,8 L 7,4 L 10,6 L 14,6 L 17,4 L 21,8 L 18,13 L 16,11 L 16,21 L 8,21 L 8,11 L 6,13 Z",
            "M 12,21 C 9,18 3,14 3,9 C 3,4 9,3 12,8 C 15,3 21,4 21,9 C 21,14 15,18 12,21 Z",
            "M 4,20 L 5,15 L 16,4 Q 17,3 18,4 L 20,6 Q 21,7 20,8 L 9,19 Z M 14,6 L 18,10 M 4,20 L 10,20",
            "M 4,4 L 20,4 L 20,17 L 4,17 Z M 8,21 L 16,21 M 12,17 L 12,21 M 8,13 L 11,9 L 14,12 L 16,10",
            "M 4,3 L 20,3 L 20,21 L 4,21 Z M 12,3 L 12,21 M 9,10 L 9,13 M 15,10 L 15,13",
            "M 6,10 L 12,4 L 18,10 L 12,16 Z M 4,13 L 12,21 L 20,13 M 4,7 L 6,5 M 18,5 L 20,7"
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            var icon = new Path {
                Data = Geometry.Parse(paths[i]), Width = 20, Height = 20,
                Stretch = Stretch.Uniform, StrokeThickness = 1.65,
                StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center
            };
            icon.Bind(Path.StrokeProperty, new Binding(nameof(Button.Foreground)) { Source = button });
            var label = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center, IsVisible = !compact };
            label.Bind(TextBlock.ForegroundProperty, new Binding(nameof(Button.Foreground)) { Source = button });
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = compact ? 0 : 8, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(icon); content.Children.Add(label);
            button.Content = content;
            button.Padding = compact ? new Thickness(0) : new Thickness(16, 8);
            button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            ToolTip.SetTip(button, names[i]);
            AutomationProperties.SetName(button, names[i]);
        }
    }
}
