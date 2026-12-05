using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

internal sealed class StudioCurveEditor : Control
{
    private readonly List<Point> _points = new()
    {
        new Point(0, 0),
        new Point(255, 255)
    };
    private int _dragIndex = -1;
    private bool _pointerCaptured;

    public event EventHandler? CurveChanged;

    public IReadOnlyList<Point> Points => _points;

    public StudioCurveEditor()
    {
        MinWidth = 280;
        MinHeight = 280;
        Width = 320;
        Height = 320;
        Cursor = new Cursor(StandardCursorType.Cross);
        ClipToBounds = true;
    }

    public void SetPoints(IEnumerable<Point> points)
    {
        var normalized = points
            .Select(p => new Point(Math.Clamp(p.X, 0, 255), Math.Clamp(p.Y, 0, 255)))
            .OrderBy(p => p.X)
            .ToList();

        if (normalized.Count < 2)
            normalized = new List<Point> { new(0, 0), new(255, 255) };

        if (normalized[0].X > 0)
            normalized.Insert(0, new Point(0, normalized[0].Y));
        if (normalized[^1].X < 255)
            normalized.Add(new Point(255, normalized[^1].Y));

        normalized[0] = new Point(0, normalized[0].Y);
        normalized[^1] = new Point(255, normalized[^1].Y);

        _points.Clear();
        _points.AddRange(normalized);
        _dragIndex = -1;
        InvalidateVisual();
        CurveChanged?.Invoke(this, EventArgs.Empty);
    }

    public string ToPointString()
        => string.Join(";", _points.Select(p =>
            $"{Math.Clamp((int)Math.Round(p.X), 0, 255)},{Math.Clamp((int)Math.Round(p.Y), 0, 255)}"));

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var rect = new Rect(Bounds.Size);
        var background = new SolidColorBrush(Color.Parse("#FFFFFF"));
        var border = new Pen(new SolidColorBrush(Color.Parse("#D9DEE7")), 1);
        context.DrawRectangle(background, border, rect);

        var plot = PlotRect();
        var gridPen = new Pen(new SolidColorBrush(Color.Parse("#E8EBF0")), 1);
        var axisPen = new Pen(new SolidColorBrush(Color.Parse("#B8C0CC")), 1);
        for (int i = 1; i < 4; i++)
        {
            double x = plot.Left + plot.Width * i / 4.0;
            double y = plot.Top + plot.Height * i / 4.0;
            context.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            context.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }

        context.DrawLine(axisPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));
        context.DrawLine(axisPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));

        var referencePen = new Pen(new SolidColorBrush(Color.Parse("#C7CDD6")), 1, dashStyle: new DashStyle(new[] { 4d, 4d }, 0));
        context.DrawLine(referencePen, DataToView(new Point(0, 0), plot), DataToView(new Point(255, 255), plot));

        var curvePen = new Pen(new SolidColorBrush(Color.Parse("#252A34")), 2);
        for (int i = 1; i < _points.Count; i++)
            context.DrawLine(curvePen, DataToView(_points[i - 1], plot), DataToView(_points[i], plot));

        var pointBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
        var pointPen = new Pen(new SolidColorBrush(Color.Parse("#252A34")), 2);
        for (int i = 0; i < _points.Count; i++)
        {
            Point view = DataToView(_points[i], plot);
            context.DrawEllipse(pointBrush, pointPen, view, i == _dragIndex ? 6 : 5, i == _dragIndex ? 6 : 5);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        Point view = e.GetPosition(this);
        var plot = PlotRect();
        if (!plot.Contains(view))
            return;

        var props = e.GetCurrentPoint(this).Properties;
        if (props.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            int remove = FindNearestPoint(view, plot, 12);
            if (remove > 0 && remove < _points.Count - 1)
            {
                _points.RemoveAt(remove);
                InvalidateVisual();
                CurveChanged?.Invoke(this, EventArgs.Empty);
            }
            e.Handled = true;
            return;
        }

        if (props.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        int nearest = FindNearestPoint(view, plot, 12);
        if (nearest < 0)
        {
            Point data = ViewToData(view, plot);
            int insert = _points.FindIndex(p => p.X > data.X);
            if (insert < 0) insert = _points.Count - 1;
            _points.Insert(insert, data);
            nearest = insert;
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }

        _dragIndex = nearest;
        e.Pointer.Capture(this);
        _pointerCaptured = true;
        MovePoint(_dragIndex, ViewToData(view, plot));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pointerCaptured || _dragIndex < 0)
            return;

        MovePoint(_dragIndex, ViewToData(e.GetPosition(this), PlotRect()));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pointerCaptured)
            return;

        _pointerCaptured = false;
        e.Pointer.Capture(null);
        _dragIndex = -1;
        InvalidateVisual();
        e.Handled = true;
    }

    private void MovePoint(int index, Point data)
    {
        double minX = index == 0 ? 0 : _points[index - 1].X + 1;
        double maxX = index == _points.Count - 1 ? 255 : _points[index + 1].X - 1;
        double x = index == 0 ? 0 : index == _points.Count - 1 ? 255 : Math.Clamp(data.X, minX, maxX);
        double y = Math.Clamp(data.Y, 0, 255);
        _points[index] = new Point(x, y);
        InvalidateVisual();
        CurveChanged?.Invoke(this, EventArgs.Empty);
    }

    private int FindNearestPoint(Point view, Rect plot, double radius)
    {
        int result = -1;
        double best = radius * radius;
        for (int i = 0; i < _points.Count; i++)
        {
            Point p = DataToView(_points[i], plot);
            double dx = p.X - view.X;
            double dy = p.Y - view.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= best)
            {
                best = distance;
                result = i;
            }
        }
        return result;
    }

    private Rect PlotRect()
    {
        const double padding = 14;
        double width = Math.Max(1, Bounds.Width - padding * 2);
        double height = Math.Max(1, Bounds.Height - padding * 2);
        return new Rect(padding, padding, width, height);
    }

    private static Point DataToView(Point data, Rect plot)
        => new(plot.Left + (data.X / 255.0) * plot.Width,
               plot.Bottom - (data.Y / 255.0) * plot.Height);

    private static Point ViewToData(Point view, Rect plot)
        => new(Math.Clamp((view.X - plot.Left) / plot.Width * 255.0, 0, 255),
               Math.Clamp((plot.Bottom - view.Y) / plot.Height * 255.0, 0, 255));
}
