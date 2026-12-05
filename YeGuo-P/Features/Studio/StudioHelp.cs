using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private async Task ShowStudioBeginnerHelpAsync()
    {
        int index = Math.Clamp(_beginnerLessonIndex, 0, BeginnerStudyGuide.StageCount - 1);
        var dialog = new Window
        {
            Title = "零基础素材制作",
            Width = 560,
            Height = 520,
            MinWidth = 480,
            MinHeight = 440,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("#F4F5F7")
        };
        DialogUiStyles.Apply(dialog);

        var progress = new TextBlock { FontSize = 12, Foreground = Brush("#64748B") };
        var title = new TextBlock { FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var body = new TextBlock { FontSize = 13, Foreground = Brush("#334155"), TextWrapping = TextWrapping.Wrap };
        var task = new TextBlock { FontSize = 13, Foreground = Brush("#334155"), TextWrapping = TextWrapping.Wrap };
        var tip = new TextBlock { FontSize = 12, Foreground = Brush("#64748B"), TextWrapping = TextWrapping.Wrap };

        var previous = new Button { Content = "上一步", MinWidth = 80, Height = 36 };
        var next = new Button { Content = "下一步", MinWidth = 80, Height = 36 };
        var close = new Button { Content = "关闭", MinWidth = 80, Height = 36, Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };

        void Refresh()
        {
            var lesson = BeginnerStudyGuide.Get(TemplatePart, index);
            progress.Text = $"第 {lesson.Index + 1} / {BeginnerStudyGuide.StageCount} 步 · {BeginnerStudyGuide.PartName(TemplatePart)}";
            title.Text = lesson.Title;
            body.Text = lesson.Body;
            task.Text = lesson.Task;
            tip.Text = "注意：" + lesson.Tip;
            previous.IsEnabled = index > 0;
            next.IsEnabled = index < BeginnerStudyGuide.StageCount - 1;
        }

        previous.Click += (_, _) => { index = Math.Max(0, index - 1); Refresh(); };
        next.Click += (_, _) => { index = Math.Min(BeginnerStudyGuide.StageCount - 1, index + 1); Refresh(); };
        close.Click += (_, _) =>
        {
            _beginnerLessonIndex = index;
            RefreshBeginnerLesson();
            dialog.Close();
        };

        var taskCard = new Border
        {
            Background = Brush("#FFFFFF"),
            BorderBrush = Brush("#E3E7ED"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "本步要做", FontSize = 12, FontWeight = FontWeight.SemiBold },
                    task
                }
            }
        };

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(progress);
        content.Children.Add(title);
        content.Children.Add(body);
        content.Children.Add(taskCard);
        content.Children.Add(tip);

        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        nav.Children.Add(previous);
        nav.Children.Add(next);
        nav.Children.Add(close);

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 16, Margin = new Thickness(24) };
        root.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(nav, 1);
        root.Children.Add(nav);
        dialog.Content = root;

        Refresh();
        await dialog.ShowDialog(this);
    }
}
