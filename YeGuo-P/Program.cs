using Avalonia;
using System;

namespace YeGuo.UI.Prototype;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        RepairOuterLightLauncher();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write("UnhandledException", e.ExceptionObject);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => CrashLog.Write("UnobservedTaskException", e.Exception);
        StartupProgress.Begin();
        try
        {
            UserDataLocation.Initialize((done, total) =>
                StartupProgress.Report(5 + (int)(35L * done / Math.Max(1, total)), $"正在迁移用户数据：{done}/{total}"));
            StartupProgress.EnableLogging();
            StartupProgress.Report(5, "正在检查本地资源…");
            _ = ResourceLocator.SourceRoot;
            ResourcePaths.InitializePortableResources((done, total) =>
                StartupProgress.Report(10 + (int)(35L * done / Math.Max(1, total)), $"正在复制本地素材：{done}/{total}"), cleanupProgress: (done, total) =>
                StartupProgress.Report(10 + (int)(35L * done / Math.Max(1, total)), $"正在清理官方 ZIP：{done}/{total}"));
            StartupProgress.Report(45, "正在初始化界面引擎…");
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            SoftwareUpdateService.ApplyAfterExit();
        }
        catch (Exception ex)
        {
            StartupProgress.Complete();
            CrashLog.Write("Startup/Main", ex);
            if (OperatingSystem.IsWindows())
            {
                var cause = ex.GetBaseException();
                string detail = cause is System.IO.DirectoryNotFoundException
                    ? "请确认已完整解压软件文件夹，而不是只复制了可执行文件。"
                    : cause.Message;
                MessageBoxW(IntPtr.Zero,
                    "YeGuo P 无法继续运行。\n\n" + detail +
                    "\n\n详细日志：" + System.IO.Path.Combine(CrashLog.LogDirectory, "errors.log"),
                    "YeGuo P", 0x00010010);
            }
            // Preserve failure status and terminate rather than resuming a broken UI.
            Environment.Exit(1);
        }
    }

    private static void RepairOuterLightLauncher()
    {
        try
        {
            var current = AppContext.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            if (!string.Equals(System.IO.Path.GetFileName(current), "current", StringComparison.OrdinalIgnoreCase)) return;
            var root = System.IO.Directory.GetParent(current)?.FullName;
            if (string.IsNullOrEmpty(root)) return;
            var source = System.IO.Path.Combine(current, "Components", "YeGuoLight", "YeGuo.Light.OuterLauncher.exe");
            var target = System.IO.Path.Combine(root, "YeGuo Light.exe");
            if (!System.IO.File.Exists(source)) return;
            if (!System.IO.File.Exists(target) || !System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(source), System.IO.File.ReadAllBytes(target)))
                System.IO.File.Copy(source, target, true);
        }
        catch (Exception ex) { CrashLog.Write("RepairOuterLightLauncher", ex); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr window, string text, string title, uint type);

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
