using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace YeGuo.UI.Prototype;

internal static class ComboBoxAppearance
{
    private static readonly DrawingImage Chevron = new()
    {
        Drawing = new GeometryDrawing
        {
            Geometry = Geometry.Parse("M 2,5 L 6,9 L 10,5"),
            Pen = new Pen(new SolidColorBrush(Color.Parse("#727B8A")), 1.5)
        }
    };

    internal static void Install()
    {
        // Retain the SukiUI template and its selection/keyboard/popup behavior.
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<ComboBox>((combo, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                var toggle = combo.GetVisualDescendants().OfType<ToggleButton>()
                    .FirstOrDefault(x => x.Name == "toggle");
                var arrow = toggle?.GetVisualDescendants().OfType<Image>().FirstOrDefault();
                if (arrow != null)
                    arrow.Source = Chevron;
            }, DispatcherPriority.Loaded), RoutingStrategies.Direct);
    }
}
