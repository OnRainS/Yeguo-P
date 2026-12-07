using System;
using System.IO;
using System.Linq;
using Avalonia.Platform.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private readonly Flyout _faceLibraryFlyout = new() { Placement = PlacementMode.BottomEdgeAlignedRight };
    private bool _showCustomFaces;
    private static string CustomFacesRoot => Path.Combine(ResourcePaths.Root, "CustomFaces");

    private void InitializeFaceLibrary()
    {
        FaceLibraryButton.Flyout = _faceLibraryFlyout;
        UpdateFaceLibraryButton();
    }

    private Bitmap? GetFacePreview(int sex, int face)
    {
        string suffix = sex == 1 ? "m" : "f";
        string path = CustomFaceStore.IsCustom(face)
            ? CustomFaceStore.FileFor(CustomFacesRoot, face, $"preview_{suffix}.png")
            : ResourceLocator.AssetPath("FacePreviews", $"{face:000}_{suffix}.png");
        if (!File.Exists(path)) return null;
        if (!_facePreviewBitmaps.TryGetValue(path, out var bitmap))
        {
            bitmap = new Bitmap(path);
            _facePreviewBitmaps[path] = bitmap;
        }
        return bitmap;
    }

    private static string FaceDisplayName(int face)
    {
        if (CustomFaceStore.IsCustom(face))
        {
            try { return File.ReadAllText(CustomFaceStore.FileFor(CustomFacesRoot, face, "name.txt")); }
            catch (IOException) { return "自制表情（缺失）"; }
            catch (UnauthorizedAccessException) { return "自制表情（缺失）"; }
        }
        return FaceNames.TryGetValue(face.ToString(), out string? name) ? name : $"表情 {face}";
    }

    private void UpdateFaceLibraryButton()
    {
        if (FaceCurrentImage is null || FaceCurrentName is null) return;
        string suffix = _history.Current.Sex == 1 ? "m" : "f";
        string iconPath = CustomFaceStore.IsCustom(_history.Current.FaceType)
            ? CustomFaceStore.FileFor(CustomFacesRoot, _history.Current.FaceType, $"icon_{suffix}.png")
            : ResourceLocator.AssetPath("FaceIconPreviews",
            $"{_history.Current.FaceType:000}_{suffix}.png");
        if (File.Exists(iconPath))
        {
            if (!_facePreviewBitmaps.TryGetValue(iconPath, out var icon))
            {
                icon = new Bitmap(iconPath);
                _facePreviewBitmaps[iconPath] = icon;
            }
            FaceCurrentImage.Source = icon;
        }
        else
        {
            FaceCurrentImage.Source = GetFacePreview(_history.Current.Sex, _history.Current.FaceType);
        }
        FaceCurrentName.Text = FaceDisplayName(_history.Current.FaceType);
    }

    private void FaceLibraryButton_Click(object? sender, RoutedEventArgs e)
    {
        _faceLibraryFlyout.Content = BuildFaceLibraryContent();
    }

    private Control BuildFaceLibraryContent()
    {
        var root = new StackPanel { Spacing = 16, Width = 400 };
        root.Children.Add(new TextBlock
        {
            Text = "选择表情",
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("#252A34")
        });

        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        var officialTab = new Button
        {
            Content = "官方表情",
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Background = Brush(_showCustomFaces ? "#FFFFFF" : "#252A34"),
            Foreground = Brush(_showCustomFaces ? "#303642" : "#FFFFFF"),
            BorderBrush = Brush("#E1E5EC")
        };
        var customTab = new Button
        {
            Content = "我的表情",
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Background = Brush(_showCustomFaces ? "#252A34" : "#FFFFFF"),
            Foreground = Brush(_showCustomFaces ? "#FFFFFF" : "#303642"),
            BorderBrush = Brush("#E1E5EC")
        };
        Grid.SetColumn(customTab, 1);
        tabs.Children.Add(officialTab);
        tabs.Children.Add(customTab);
        root.Children.Add(tabs);

        officialTab.Click += (_, _) =>
        {
            _showCustomFaces = false;
            _faceLibraryFlyout.Content = BuildFaceLibraryContent();
        };
        customTab.Click += (_, _) =>
        {
            _showCustomFaces = true;
            _faceLibraryFlyout.Content = BuildFaceLibraryContent();
        };

        if (_showCustomFaces)
        {
            var import = new Button
            {
                Content = "＋ 导入表情 PNG",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = 36, CornerRadius = new CornerRadius(8)
            };
            import.Click += async (_, _) =>
            {
                _faceLibraryFlyout.Hide();
                try
                {
                    var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "导入自制表情（透明 PNG）",
                        AllowMultiple = true,
                        FileTypeFilter = new[] { new FilePickerFileType("表情 PNG") { Patterns = new[] { "*.png" } } }
                    });
                    int count = 0;
                    string? error = null;
                    foreach (var file in files)
                    {
                        try
                        {
                            string? path = file.TryGetLocalPath();
                            if (path == null) continue;
                            var entry = await System.Threading.Tasks.Task.Run(() => CustomFaceStore.Import(
                                path, CustomFacesRoot, ResourceLocator.AssetPath("ActorBase")));
                            var next = _history.Current.Clone();
                            next.FaceType = entry.Id;
                            ApplyOutfit(next);
                            count++;
                        }
                        catch (Exception ex) { error = ex.Message; }
                    }
                    if (count > 0 || error != null) ShowStatus($"已导入 {count} 个表情" + (error == null ? "" : "；" + error));
                    _faceLibraryFlyout.Content = BuildFaceLibraryContent();
                }
                catch (Exception ex) { ShowStatus("导入表情失败：" + ex.Message); }
            };
            root.Children.Add(import);
            root.Children.Add(new TextBlock
            {
                Text = "透明 PNG：100×150、40×60 或 68×68；文件名作为表情名称。",
                FontSize = 11, Foreground = Brush("#818795"), TextWrapping = TextWrapping.Wrap
            });
        }
        int[] faceIds = _showCustomFaces ? CustomFaceStore.List(CustomFacesRoot).Select(x => x.Id).ToArray()
            : Enumerable.Range(1, 22).ToArray();
        if (faceIds.Length == 0)
        {
            root.Children.Add(new TextBlock { Text = "还没有自制表情", HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 60, 0, 60), Foreground = Brush("#818795") });
        }
        else
        {
            var tiles = new WrapPanel { Orientation = Orientation.Horizontal, ItemWidth = 88, ItemHeight = 104 };
            foreach (int face in faceIds)
            {
                int faceId = face;
                bool selected = _history.Current.FaceType == face;
                var tileContents = new StackPanel
                {
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var preview = GetFacePreview(_history.Current.Sex, face);
                if (preview is not null)
                {
                    var image = new Image
                    {
                        Source = preview, Width = 64, Height = 64,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
                    tileContents.Children.Add(image);
                }
                tileContents.Children.Add(new TextBlock
                {
                    Text = FaceDisplayName(face),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 72,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                var tile = new Button
                {
                    Content = tileContents,
                    Width = 88, Height = 96,
                    Margin = new Thickness(4),
                    Padding = new Thickness(8),
                    CornerRadius = new CornerRadius(12),
                    Background = Brush(selected ? "#E9EDF3" : "#FFFFFF"),
                    BorderBrush = Brush(selected ? "#8999B1" : "#E1E5EC"),
                    BorderThickness = new Thickness(1)
                };
                tile.Click += (_, _) =>
                {
                    if (_history.Current.FaceType != faceId)
                    {
                        var next = _history.Current.Clone();
                        next.FaceType = faceId;
                        ApplyOutfit(next);
                    }
                    _faceLibraryFlyout.Hide();
                };
                tiles.Children.Add(tile);
            }
            root.Children.Add(new ScrollViewer
            {
                Content = tiles,
                Height = 416,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
        }
        return new Border
        {
            Child = root,
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(16),
            Background = Brush("#FFFFFF")
        };
    }
}
