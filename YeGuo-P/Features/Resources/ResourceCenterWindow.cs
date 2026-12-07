using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Newtonsoft.Json.Linq;

namespace YeGuo.UI.Prototype;

public sealed class ResourceCenterWindow : Window
{
    private readonly TextBlock _ready = Metric(), _unavailable = Metric(), _failed = Metric(), _needsWork = Metric();
    private readonly TextBlock _detail = new() { FontSize = 12, Foreground = Brush("#64748B"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new() { FontSize = 12, Foreground = Brush("#64748B"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _recentError = new() { FontSize = 12, Foreground = Brush("#B91C1C"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _log = new()
    {
        IsReadOnly = true, AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap, MinHeight = 120,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top
    };
    private readonly ProgressBar _progress = new() { Height = 8, IsIndeterminate = false };
    private readonly Button _checkButton = new() { Content = "检查版本", Padding = new Thickness(14, 8) };
    private readonly Button _auditButton = new() { Content = "完整审计", Padding = new Thickness(14, 8) };
    private readonly Button _updateButton = new() { Content = "检查并补齐资源", Padding = new Thickness(14, 8) };
    private readonly Button _cancelButton = new() { Content = "停止", Padding = new Thickness(14, 8), IsEnabled = false };
    private readonly ComboBox _overrideChoice = new() { MinWidth = 190 };
    private CancellationTokenSource? _cts;
    private bool _closed;
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly System.Text.StringBuilder _pendingLog = new();

    public event Action? ResourceDataChanged;

    public ResourceCenterWindow(bool legacyOverrides = false)
    {
        DialogUiStyles.Apply(this);
        Title = legacyOverrides ? "YeGuo P · 旧版覆盖资源" : "YeGuo P · 资源中心";
        Width = 820;
        Height = 680;
        MinWidth = 680;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#F5F5F7");
        ResourcePaths.Ensure();

        var root = new DockPanel { Margin = new Thickness(24), LastChildFill = true };
        Content = new ScrollViewer { Content = root, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        var heading = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 16) };
        heading.Children.Add(new TextBlock { Text = legacyOverrides ? "旧版覆盖资源" : "资源中心", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Brush("#1E2430") });
        heading.Children.Add(new TextBlock
        {
            Text = legacyOverrides ? "恢复旧版玩家覆盖，保留历史文件归档" : "官方 H5 资源核验与增量下载",
            FontSize = 12, Foreground = Brush("#758198")
        });
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);

        var syncCardBody = new StackPanel { Spacing = 8 };
        var buttons = new WrapPanel();
        _checkButton.Click += async (_, _) => await RunUpdate(false, fullAudit: false);
        _auditButton.Click += async (_, _) => await RunUpdate(false, fullAudit: true);
        _updateButton.Click += async (_, _) => await RunUpdate(true, fullAudit: true);
        _updateButton.Background = Brush("#252A34");
        _updateButton.Foreground = Brush("#FFFFFF");
        _updateButton.BorderBrush = Brush("#252A34");
        _cancelButton.Click += (_, _) =>
        {
            _cancelButton.IsEnabled = false;
            _cancelButton.Content = "正在停止…";
            _cts?.Cancel();
        };
        foreach (var button in new[] { _checkButton, _auditButton, _updateButton })
        {
            button.Margin = new Thickness(0, 0, 8, 8);
            buttons.Children.Add(button);
        }
        syncCardBody.Children.Add(buttons);
        var syncCard = new Border
        {
            Background = Brush("#FFFFFF"),
            BorderBrush = Brush("#E6E9F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 16, 16, 8),
            Margin = new Thickness(0, 0, 0, 12),
            BoxShadow = BoxShadows.Parse("0 1 3 0 #080F172A"),
            Child = syncCardBody
        };
        DockPanel.SetDock(syncCard, Dock.Top);
        if (!legacyOverrides) root.Children.Add(syncCard);

        var overrideRow = new WrapPanel();
        overrideRow.Children.Add(new TextBlock
        {
            Text = "玩家覆盖资源", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            FontWeight = FontWeight.Medium, Foreground = Brush("#303642"),
            Margin = new Thickness(0, 0, 8, 0)
        });
        overrideRow.Children.Add(_overrideChoice);
        var restore = new Button { Content = "恢复官方/移除覆盖", Padding = new Thickness(12, 6), Margin = new Thickness(8, 0, 0, 0) };
        restore.Click += async (_, _) => await RestorePlayerOverride();
        overrideRow.Children.Add(restore);
        var overrideCard = new Border
        {
            Background = Brush("#FFFFFF"),
            BorderBrush = Brush("#E6E9F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12),
            Margin = new Thickness(0, 0, 0, 12),
            BoxShadow = BoxShadows.Parse("0 1 3 0 #080F172A"),
            Child = overrideRow
        };
        DockPanel.SetDock(overrideCard, Dock.Top);
        if (legacyOverrides)
        {
            root.Children.Add(overrideCard);
            RefreshOverrides();
        }

        _status.Text = "正在读取资源核验记录…";
        _status.FontSize = 12;
        _status.Foreground = Brush("#303642");
        _status.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(_status);

        var metrics = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        var cards = new[] { MetricCard("成功 / 可用", _ready, "#15803D", "#F0FDF4"),
            MetricCard("无下载地址", _unavailable, "#A16207", "#FFFBEB"),
            MetricCard("失败", _failed, "#B91C1C", "#FEF2F2"),
            MetricCard("待补齐", _needsWork, "#475569", "#F1F5F9") };
        for (int i = 0; i < cards.Length; i++) { Grid.SetColumn(cards[i], i); metrics.Children.Add(cards[i]); }
        DockPanel.SetDock(metrics, Dock.Top);
        if (!legacyOverrides) root.Children.Add(metrics);
        var progressRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        _progress.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        progressRow.Children.Add(_progress);
        Grid.SetColumn(_cancelButton, 1);
        progressRow.Children.Add(_cancelButton);
        DockPanel.SetDock(progressRow, Dock.Top);
        if (!legacyOverrides) root.Children.Add(progressRow);

        foreach (var line in new[] { _detail, _recentError, _summary })
        {
            line.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(line, Dock.Top);
            root.Children.Add(line);
        }

        var note = new TextBlock
        {
            Text = legacyOverrides ? "恢复操作会归档玩家覆盖，不删除自制服装。已移除的覆盖资源可在历史归档中查看。" : "检查版本只访问官网版本信息；完整审计检查本地缓存；补齐资源下载缺失或过期文件。已清理的原始包按需下载。",
            FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#758198"), Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(note, Dock.Top);
        root.Children.Add(note);
        _log.Background = Brush("#FFFFFF");
        _log.BorderBrush = Brush("#E6E9F0");
        _log.CornerRadius = new CornerRadius(12);
        _log.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        _log.FontSize = 12;
        _log.Padding = new Thickness(12);
        _log.Height = 160;
        root.Children.Add(new Expander { Header = "详细日志（按需展开）", IsExpanded = legacyOverrides,
            Content = _log, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top });
        _logTimer.Tick += (_, _) => FlushLog();
        Append("资源目录：" + ResourcePaths.Root);
        Opened += async (_, _) =>
        {
            if (!legacyOverrides && ResourceUpdateService.TryGetActiveUpdate(out bool download, out bool fullAudit))
                await RunUpdate(download, observeOnly: true, fullAudit: fullAudit);
            else
            {
                var summary = await Task.Run(BuildStatusText);
                if (!_closed && _cts == null)
                {
                    _status.Text = "资源中心已就绪";
                    _summary.Text = summary.Text;
                    if (summary.HasCounts) SetMetrics(summary.Ready, summary.Unavailable, summary.Failed, summary.NeedsWork);
                }
            }
        };
        // Closing the center just hides progress. Only the explicit Stop button
        // cancels the shared background update.
        Closed += (_, _) => { _closed = true; _logTimer.Stop(); };
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private static TextBlock Metric() => new() { Text = "—", FontSize = 26, FontWeight = FontWeight.SemiBold };
    private static Border MetricCard(string label, TextBlock value, string color, string background)
    {
        value.Foreground = Brush(color);
        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Brush(color) });
        stack.Children.Add(value);
        return new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(10), Background = Brush(background), Child = stack };
    }

    private void SetMetrics(int ready, int unavailable, int failed, int needsWork)
    {
        _ready.Text = ready.ToString("N0");
        _unavailable.Text = unavailable.ToString("N0");
        _failed.Text = failed.ToString("N0");
        _needsWork.Text = needsWork.ToString("N0");
    }

    private async Task RunUpdate(bool download, bool observeOnly = false, bool fullAudit = true)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        SetBusy(true);
        _progress.Value = 0;
        _status.Text = "正在准备资源检查…";
        _status.Foreground = Brush("#303642");
        bool hasCounts = false;
        var currentRun = _cts;
        _ready.Text = _unavailable.Text = _failed.Text = _needsWork.Text = "—";
        _detail.Text = "";
        _recentError.IsVisible = false;
        var progress = new Progress<string>(message =>
        {
            if (_cts != currentRun || _closed) return;
            Append(message);
            if (message.Contains("失败") && !message.StartsWith("第"))
            {
                _recentError.Text = "最近异常：" + message;
                _recentError.IsVisible = true;
            }
            if (!hasCounts) _status.Text = message.Length > 90 ? message[..90] + "…" : message;
        });
        var counts = new Progress<ResourceUpdateProgress>(value =>
        {
            if (_cts != currentRun || _closed) return;
            hasCounts = true;
            _progress.IsIndeterminate = false;
            _progress.Value = value.Total == 0 ? 100 : value.Done * 100d / value.Total;
            _status.Text = $"{value.Status} · {value.Done:N0} / {value.Total:N0}（{_progress.Value:0}%）";
            SetMetrics(value.Ready, value.Unavailable, value.Failed, value.NeedsWork);
            _detail.Text = value.IsAudit ? $"剩余核验 {Math.Max(0, value.Total - value.Done):N0} 件" :
                $"新增 {value.Downloaded:N0}   更新 {value.Updated:N0}   修复 {value.Repaired:N0}   速度 {value.Rate:0.0} 件/秒   网络 {value.Active}/{value.Target}   本地 {value.LocalActive}/{value.LocalTarget}   排队 {value.LocalWaiting}" +
                (value.Cooldown > 0 ? $"   限流等待 {value.Cooldown:0}s" : "");
        });
        string outcome = "";
        try
        {
            Append(observeOnly ? "正在连接后台资源任务…" :
                download ? "开始检查并补齐官方资源…" :
                fullAudit ? "开始完整审计本地资源…" : "开始快速检查官方版本…");
            var token = _cts.Token;
            var result = await Task.Run(() => ResourceUpdateService.CheckAndUpdateAsync(
                download, progress, token, counts, observeOnly, fullAudit: fullAudit));
            outcome = result?.Message ?? "后台资源任务已结束。";
            if (!_closed)
            {
                _progress.Value = 100;
                Append(outcome);
                if (result != null && fullAudit)
                {
                    SetMetrics(result.Skipped + result.Downloaded + result.Updated + result.RepairedItems + result.PlayerOverrides,
                        result.Unavailable, result.Failed, result.MissingArchives + result.OutdatedArchives + result.MissingPreviews);
                    _detail.Text = download
                        ? $"新增 {result.Downloaded:N0}   更新 {result.Updated:N0}   修复预览 {result.RepairedPreviews:N0}"
                        : $"缺 ZIP {result.MissingArchives:N0}   版本过期 {result.OutdatedArchives:N0}   缺预览 {result.MissingPreviews:N0}   玩家覆盖 {result.PlayerOverrides:N0}";
                }
                outcome = result == null ? "后台任务已结束" :
                    !fullAudit ? "版本检查完成" : result.Failed > 0 ? "任务结束，有失败项目" : download ? "资源补齐完成" : "完整审计完成";
                if (result?.Failed == 0) _recentError.IsVisible = false;
            }
        }
        catch (OperationCanceledException)
        {
            outcome = "操作已停止，已下载的资源保留在本地。";
            if (!_closed) Append(outcome);
        }
        catch (Exception ex)
        {
            outcome = "更新失败：" + ex.Message;
            if (!_closed) { Append(outcome); _recentError.Text = outcome; _recentError.IsVisible = true; }
        }
        finally
        {
            var summary = _closed ? default : await Task.Run(BuildStatusText);
            _cts.Dispose();
            _cts = null;
            if (!_closed)
            {
                SetBusy(false);
                _status.Text = outcome;
                _status.Foreground = Brush(outcome.Contains("失败") ? "#B91C1C" : "#303642");
                _summary.Text = summary.Text;
                if (!fullAudit && summary.HasCounts) SetMetrics(summary.Ready, summary.Unavailable, summary.Failed, summary.NeedsWork);
                FlushLog();
            }
            ResourceDataChanged?.Invoke();
        }
    }
    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new Window
        {
            Title = title, Width = 480, Height = 250, MinWidth = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Background = Brush("#F5F5F7")
        };
        DialogUiStyles.Apply(dialog);
        var root = new StackPanel { Margin = new Thickness(20), Spacing = 14 };
        root.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Brush("#252B38") });
        root.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#49566A") });
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var yes = new Button { Content = "继续", MinWidth = 82 };
        var no = new Button { Content = "取消", MinWidth = 82 };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        buttons.Children.Add(no);
        buttons.Children.Add(yes);
        root.Children.Add(buttons);
        dialog.Content = root;
        return await dialog.ShowDialog<bool>(this);
    }

    private void RefreshOverrides()
    {
        string? chosen = _overrideChoice.SelectedItem as string;
        _overrideChoice.Items.Clear();
        foreach (string code in PlayerResourceOverrides.ListOverrides()) _overrideChoice.Items.Add(code);
        if (chosen != null && _overrideChoice.Items.Contains(chosen)) _overrideChoice.SelectedItem = chosen;
        else if (_overrideChoice.Items.Count > 0) _overrideChoice.SelectedIndex = 0;
    }

    private async Task RestorePlayerOverride()
    {
        string? code = _overrideChoice.SelectedItem as string;
        if (string.IsNullOrEmpty(code)) { Append("没有需要恢复的玩家覆盖资源。"); return; }
        bool answer = await ConfirmAsync("确认恢复官方资源",
            $"恢复 {code} 的官方版本？程序会先归档玩家覆盖文件，再恢复本机官方备份或回退内置资源。");
        if (!answer) return;
        try
        {
            Append(PlayerResourceOverrides.Restore(code));
            RefreshOverrides();
            _status.Text = "正在读取资源核验记录…";
            ResourceDataChanged?.Invoke();
        }
        catch (Exception ex) { Append("恢复失败：" + ex.Message); }
    }

    private void SetBusy(bool busy)
    {
        _checkButton.IsEnabled = !busy;
        _auditButton.IsEnabled = !busy;
        _updateButton.IsEnabled = !busy;
        _cancelButton.IsEnabled = busy;
        _cancelButton.Content = "停止";
        _progress.IsIndeterminate = busy;
    }

    private readonly record struct SavedStatus(string Text, bool HasCounts = false, int Ready = 0,
        int Unavailable = 0, int Failed = 0, int NeedsWork = 0);

    private SavedStatus BuildStatusText()
    {
        int imports = 0;
        try { imports = Directory.GetFiles(ResourcePaths.Imported).Length; } catch { }
        var verified = ResourceUpdateService.LastSnapshot;
        if (verified == null)
            return new SavedStatus($"尚无可用的官方版本快照 · 玩家导入文件 {imports} 个");

        string summary = $"官方目录 {verified.Count:N0} 件 · 玩家导入 {imports:N0} 个\n版本 {verified.ManifestName}";
        string auditText = "尚无本地完整审计记录";
        try
        {
            if (File.Exists(ResourcePaths.StateFile))
            {
                var state = JObject.Parse(File.ReadAllText(ResourcePaths.StateFile));
                if (string.Equals(state.Value<string>("manifest"), verified.ManifestName, StringComparison.Ordinal) &&
                    state.Value<bool?>("fullAudit") != false)
                {
                    string checkedAt = state.Value<DateTime?>("checkedAt")?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "时间未知";
                    int complete = state.Value<int?>("complete") ?? 0;
                    int missing = state.Value<int?>("missing") ?? 0;
                    int outdated = state.Value<int?>("outdated") ?? 0;
                    int preview = state.Value<int?>("preview") ?? 0;
                    int failed = state.Value<int?>("failed") ?? 0;
                    if (state["complete"] != null)
                        return new SavedStatus(summary + $"\n最近完整审计：{checkedAt}", true,
                            complete + (state.Value<int?>("overrides") ?? 0), state.Value<int?>("unavailable") ?? 0,
                            failed, missing + outdated + preview);
                    auditText = $"最近任务：{checkedAt}（未保存完整分类统计）";
                }
            }
        }
        catch { }
        return new SavedStatus(summary + "\n" + auditText);
    }

    private void Append(string text)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Append(text));
            return;
        }
        if (_closed) return;
        _pendingLog.AppendLine($"[{DateTime.Now:HH:mm:ss}] {text}");
        if (!_logTimer.IsEnabled) _logTimer.Start();
    }

    private void FlushLog()
    {
        _logTimer.Stop();
        if (_closed || _pendingLog.Length == 0) return;
        string combined = (_log.Text ?? string.Empty) + _pendingLog;
        _pendingLog.Clear();
        const int limit = 24000;
        if (combined.Length > limit)
        {
            int start = combined.IndexOf('\n', combined.Length - limit);
            combined = "（仅显示最近日志）" + Environment.NewLine + combined[(start >= 0 ? start + 1 : combined.Length - limit)..];
        }
        _log.Text = combined;
        _log.CaretIndex = combined.Length;
    }
}
