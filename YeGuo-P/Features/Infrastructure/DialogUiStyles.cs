using System.Linq;
using Avalonia.Automation;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace YeGuo.UI.Prototype;

// Modal windows are not children of MainWindow and do not inherit its Window.Styles.
// Keep modal controls readable and consistent with the main UI's 8px spacing system.
internal static class DialogUiStyles
{
    public static void Apply(Window window, bool compactButtons = false)
    {
        window.FontFamily = new FontFamily("Microsoft YaHei UI");

        var buttons = new Style(x => x.OfType<Button>());
        buttons.Setters.Add(new Setter(Button.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        buttons.Setters.Add(new Setter(Button.FontSizeProperty, 13d));
        buttons.Setters.Add(new Setter(Button.PaddingProperty, new Thickness(16, 0)));
        buttons.Setters.Add(new Setter(Button.MinHeightProperty, 32d));
        if (!compactButtons) buttons.Setters.Add(new Setter(Button.MinWidthProperty, 72d));
        buttons.Setters.Add(new Setter(Button.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        buttons.Setters.Add(new Setter(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        buttons.Setters.Add(new Setter(Button.CornerRadiusProperty, new CornerRadius(8)));
        window.Styles.Add(buttons);

        var inputs = new Style(x => x.OfType<TextBox>());
        inputs.Setters.Add(new Setter(TextBox.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        inputs.Setters.Add(new Setter(TextBox.FontSizeProperty, 13d));
        inputs.Setters.Add(new Setter(TextBox.PaddingProperty, new Thickness(12, 6)));
        inputs.Setters.Add(new Setter(TextBox.SelectionBrushProperty, new SolidColorBrush(Color.Parse("#B7D0FF"))));
        inputs.Setters.Add(new Setter(TextBox.SelectionForegroundBrushProperty, new SolidColorBrush(Color.Parse("#182B49"))));
        window.Styles.Add(inputs);

        var combos = new Style(x => x.OfType<ComboBox>());
        combos.Setters.Add(new Setter(ComboBox.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        combos.Setters.Add(new Setter(ComboBox.FontSizeProperty, 13d));
        combos.Setters.Add(new Setter(ComboBox.MinHeightProperty, 32d));
        combos.Setters.Add(new Setter(ComboBox.PaddingProperty, new Thickness(12, 0)));
        window.Styles.Add(combos);

        var numbers = new Style(x => x.OfType<NumericUpDown>());
        numbers.Setters.Add(new Setter(NumericUpDown.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        numbers.Setters.Add(new Setter(NumericUpDown.FontSizeProperty, 13d));
        numbers.Setters.Add(new Setter(NumericUpDown.MinHeightProperty, 32d));
        window.Styles.Add(numbers);

        // Explicit tracking prevents CJK glyphs from appearing cramped in compact Suki buttons.
        window.Opened += (_, _) =>
        {
            foreach (var button in window.GetVisualDescendants().OfType<Button>())
            {
                if (button.Content is not string label) continue;
                AutomationProperties.SetName(button, label);
                button.Content = new TextBlock
                {
                    Text = label,
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 13,
                    LetterSpacing = 1.2,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
        };
    }
}
