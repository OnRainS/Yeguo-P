using System;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private double _nativePreviewZoom = 1.0;
    private Vector _nativePreviewPan = new(0, 0);
    private Point? _nativePreviewDragPoint;

    private void UpdateNativePreviewTransform()
    {
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(_nativePreviewZoom, _nativePreviewZoom));
        transform.Children.Add(new TranslateTransform(_nativePreviewPan.X, _nativePreviewPan.Y));
        StudioNativePreviewImage.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        StudioNativePreviewImage.RenderTransform = transform;
    }

    private void StudioNativePreview_Wheel(object? sender, PointerWheelEventArgs e)
    {
        double factor = e.Delta.Y > 0 ? 1.25 : 0.8;
        _nativePreviewZoom = Math.Clamp(_nativePreviewZoom * factor, 0.5, 12);
        UpdateNativePreviewTransform();
        e.Handled = true;
    }

    private void StudioNativePreview_Pressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(StudioNativePreviewCanvas);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed)
            return;
        _nativePreviewDragPoint = e.GetPosition(StudioNativePreviewCanvas);
        e.Pointer.Capture(StudioNativePreviewCanvas);
        e.Handled = true;
    }

    private void StudioNativePreview_Moved(object? sender, PointerEventArgs e)
    {
        if (_nativePreviewDragPoint is not Point previous)
            return;
        Point current = e.GetPosition(StudioNativePreviewCanvas);
        _nativePreviewPan += current - previous;
        _nativePreviewDragPoint = current;
        UpdateNativePreviewTransform();
        e.Handled = true;
    }

    private void StudioNativePreview_Released(object? sender, PointerReleasedEventArgs e)
    {
        _nativePreviewDragPoint = null;
        if (ReferenceEquals(e.Pointer.Captured, StudioNativePreviewCanvas))
            e.Pointer.Capture(null);
    }

    private void StudioNativePreview_CaptureLost(object? sender, PointerCaptureLostEventArgs e)
        => _nativePreviewDragPoint = null;

    private void StudioNativePreview_Reset_Click(object? sender, RoutedEventArgs e)
    {
        _nativePreviewZoom = 1.0;
        _nativePreviewPan = new Vector(0, 0);
        UpdateNativePreviewTransform();
    }
}
