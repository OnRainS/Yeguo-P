using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private readonly Flyout _genderFilterMenu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
    private readonly Flyout _sortFilterMenu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    private void InitializeFilterMenus()
    {
        GenderFilterButton.Flyout = _genderFilterMenu;
        SortOrderButton.Flyout = _sortFilterMenu;
    }

    private void GenderFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        _genderFilterMenu.Content = BuildFilterChoices(
            new[] { "全部", "女装", "男装", "通用" },
            (int)_sexFilter, 112, index =>
            {
                _sexFilter = (CatalogSexFilter)index;
                GenderFilterDisplay.Text = new[] { "全部", "女装", "男装", "通用" }[index];
                _page = 0;
                Render();
                _genderFilterMenu.Hide();
            });
    }

    private void SortOrderButton_Click(object? sender, RoutedEventArgs e)
    {
        _sortFilterMenu.Content = BuildFilterChoices(
            new[] { "ID 从小到大", "ID 从大到小", "名称 A-Z", "名称 Z-A" },
            (int)_sortOrder, 160, index =>
            {
                _sortOrder = (CatalogSortOrder)index;
                SortOrderDisplay.Text = new[] { "ID 从小到大", "ID 从大到小", "名称 A-Z", "名称 Z-A" }[index];
                _page = 0;
                Render();
                _sortFilterMenu.Hide();
            });
    }

    private Control BuildFilterChoices(string[] labels, int current, double width, Action<int> onChoice)
    {
        var choices = new StackPanel { Spacing = 4, Width = width };
        for (int i = 0; i < labels.Length; i++)
        {
            int selected = i;
            var button = new Button
            {
                Content = labels[i],
                Height = 32,
                Width = width,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = Brush(current == i ? "#E9EDF3" : "#FFFFFF"),
                BorderThickness = new Thickness(0),
                FontSize = 12
            };
            button.Click += (_, _) => onChoice(selected);
            choices.Children.Add(button);
        }
        return new Border
        {
            Child = choices,
            Padding = new Thickness(4),
            Background = Brush("#FFFFFF"),
            BorderBrush = Brush("#E1E5EC"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12)
        };
    }
}
