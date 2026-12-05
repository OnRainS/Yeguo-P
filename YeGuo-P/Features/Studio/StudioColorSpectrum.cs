using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;
// A compact HSV picker: hue is separate from saturation/value, matching drawing workflows.
public sealed class StudioColorSpectrum : Control
{
    public enum SelectorMode { Spectrum, TintShadeTone, RgbWheel, RybWheel }

    private SelectorMode _selectorMode = SelectorMode.Spectrum;
    private double _hue, _saturation = .5, _value = 1;
    private bool _dragging, _hueDrag, _toneDrag;
    private double _toneDragStartHue;
    private bool _rybHueWheel;
    public enum HarmonyMode { None, Complementary, Monochromatic, Analogous, Split, Triadic, Tetradic, Square }
    private HarmonyMode _harmonyMode = HarmonyMode.None;
    private bool _discreteWheel;
    public HarmonyMode SelectedHarmony
    {
        get => _harmonyMode;
        set { if (_harmonyMode != value) { _harmonyMode = value; InvalidateVisual(); } }
    }
    public bool DiscreteWheel
    {
        get => _discreteWheel;
        set { if (_discreteWheel != value) { _discreteWheel = value; InvalidateVisual(); } }
    }
    private static readonly (int[] Hue, int[] Sat)[] HarmonyDefinitions =
    {
        (new[] { 0 }, new[] { 100 }),
        (new[] { 0, 180 }, new[] { 100, 100 }),
        (new[] { 0, 0 }, new[] { 100, 50 }),
        (new[] { 0, 30, 330 }, new[] { 100, 100, 100 }),
        (new[] { 0, 150, 210 }, new[] { 100, 100, 100 }),
        (new[] { 0, 120, 240 }, new[] { 100, 100, 100 }),
        (new[] { 0, 120, 180, 300 }, new[] { 100, 100, 100, 100 }),
        (new[] { 0, 90, 180, 270 }, new[] { 100, 100, 100, 100 })
    };
    // RYB affects the hue strip layout, never the underlying RGB pixel colors.
    public bool UseRybHueWheel
    {
        get => _rybHueWheel;
        set { if (_rybHueWheel != value) { _rybHueWheel = value; InvalidateVisual(); } }
    }
    public SelectorMode SelectedSelectorMode
    {
        get => _selectorMode;
        set
        {
            if (_selectorMode == value) return;
            _selectorMode = value;
            _rybHueWheel = value == SelectorMode.RybWheel;
            InvalidateVisual();
        }
    }
    public enum ToneRamp { Tint, Shade, Tone }
    private ToneRamp _toneRamp = ToneRamp.Tint;
    public ToneRamp SelectedToneRamp
    {
        get => _toneRamp;
        set { if (_toneRamp != value) { _toneRamp = value; InvalidateVisual(); } }
    }
    public event Action<Color>? ColorPicked;
    public Color SelectedColor
    {
        get => FromHsv(_hue, _saturation, _value);
        set {
            if (_dragging) return;
            ApplyColor(value);
            InvalidateVisual();
        }
    }
    private Rect ColorArea => new(0, 0, Bounds.Width, Math.Max(1, Bounds.Height - 56));
    private Rect ToneArea => new(0, Math.Max(0, Bounds.Height - 48), Bounds.Width, 16);
    private Rect HueArea => new(0, Math.Max(0, Bounds.Height - 24), Bounds.Width, 24);
    private bool IsWheelMode => _selectorMode is SelectorMode.RgbWheel or SelectorMode.RybWheel;
    private Rect WheelArea
    {
        get
        {
            double diameter = Math.Max(0, Math.Min(Bounds.Width, Bounds.Height) - 16);
            return new Rect((Bounds.Width - diameter) / 2, (Bounds.Height - diameter) / 2, diameter, diameter);
        }
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (_selectorMode == SelectorMode.Spectrum)
        {
            RenderSpectrum(context);
            return;
        }
        if (IsWheelMode)
        {
            RenderWheel(context);
            return;
        }
        var area = ColorArea;
        var tint = new LinearGradientBrush { StartPoint = new RelativePoint(0,0,RelativeUnit.Relative), EndPoint = new RelativePoint(1,0,RelativeUnit.Relative),
            GradientStops = new GradientStops { new(Colors.White,0), new(FromHsv(_hue,1,1),1) } };
        var shade = new LinearGradientBrush { StartPoint = new RelativePoint(0,0,RelativeUnit.Relative), EndPoint = new RelativePoint(0,1,RelativeUnit.Relative),
            GradientStops = new GradientStops { new(Colors.Transparent,0), new(Colors.Black,1) } };
        context.DrawRectangle(tint, null, area, 8, 8); context.DrawRectangle(shade, new Pen(Brushes.Gray,1), area, 8, 8);
        var toneGradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = new GradientStops { new(ToneEndpoint(0), 0), new(ToneEndpoint(1), 1) }
        };
        context.DrawRectangle(toneGradient, new Pen(Brushes.Gray, 1), ToneArea, 6, 6);
        var hue = new LinearGradientBrush { StartPoint = new RelativePoint(0,0,RelativeUnit.Relative), EndPoint = new RelativePoint(1,0,RelativeUnit.Relative) };
        for (int i=0;i<=24;i++)
        {
            double wheelHue = i * 15.0;
            hue.GradientStops.Add(new GradientStop(FromHsv(WheelToRgbHue(wheelHue),1,1),i/24.0));
        }
        context.DrawRectangle(hue, new Pen(Brushes.Gray,1), HueArea,8,8);
        var marker = new Point(Math.Clamp(_saturation*area.Width,5,Math.Max(5,area.Width-5)),Math.Clamp((1-_value)*area.Height,5,Math.Max(5,area.Height-5)));
        context.DrawEllipse(null,new Pen(Brushes.Black,3),marker,5,5); context.DrawEllipse(null,new Pen(Brushes.White,1.5),marker,5,5);
        double x = Math.Clamp(RgbToWheelHue(_hue)/360*HueArea.Width,3,Math.Max(3,HueArea.Width-3));
        context.DrawRectangle(null,new Pen(Brushes.Black,3),new Rect(x-2,HueArea.Y+2,4,20));
        context.DrawRectangle(null,new Pen(Brushes.White,1.5),new Rect(x-2,HueArea.Y+2,4,20));
    }
    private void RenderSpectrum(DrawingContext context)
    {
        var area = new Rect(2, 2, Math.Max(1, Bounds.Width - 4), Math.Max(1, Bounds.Height - 4));
        var hue = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(FromHsv(0, 1, 1), 0),
                new(FromHsv(60, 1, 1), 1.0 / 6),
                new(FromHsv(120, 1, 1), 2.0 / 6),
                new(FromHsv(180, 1, 1), 3.0 / 6),
                new(FromHsv(240, 1, 1), 4.0 / 6),
                new(FromHsv(300, 1, 1), 5.0 / 6),
                new(FromHsv(360, 1, 1), 1)
            }
        };
        context.DrawRectangle(hue, new Pen(Brushes.Gray, 1), area, 8, 8);

        var light = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Colors.White, 0),
                new(Color.FromArgb(0, 255, 255, 255), .5),
                new(Color.FromArgb(0, 255, 255, 255), 1)
            }
        };
        context.DrawRectangle(light, null, area, 8, 8);

        var dark = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Colors.Transparent, 0),
                new(Colors.Transparent, .5),
                new(Colors.Black, 1)
            }
        };
        context.DrawRectangle(dark, null, area, 8, 8);

        double saturation = Math.Clamp(_saturation, 0, 1);
        double value = Math.Clamp(_value, 0, 1);
        double lightness = (2 - saturation) * value / 2;
        var marker = new Point(
            Math.Clamp(area.X + Math.Clamp(_hue / 360.0, 0, 1) * area.Width, 7, Math.Max(7, Bounds.Width - 7)),
            Math.Clamp(area.Y + (1 - lightness) * area.Height, 7, Math.Max(7, Bounds.Height - 7)));
        context.DrawEllipse(null, new Pen(Brushes.Black, 3), marker, 5, 5);
        context.DrawEllipse(null, new Pen(Brushes.White, 1.5), marker, 5, 5);
    }

    private void RenderWheel(DrawingContext context)
    {
        Rect wheel = WheelArea;
        double radius = wheel.Width / 2;
        if (radius < 4) return;
        Point center = wheel.Center;
        const int segments = 180;

        Point Polar(double degrees, double r)
        {
            double radians = degrees * Math.PI / 180.0;
            return new Point(center.X + Math.Cos(radians) * r, center.Y - Math.Sin(radians) * r);
        }

        for (int i = 0; i < segments; i++)
        {
            double start = i * 360.0 / segments;
            double end = (i + 1) * 360.0 / segments;
            double hue = (start + end) / 2 + 30;
            hue = (hue % 360 + 360) % 360;
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(center, true);
                path.LineTo(Polar(start, radius));
                path.LineTo(Polar(start + (end - start) / 3, radius));
                path.LineTo(Polar(start + 2 * (end - start) / 3, radius));
                path.LineTo(Polar(end, radius));
                path.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(FromHsv(WheelToRgbHue(hue), 1, 1)), null, geometry);
        }

        var saturation = new RadialGradientBrush
        {
            GradientOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative),
            Center = new RelativePoint(.5, .5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(1, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Colors.White, 0),
                new(Color.FromArgb(0, 255, 255, 255), 1)
            }
        };
        context.DrawEllipse(saturation, null, wheel);
        context.DrawEllipse(null, new Pen(Brushes.Gray, 1), wheel);

        double wheelHue = RgbToWheelHue(_hue);
        double angle = (wheelHue - 30) * Math.PI / 180.0;
        double distance = radius * Math.Clamp(_saturation, 0, 1);
        var marker = new Point(center.X + Math.Cos(angle) * distance, center.Y - Math.Sin(angle) * distance);
        context.DrawEllipse(null, new Pen(Brushes.Black, 3), marker, 5, 5);
        context.DrawEllipse(null, new Pen(Brushes.White, 1.5), marker, 5, 5);

        var harmony = HarmonyDefinitions[(int)_harmonyMode];
        int count = harmony.Hue.Length;
        double box = Math.Clamp(Math.Min(Bounds.Width / 10, Bounds.Height / 10), 7, 13);
        for (int i = 0; i < count; i++)
        {
            Color swatch = GetHarmonyColor(i);
            double hue = RgbToWheelHue(_hue) + harmony.Hue[i];
            double sat = Math.Clamp(_saturation * harmony.Sat[i] / 100.0, 0, 1);
            double a = (hue - 30) * Math.PI / 180.0;
            Point harmonyPoint = new(center.X + Math.Cos(a) * radius * sat,
                                     center.Y - Math.Sin(a) * radius * sat);
            context.DrawEllipse(null, new Pen(Brushes.Black, 2), harmonyPoint, 5, 5);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(swatch), 2), harmonyPoint, 3.5, 3.5);
            var swatchRect = new Rect(Bounds.Width - (count - i) * box, Bounds.Height - box, box, box);
            context.DrawRectangle(new SolidColorBrush(swatch), new Pen(Brushes.Black, .7), swatchRect);
        }
    }

    private Color GetHarmonyColor(int index)
    {
        var definition = HarmonyDefinitions[(int)_harmonyMode];
        index = Math.Clamp(index, 0, definition.Hue.Length - 1);
        double baseHue = RgbToWheelHue(_hue);
        double hue = (baseHue + definition.Hue[index]) % 360;
        double saturation = Math.Clamp(_saturation * definition.Sat[index] / 100.0, 0, 1);
        return FromHsv(WheelToRgbHue(hue), saturation, _value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus(); _dragging=true;
        double y = e.GetPosition(this).Y;
        _hueDrag = _selectorMode == SelectorMode.TintShadeTone && y >= HueArea.Y;
        _toneDrag = _selectorMode == SelectorMode.TintShadeTone && !_hueDrag && y >= ToneArea.Y && y <= ToneArea.Bottom;
        if (_toneDrag) _toneDragStartHue = _hue;
        e.Pointer.Capture(this); Update(e.GetPosition(this)); e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_dragging) Update(e.GetPosition(this)); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e); if (!_dragging) return;
        Update(e.GetPosition(this)); _dragging=false; e.Pointer.Capture(null); ColorPicked?.Invoke(SelectedColor); e.Handled=true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _dragging=false; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .1 : .01;
        switch(e.Key) { case Key.Left: _saturation-=step; break; case Key.Right: _saturation+=step; break; case Key.Up: _value+=step; break; case Key.Down: _value-=step; break; default: return; }
        _saturation=Math.Clamp(_saturation,0,1); _value=Math.Clamp(_value,0,1); InvalidateVisual(); ColorPicked?.Invoke(SelectedColor); e.Handled=true;
    }
    private void Update(Point point)
    {
        if (_selectorMode == SelectorMode.Spectrum)
        {
            double x = Math.Clamp(point.X / Math.Max(1, Bounds.Width), 0, 1);
            double y = Math.Clamp(point.Y / Math.Max(1, Bounds.Height), 0, 1);
            _hue = x * 360;
            if (y <= .5)
            {
                _saturation = y * 2;
                _value = 1;
            }
            else
            {
                _saturation = 1;
                _value = 1 - (y - .5) * 2;
            }
        }
        else if (IsWheelMode)
        {
            Rect wheel = WheelArea;
            double radius = wheel.Width / 2;
            double dx = point.X - wheel.Center.X;
            double dy = wheel.Center.Y - point.Y;
            var harmony = HarmonyDefinitions[(int)_harmonyMode];
            double box = Math.Clamp(Math.Min(Bounds.Width / 10, Bounds.Height / 10), 7, 13);
            int harmonyCount = harmony.Hue.Length;
            for (int i = 0; i < harmonyCount; i++)
            {
                var swatchRect = new Rect(Bounds.Width - (harmonyCount - i) * box, Bounds.Height - box, box, box);
                if (swatchRect.Contains(point))
                {
                    ApplyColor(GetHarmonyColor(i));
                    ColorPicked?.Invoke(SelectedColor);
                    return;
                }
            }
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (radius > 0 && distance <= radius + 2)
            {
                double visualHue = (Math.Atan2(dy, dx) * 180 / Math.PI + 30 + 360) % 360;
                if (_discreteWheel) visualHue = (Math.Floor((visualHue + 15) / 30.0) * 30) % 360;
                _hue = WheelToRgbHue(visualHue);
                double saturation = Math.Clamp(distance / radius, 0, 1);
                _saturation = _discreteWheel ? Math.Clamp(Math.Floor(saturation * 6) / 6.0, 0, 1) : saturation;
                _value = 1;
                ColorPicked?.Invoke(SelectedColor);
            }
        }
        else if (_toneDrag)
        {
            ApplyColor(ToneEndpoint(Math.Clamp(point.X / Math.Max(1, ToneArea.Width), 0, 1), _toneDragStartHue));
        }
        else if (_hueDrag) _hue=WheelToRgbHue(Math.Clamp(point.X/Math.Max(1,Bounds.Width),0,1)*359.999);
        else { _saturation=Math.Clamp(point.X/Math.Max(1,ColorArea.Width),0,1); _value=1-Math.Clamp(point.Y/ColorArea.Height,0,1); }
        InvalidateVisual();
    }
    private Color ToneEndpoint(double amount, double? baseHue = null)
    {
        Color pure = FromHsv(baseHue ?? _hue, 1, 1);
        Color target = _toneRamp switch
        {
            ToneRamp.Tint => Colors.White,
            ToneRamp.Shade => Colors.Black,
            _ => Color.FromRgb(128, 128, 128)
        };
        static byte Blend(byte first, byte second, double t) =>
            (byte)Math.Clamp((int)Math.Round(first + (second - first) * t), 0, 255);
        return Color.FromRgb(Blend(pure.R, target.R, amount),
                             Blend(pure.G, target.G, amount),
                             Blend(pure.B, target.B, amount));
    }

    private void ApplyColor(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        _value = max;
        _saturation = max <= 0 ? 0 : delta / max;
        if (delta > 0)
            _hue = max == r ? 60 * (((g-b) / delta + 6) % 6) :
                   max == g ? 60 * ((b-r) / delta + 2) : 60 * ((r-g) / delta + 4);
    }

    private static readonly double[] RybHueAnchors = { 0, 60, 122, 165, 218, 275, 330, 360 };
    private static readonly double[] RgbHueAnchors = { 0, 35, 60, 120, 180, 240, 300, 360 };

    private double WheelToRgbHue(double visualHue)
    {
        return _rybHueWheel
            ? MapHue(visualHue, RybHueAnchors, RgbHueAnchors)
            : ((visualHue % 360) + 360) % 360;
    }

    private double RgbToWheelHue(double rgbHue)
    {
        return _rybHueWheel
            ? MapHue(rgbHue, RgbHueAnchors, RybHueAnchors)
            : ((rgbHue % 360) + 360) % 360;
    }

    private static double MapHue(double hue, double[] source, double[] target)
    {
        hue = ((hue % 360) + 360) % 360;
        for (int segment = 0; segment < source.Length - 1; segment++)
        {
            if (hue <= source[segment + 1])
            {
                double span = source[segment + 1] - source[segment];
                double fraction = span <= 0 ? 0 : (hue - source[segment]) / span;
                return target[segment] + (target[segment + 1] - target[segment]) * fraction;
            }
        }
        return 0;
    }

    private static Color FromHsv(double hue,double saturation,double value)
    {
        double h=((hue%360)+360)%360/60, c=value*saturation, x=c*(1-Math.Abs(h%2-1)), m=value-c;
        (double r,double g,double b)=h switch { <1=>(c,x,0d), <2=>(x,c,0d), <3=>(0d,c,x), <4=>(0d,x,c), <5=>(x,0d,c), _=>(c,0d,x) };
        return Color.FromRgb((byte)Math.Round((r+m)*255),(byte)Math.Round((g+m)*255),(byte)Math.Round((b+m)*255));
    }
}
