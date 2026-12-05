using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace YeGuo.UI.Prototype;

public partial class App : Application
{
    public override void Initialize()
    {
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => CrashLog.Write("UI Dispatcher", e.Exception);
        MainWindow.BeginCatalogPreload();
        AvaloniaXamlLoader.Load(this);
        ComboBoxAppearance.Install();
        StartupProgress.Mark("application styles loaded");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            StartupProgress.Report(55, "正在创建主窗口…");
            desktop.MainWindow = new MainWindow();

        }

        base.OnFrameworkInitializationCompleted();
    }
}