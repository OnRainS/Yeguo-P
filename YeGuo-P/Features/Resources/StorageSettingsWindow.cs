using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

internal sealed class StorageSettingsWindow : Window
{
    private StoragePreferences pending = StoragePreferences.Load();
    private readonly StackPanel body = new() { Spacing = 16 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray };
    private readonly TextBlock dataPath = PathText();
    private readonly TextBlock dataSize = PathText(), cacheSize = PathText();
    private bool busy;
    public event Action? ResourceDataChanged;

    public StorageSettingsWindow(string version)
    {
        Title = "YeGuo P · 设置";
        Width = 720; Height = 640; MinWidth = 520; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = SolidColorBrush.Parse("#F5F5F7");
        DialogUiStyles.Apply(this);

        var layout = new DockPanel { Margin = new Thickness(24) };
        var footer = new StackPanel { Spacing = 8 };
        footer.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var refresh = new Button { Content = "刷新占用" };
        refresh.Click += async (_, _) => await RunAsync(RefreshAsync);
        var close = new Button { Content = "关闭" };
        close.Click += (_, _) => Close();
        actions.Children.Add(refresh); actions.Children.Add(close);
        footer.Children.Add(actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        body.Children.Add(new TextBlock { Text = "设置", FontSize = 24, FontWeight = FontWeight.SemiBold });
        body.Children.Add(new TextBlock { Text = "YeGuo P  v" + version + "  ·  路径修改重启后生效", Foreground = Brushes.SlateGray, FontSize = 13 });
        body.Children.Add(GroupHeading("软件更新"));
        var updateState = SoftwareUpdateService.Read();
        var updateText = PathText();
        var releases = new Button { Content = "打开发布页" };
        var download = new Button { Content = "下载更新", IsVisible = false };
        var install = new Button { Content = "已下载，关闭软件后安装", IsVisible = false };
        void ShowUpdate(SoftwareUpdateService.State value)
        {
            bool available = SoftwareUpdateService.IsAvailable(value);
            bool prepared = SoftwareUpdateService.IsPrepared(value);
            updateText.Text = "当前版本：" + SoftwareUpdateService.Version +
                (available ? "  ·  新版本：" + value.Latest :
                    value.Success != default ? "  ·  已是最新版本" : "") +
                (prepared ? "\\n更新包已下载并通过 SHA-256 校验；点击安装后，保存工程并正常关闭软件即可自动替换、重启。" :
                    available && SoftwareUpdateService.CanDownload(value) ? "\\n发现可用更新，启动后会自动下载。" :
                    available ? "\\nRelease 尚未提供带 SHA-256 的 Windows x64 安装包。" : "") +
                (value.Attempt == default ? "" : "\\n上次检查：" + value.Attempt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")) +
                (value.Error == null ? "" : "\\n检查失败：" + value.Error) +
                (value.DownloadError == null ? "" : "\\n下载失败：" + value.DownloadError);
            download.IsVisible = available && !prepared && SoftwareUpdateService.CanDownload(value);
            install.IsVisible = prepared;
        }
        ShowUpdate(updateState);
        var check = new Button { Content = "检查更新" };
        async Task CheckAndDownloadAsync()
        {
            updateText.Text = "正在检查 GitHub Release…";
            var value = await SoftwareUpdateService.CheckAsync(true);
            if (SoftwareUpdateService.IsAvailable(value) && SoftwareUpdateService.CanDownload(value) &&
                !SoftwareUpdateService.IsPrepared(value))
            {
                var progress = new Progress<SoftwareUpdateService.DownloadProgress>(p =>
                {
                    updateText.Text = p.Total > 0
                        ? $"正在下载更新：{p.Received / 1024d / 1024:N1} / {p.Total / 1024d / 1024:N1} MB"
                        : $"正在下载更新：{p.Received / 1024d / 1024:N1} MB";
                });
                value = await SoftwareUpdateService.DownloadAsync(value, progress);
            }
            ShowUpdate(value);
        }
        check.Click += async (_, _) => await RunAsync(CheckAndDownloadAsync);
        download.Click += async (_, _) => await RunAsync(async () =>
        {
            var progress = new Progress<SoftwareUpdateService.DownloadProgress>(p =>
            {
                updateText.Text = p.Total > 0
                    ? $"正在下载更新：{p.Received / 1024d / 1024:N1} / {p.Total / 1024d / 1024:N1} MB"
                    : $"正在下载更新：{p.Received / 1024d / 1024:N1} MB";
            });
            ShowUpdate(await SoftwareUpdateService.DownloadAsync(SoftwareUpdateService.Read(), progress));
        });
        install.Click += (_, _) =>
        {
            try
            {
                int pid = SoftwareUpdateService.LaunchInstaller(SoftwareUpdateService.Read());
                install.IsEnabled = false;
                status.Text = $"更新安装器已启动（进程 {pid}）。请先保存工程，再正常关闭所有 YeGuo P 窗口；软件会自动替换并重新启动。";
            }
            catch (Exception ex) { status.Text = "无法启动更新：" + ex.Message; }
        };
        releases.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://github.com/" + SoftwareUpdateService.Repository + "/releases") { UseShellExecute = true }); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        body.Children.Add(new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(16),
            Child = new StackPanel { Spacing = 8, Children = { updateText,
                PathText("启动时每 24 小时检查一次；发现新版后自动后台下载并校验。安装时保存工程并关闭所有软件窗口，更新器会替换程序文件、保留 UserData 后重新启动。"),
                new WrapPanel { Children = { check, download, install, releases } } } }
        });
        body.Children.Add(GroupHeading("常规设置"));
        var resourcePrefs = ResourceSettings.Load();
        var autoCheck = new CheckBox { Content = "启动时按需检查资源版本（24 小时内不重复）", IsChecked = resourcePrefs.AutoCheckOnStartup };
        var autoDownload = new CheckBox { Content = "启动时自动下载新增或变化资源", IsChecked = resourcePrefs.DownloadNewResourcesAutomatically };
        void SaveResourcePreferences()
        {
            try
            {
                resourcePrefs.AutoCheckOnStartup = autoCheck.IsChecked == true;
                resourcePrefs.DownloadNewResourcesAutomatically = autoDownload.IsChecked == true;
                resourcePrefs.Save();
                status.Text = "设置已保存，下次启动生效。";
            }
            catch (Exception ex) { status.Text = "保存失败：" + ex.Message; }
        }
        autoCheck.Click += (_, _) => SaveResourcePreferences();
        autoDownload.Click += (_, _) => SaveResourcePreferences();
        body.Children.Add(new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(16),
            Child = new StackPanel { Spacing = 8, Children = { autoCheck, autoDownload } }
        });
        var autoClean = new CheckBox { Content = "启动时后台清理失效会话和临时文件", IsChecked = pending.AutoClean };
        autoClean.Click += (_, _) =>
        {
            try { pending = pending with { AutoClean = autoClean.IsChecked == true }; pending.Save(); status.Text = "已保存，下次启动生效。"; }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        body.Children.Add(autoClean);
        body.Children.Add(GroupHeading("存储与缓存"));
        body.Children.Add(Section("用户数据目录", dataPath, dataSize,
            "素材、工程、模板、衣柜、设置及缓存统一管理。更改后正常关闭并重新打开，核验完成后删除原目录。",
            ("打开目录", () => Open(PortableData.Root)), ("更改位置", ChangeAsync),
            ("恢复默认位置", () => QueueLocationAsync(UserDataLocation.DefaultRoot)),
            ("取消迁移", CancelLocationAsync)));
        body.Children.Add(Section("缓存清理", PathText(), cacheSize,
            "仅清理确认失效的临时文件、会话和日志；不会删除作品、收藏或自制素材。",
            ("清理临时缓存", () => ClearAsync(() => ManagedCache.ClearTemporary(ResourcePaths.TempRoot))),
            ("清理失效会话", () => ClearAsync(() => ResourcePaths.CleanupStaleEmbeddedSessions(ResourcePaths.EmbeddedSessions))),
            ("清理日志", () => ClearAsync(ManagedCache.ClearLogs)),
            ("清理官方原始素材包", QueueArchivesAsync)));
        body.Children.Add(GroupHeading("高级管理"));
        body.Children.Add(Section("旧版覆盖资源", PathText(), PathText(),
            "仅用于恢复旧版导入时覆盖的官方素材；普通自制服装请从自制服装页面导入。",
            ("管理旧版覆盖", async () =>
            {
                var window = new ResourceCenterWindow(legacyOverrides: true);
                window.ResourceDataChanged += () => ResourceDataChanged?.Invoke();
                await window.ShowDialog(this);
            })));
        body.Children.Add(new TextBlock { Text = "衣柜、收藏、保存的绘图工程、自制素材与模板不会被缓存清理删除。", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray });
        layout.Children.Add(new ScrollViewer { Content = body, Margin = new Thickness(0, 0, 0, 8) });
        Content = new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Child = layout };
        UpdatePaths();
        if (pending.ClearOfficialArchives) status.Text = "已安排下次启动清理官方原始素材包（再次点击可取消）。";
        Opened += (_, _) => _ = RefreshAsync();
    }

    private static TextBlock GroupHeading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold };

    private static TextBlock PathText(string text = "") => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray };
    private Border Section(string title, TextBlock path, TextBlock usage, string note, params (string Name, Func<Task> Action)[] actions)
    {
        var panel = new StackPanel { Spacing = 8 };
        var heading = new DockPanel();
        DockPanel.SetDock(usage, Dock.Right);
        heading.Children.Add(usage);
        heading.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15 });
        panel.Children.Add(heading); panel.Children.Add(path); panel.Children.Add(PathText(note));
        var buttons = new WrapPanel();
        foreach (var action in actions)
        {
            var button = new Button { Content = action.Name, Margin = new Thickness(0, 0, 8, 0) };
            button.Click += async (_, _) => await RunAsync(action.Action);
            buttons.Children.Add(button);
        }
        panel.Children.Add(buttons);
        return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(16), Child = panel };
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        try { await action(); }
        catch (Exception ex) { status.Text = "操作失败：" + ex.Message; }
        finally { busy = false; }
    }

    private void UpdatePaths()
    {
        var next = UserDataLocation.PendingRoot;
        dataPath.Text = PortableData.Root + (next != null ? "\n重启后：" + next : "");
        if (next == null && UserDataLocation.Message is { } message) status.Text = message;
    }

    private async Task ChangeAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择新用户数据目录（空文件夹）", AllowMultiple = false
        });
        if (picked.Count == 0) return;
        string? target = picked[0].TryGetLocalPath();
        if (target == null) throw new IOException("请选择本地磁盘文件夹。");
        await QueueLocationAsync(target);
    }

    private async Task QueueLocationAsync(string target)
    {
        if (Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)).Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(PortableData.Root)), StringComparison.OrdinalIgnoreCase))
        { status.Text = "当前已使用此目录。"; return; }
        target = UserDataLocation.ValidateDestination(target, PortableData.Root, AppContext.BaseDirectory);
        var confirm = new Window { Title = "迁移全部用户数据", Width = 480, Height = 250,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        DialogUiStyles.Apply(confirm);
        var yes = new Button { Content = "确认迁移" };
        var no = new Button { Content = "取消" };
        yes.Click += (_, _) => confirm.Close(true);
        no.Click += (_, _) => confirm.Close(false);
        confirm.Content = new StackPanel { Margin = new Thickness(24), Spacing = 16, Children =
        {
            new TextBlock { Text = "下次启动时迁移数据，校验完成后删除原目录。\n\n新位置：" + target, TextWrapping = TextWrapping.Wrap },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { no, yes } }
        }};
        if (!await confirm.ShowDialog<bool>(this)) return;
        UserDataLocation.Queue(target);
        UpdatePaths();
        status.Text = "已安排迁移。请保存工程、正常退出并重新打开软件。";
    }

    private Task CancelLocationAsync()
    {
        UserDataLocation.Cancel();
        UpdatePaths();
        status.Text = "已取消尚未执行的数据迁移。";
        return Task.CompletedTask;
    }

    private Task QueueArchivesAsync()
    {
        if (!pending.ClearOfficialArchives)
        {
            pending = pending with { ClearOfficialArchives = true };
            pending.Save();
            status.Text = "已安排下次启动清理官方原始 ZIP；保留预览及玩家素材。普通检查不会重新下载，导入完整素材时按需下载。再次点击可取消。";
        }
        else
        {
            pending = pending with { ClearOfficialArchives = false };
            pending.Save();
            status.Text = "已取消官方原始素材包清理。";
        }
        return Task.CompletedTask;
    }

    private static Task Open(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
        return Task.CompletedTask;
    }

    private async Task ClearAsync(Func<int> clean)
    {
        status.Text = "正在清理…";
        int count = await Task.Run(clean);
        status.Text = $"已清理 {count} 项；正在使用或无法确认的数据已保留。";
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        dataSize.Text = "正在后台统计…";
        cacheSize.Text = "正在后台统计…";
        try
        {
            var sizes = await Task.Run(() => new[]
            {
                ManagedCache.Size(PortableData.Root),
                ManagedCache.Size(ResourcePaths.TempRoot) + ManagedCache.Size(ResourcePaths.EmbeddedSessions) + ManagedCache.Size(ResourcePaths.Logs)
            });
            if (!IsVisible) return;
            dataSize.Text = Format(sizes[0]);
            cacheSize.Text = Format(sizes[1]);
        }
        catch (Exception ex)
        {
            if (!IsVisible) return;
            dataSize.Text = "统计失败";
            cacheSize.Text = "统计失败";
            status.Text = "目录占用统计失败：" + ex.Message;
        }
    }

    private static string Format(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / (1024d * 1024 * 1024):N2} GB" : $"{bytes / (1024d * 1024):N1} MB";
}
