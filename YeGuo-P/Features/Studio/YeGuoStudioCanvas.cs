using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace YeGuo.UI.Prototype;

/// <summary>
/// YeGuo-owned pixel canvas. This is intentionally independent from the
/// LibreSprite HWND host so the editor can migrate tools one-by-one without
/// rewriting the viewport again.
/// </summary>
internal sealed class YeGuoStudioCanvas : Control
{
    private IImage? _image;
    private int _pixelWidth;
    private int _pixelHeight;
    private double _zoom = 1;
    private Vector _pan;
    private bool _panning;
    private bool _pixelDrawing;
    private bool _lineDrawing;
    private bool _shapeDrawing;
    private bool _layerMoving;
    private PixelPoint _lineStart;
    private PixelPoint _layerMoveStart;
    private PixelPoint _shapeStart;
    private PixelPoint _lastPixel;
    private Point _lastPointer;
    public event Action<int,int,string>? PixelAction;
    public event Action? StrokeStarted;
    public event Action? StrokeEnded;
    public event Action<int,int>? ColorPickRequested;
    public event Action<int,int>? LayerMoveRequested;
    private bool _fitPending = true;
    private string _activeTool = "";

    public YeGuoStudioCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        PointerWheelChanged += OnPointerWheelChanged;
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => _panning = false;
        SizeChanged += (_, _) => { if (_fitPending) Fit(); };
    }

    public double Zoom => _zoom;
    public string ActiveTool => _activeTool;
    public void SetActiveTool(string tool) => _activeTool = tool ?? "";
    public bool HasFrame => _image != null && _pixelWidth > 0 && _pixelHeight > 0;

    public void SetFrame(IImage? image, int pixelWidth, int pixelHeight, bool fitIfFirst = true)
    {
        bool first = !HasFrame;
        _image = image;
        _pixelWidth = Math.Max(0, pixelWidth);
        _pixelHeight = Math.Max(0, pixelHeight);
        if (first && fitIfFirst) _fitPending = true;
        if (_fitPending) Fit();
        InvalidateVisual();
    }

    public void ClearFrame()
    {
        _image = null;
        _pixelWidth = _pixelHeight = 0;
        _zoom = 1;
        _pan = default;
        _fitPending = true;
        InvalidateVisual();
    }

    public void Fit()
    {
        if (!HasFrame || Bounds.Width <= 1 || Bounds.Height <= 1)
        {
            _fitPending = true;
            return;
        }
        const double margin = 32;
        double availableW = Math.Max(1, Bounds.Width - margin);
        double availableH = Math.Max(1, Bounds.Height - margin);
        double fit = Math.Min(availableW / _pixelWidth, availableH / _pixelHeight);
        if (fit >= 1) fit = Math.Max(1, Math.Floor(fit));
        _zoom = Math.Clamp(fit, 0.125, 64);
        _pan = default;
        _fitPending = false;
        InvalidateVisual();
    }

    public void ResetView() => Fit();

    public void SetZoomPercent(double percent)
    {
        if (!HasFrame) return;
        double next = Math.Clamp(percent / 100.0, 0.125, 64);
        _zoom = next;
        _pan = default;
        _fitPending = false;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#252525")), bounds);
        if (!HasFrame || _image == null) return;

        double w = _pixelWidth * _zoom;
        double h = _pixelHeight * _zoom;
        double left = (Bounds.Width - w) / 2 + _pan.X;
        double top = (Bounds.Height - h) / 2 + _pan.Y;
        var target = new Rect(left, top, w, h);

        DrawCheckerboard(context, target);
        context.DrawImage(_image, new Rect(0, 0, _pixelWidth, _pixelHeight), target);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#111111")), 1), target);
    }

    private void DrawCheckerboard(DrawingContext context, Rect target)
    {
        double tile = Math.Max(4, 8 * _zoom);
        var light = new SolidColorBrush(Color.Parse("#B8B8B8"));
        var dark = new SolidColorBrush(Color.Parse("#8E8E8E"));
        int cols = (int)Math.Ceiling(target.Width / tile);
        int rows = (int)Math.Ceiling(target.Height / tile);
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < cols; x++)
        {
            double px = target.X + x * tile;
            double py = target.Y + y * tile;
            double tw = Math.Min(tile, target.Right - px);
            double th = Math.Min(tile, target.Bottom - py);
            if (tw <= 0 || th <= 0) continue;
            context.FillRectangle(((x + y) & 1) == 0 ? light : dark, new Rect(px, py, tw, th));
        }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!HasFrame || e.Delta.Y == 0) return;
        ZoomAt(e.GetPosition(this), e.Delta.Y > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    private void ZoomAt(Point p, double factor)
    {
        if (!HasFrame) return;
        double old = _zoom;
        double next = Math.Clamp(old * factor, 0.125, 64);
        if (Math.Abs(next - old) < 0.0001) return;
        double oldLeft = (Bounds.Width - _pixelWidth * old) / 2 + _pan.X;
        double oldTop = (Bounds.Height - _pixelHeight * old) / 2 + _pan.Y;
        double imageX = (p.X - oldLeft) / old;
        double imageY = (p.Y - oldTop) / old;
        double newLeft = p.X - imageX * next;
        double newTop = p.Y - imageY * next;
        _zoom = next;
        _pan = new Vector(newLeft - (Bounds.Width - _pixelWidth * next) / 2,
                          newTop - (Bounds.Height - _pixelHeight * next) / 2);
        _fitPending = false;
        InvalidateVisual();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        bool left = point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed;
        bool right = point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
        if (_activeTool == "zoom" && (left || right))
        {
            ZoomAt(point.Position, left ? 1.25 : 0.8);
            e.Handled = true;
            return;
        }
        bool leftPan = left && _activeTool == "hand";
        bool auxiliaryPan = point.Properties.PointerUpdateKind is PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.RightButtonPressed;
        if (left && _activeTool == "eyedropper" && TryPointToPixel(point.Position, out var pickPixel))
        {
            ColorPickRequested?.Invoke(pickPixel.X, pickPixel.Y);
            e.Handled = true;
            return;
        }
        if (left && _activeTool == "paint_bucket" && TryPointToPixel(point.Position, out var fillPixel))
        {
            StrokeStarted?.Invoke();
            PixelAction?.Invoke(fillPixel.X, fillPixel.Y, _activeTool);
            StrokeEnded?.Invoke();
            e.Handled = true;
            return;
        }
        if (left && _activeTool == "line" && TryPointToPixel(point.Position, out var linePixel))
        {
            _lineDrawing = true;
            _lineStart = linePixel;
            StrokeStarted?.Invoke();
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (left && _activeTool == "move" && TryPointToPixel(point.Position, out var movePixel))
        {
            _layerMoving = true;
            _layerMoveStart = movePixel;
            StrokeStarted?.Invoke();
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (left && (_activeTool == "rectangle" || _activeTool == "filled_rectangle" ||
                     _activeTool == "ellipse" || _activeTool == "filled_ellipse") &&
            TryPointToPixel(point.Position, out var shapePixel))
        {
            _shapeDrawing = true;
            _shapeStart = shapePixel;
            StrokeStarted?.Invoke();
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (left && (_activeTool == "pencil" || _activeTool == "eraser" || _activeTool == "spray" || _activeTool == "blur" || _activeTool == "jumble") && TryPointToPixel(point.Position, out var pixel))
        {
            _pixelDrawing = true;
            StrokeStarted?.Invoke();
            _lastPixel = pixel;
            PixelAction?.Invoke(pixel.X, pixel.Y, _activeTool);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (!leftPan && !auxiliaryPan) return;
        _panning = true;
        _lastPointer = point.Position;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        Point current = e.GetPosition(this);
        if (_pixelDrawing)
        {
            if (TryPointToPixel(current, out var pixel))
            {
                DrawPixelLine(_lastPixel, pixel);
                _lastPixel = pixel;
            }
            e.Handled = true;
            return;
        }
        if (!_panning) return;
        _pan += current - _lastPointer;
        _lastPointer = current;
        _fitPending = false;
        InvalidateVisual();
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_layerMoving)
        {
            _layerMoving = false;
            if (TryPointToPixel(e.GetPosition(this), out var moveEnd))
                LayerMoveRequested?.Invoke(moveEnd.X - _layerMoveStart.X, moveEnd.Y - _layerMoveStart.Y);
            StrokeEnded?.Invoke();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_shapeDrawing)
        {
            _shapeDrawing = false;
            if (TryPointToPixel(e.GetPosition(this), out var shapeEnd))
            {
                if (_activeTool is "ellipse" or "filled_ellipse")
                    DrawPixelEllipse(_shapeStart, shapeEnd, _activeTool == "filled_ellipse");
                else
                    DrawPixelRectangle(_shapeStart, shapeEnd, _activeTool == "filled_rectangle");
            }
            StrokeEnded?.Invoke();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_lineDrawing)
        {
            _lineDrawing = false;
            if (TryPointToPixel(e.GetPosition(this), out var lineEnd))
                DrawPixelLine(_lineStart, lineEnd);
            StrokeEnded?.Invoke();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_pixelDrawing)
        {
            _pixelDrawing = false;
            StrokeEnded?.Invoke();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (!_panning) return;
        _panning = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private bool TryPointToPixel(Point point, out PixelPoint pixel)
    {
        pixel = default;
        if (!HasFrame || _zoom <= 0) return false;
        double left = (Bounds.Width - _pixelWidth * _zoom) / 2 + _pan.X;
        double top = (Bounds.Height - _pixelHeight * _zoom) / 2 + _pan.Y;
        int x = (int)Math.Floor((point.X - left) / _zoom);
        int y = (int)Math.Floor((point.Y - top) / _zoom);
        if ((uint)x >= (uint)_pixelWidth || (uint)y >= (uint)_pixelHeight) return false;
        pixel = new PixelPoint(x, y);
        return true;
    }

    private void DrawPixelLine(PixelPoint from, PixelPoint to)
    {
        int x0 = from.X, y0 = from.Y, x1 = to.X, y1 = to.Y;
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int error = dx + dy;
        while (true)
        {
            PixelAction?.Invoke(x0, y0, _activeTool);
            if (x0 == x1 && y0 == y1) break;
            int twice = 2 * error;
            if (twice >= dy) { error += dy; x0 += sx; }
            if (twice <= dx) { error += dx; y0 += sy; }
        }
    }

    private void DrawPixelRectangle(PixelPoint from, PixelPoint to, bool filled)
    {
        int left = Math.Min(from.X, to.X), right = Math.Max(from.X, to.X);
        int top = Math.Min(from.Y, to.Y), bottom = Math.Max(from.Y, to.Y);
        if (filled)
        {
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    PixelAction?.Invoke(x, y, _activeTool);
            return;
        }
        for (int x = left; x <= right; x++)
        {
            PixelAction?.Invoke(x, top, _activeTool);
            if (bottom != top) PixelAction?.Invoke(x, bottom, _activeTool);
        }
        for (int y = top + 1; y < bottom; y++)
        {
            PixelAction?.Invoke(left, y, _activeTool);
            if (right != left) PixelAction?.Invoke(right, y, _activeTool);
        }
    }

    private void DrawPixelEllipse(PixelPoint from, PixelPoint to, bool filled)
    {
        int left = Math.Min(from.X, to.X), right = Math.Max(from.X, to.X);
        int top = Math.Min(from.Y, to.Y), bottom = Math.Max(from.Y, to.Y);
        double rx = Math.Max(0.5, (right - left) / 2.0);
        double ry = Math.Max(0.5, (bottom - top) / 2.0);
        double cx = (left + right) / 2.0;
        double cy = (top + bottom) / 2.0;

        if (filled)
        {
            for (int y = top; y <= bottom; y++)
            {
                double ny = (y - cy) / ry;
                double span = rx * Math.Sqrt(Math.Max(0, 1 - ny * ny));
                int x0 = (int)Math.Ceiling(cx - span);
                int x1 = (int)Math.Floor(cx + span);
                for (int x = x0; x <= x1; x++)
                    PixelAction?.Invoke(x, y, _activeTool);
            }
            return;
        }

        var seen = new HashSet<int>();
        int steps = Math.Max(24, (int)Math.Ceiling(Math.PI * (rx + ry) * 2));
        PixelPoint? previous = null;
        for (int i = 0; i <= steps; i++)
        {
            double angle = i * Math.PI * 2 / steps;
            var point = new PixelPoint(
                (int)Math.Round(cx + Math.Cos(angle) * rx),
                (int)Math.Round(cy + Math.Sin(angle) * ry));
            if (previous is { } prev) DrawPixelLineUnique(prev, point, seen);
            previous = point;
        }
    }

    private void DrawPixelLineUnique(PixelPoint from, PixelPoint to, HashSet<int> seen)
    {
        int x0 = from.X, y0 = from.Y, x1 = to.X, y1 = to.Y;
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int error = dx + dy;
        while (true)
        {
            int key = y0 * Math.Max(1, _pixelWidth) + x0;
            if (seen.Add(key)) PixelAction?.Invoke(x0, y0, _activeTool);
            if (x0 == x1 && y0 == y1) break;
            int twice = 2 * error;
            if (twice >= dy) { error += dy; x0 += sx; }
            if (twice <= dx) { error += dx; y0 += sy; }
        }
    }

    private readonly record struct PixelPoint(int X, int Y);
}
