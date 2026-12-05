using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private void CategoryStrip_SizeChanged(object? sender, SizeChangedEventArgs e) => Dispatcher.UIThread.Post(UpdateCategoryScrollNav, DispatcherPriority.Loaded);
    private void CategoryStrip_ScrollChanged(object? sender, ScrollChangedEventArgs e) => UpdateCategoryScrollNav();

    private void UpdateCategoryScrollNav()
    {
        if (CategoryStrip == null || CategoriesRow == null || CategoryScrollNav == null || CategoryScrollLeft == null || CategoryScrollRight == null) return;
        // Compare the content extent against the full strip, not the reduced viewport:
        // otherwise the arrow controls would keep themselves visible after enlarging.
        bool overflow = CategoriesRow.Extent.Width > CategoryStrip.Bounds.Width + 0.5;
        CategoryScrollNav.IsVisible = overflow;
        double maximum = Math.Max(0, CategoriesRow.Extent.Width - CategoriesRow.Viewport.Width);
        CategoryScrollLeft.IsEnabled = CategoriesRow.Offset.X > 0.5;
        CategoryScrollRight.IsEnabled = CategoriesRow.Offset.X < maximum - 0.5;
        if (CategoryScrollLeftFade != null) CategoryScrollLeftFade.IsVisible = overflow && CategoryScrollLeft.IsEnabled;
        if (CategoryScrollRightFade != null) CategoryScrollRightFade.IsVisible = overflow && CategoryScrollRight.IsEnabled;
    }

    private void CategoryScrollLeft_Click(object? sender, RoutedEventArgs e) => ScrollCategories(-1);
    private void CategoryScrollRight_Click(object? sender, RoutedEventArgs e) => ScrollCategories(1);
    private void ScrollCategories(int direction)
    {
        double maximum = Math.Max(0, CategoriesRow.Extent.Width - CategoriesRow.Viewport.Width);
        double step = Math.Max(80, CategoriesRow.Viewport.Width - 80);
        CategoriesRow.Offset = new Vector(Math.Clamp(CategoriesRow.Offset.X + direction * step, 0, maximum), 0);
        UpdateCategoryScrollNav();
    }
}
