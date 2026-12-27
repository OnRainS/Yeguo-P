// Bootstrapper & Uninstaller for YeGuo P.
// Built with Windows .NET Framework csc.exe by scripts/pack-release.ps1:
// - Normal build (with embedded Velopack Setup payload): YeGuoP-win-x64-Setup.exe
// - /define:UNINSTALLER_ONLY build (~16 KB): YeGuo.Uninstall.exe
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length >= 2 && string.Equals(args[0], "--uninstall", StringComparison.OrdinalIgnoreCase))
        {
            string root = args[1].Trim().Trim('"');
            try
            {
                string self = Application.ExecutablePath;
                string tempExe = Path.Combine(Path.GetTempPath(), "YeGuoUninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(self, tempExe, true);
                Process.Start(new ProcessStartInfo(tempExe, "--uninstall-run \"" + root + "\"")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetTempPath()
                });
                return;
            }
            catch
            {
                Application.Run(new UninstallForm(root));
                return;
            }
        }

        if (args.Length >= 2 && string.Equals(args[0], "--uninstall-run", StringComparison.OrdinalIgnoreCase))
        {
            Application.Run(new UninstallForm(args[1].Trim().Trim('"')));
            return;
        }

#if UNINSTALLER_ONLY
        // Direct double-click on YeGuo.Uninstall.exe inside <root>\App\current\
        string inferredRoot = InferInstallRoot(AppDomain.CurrentDomain.BaseDirectory);
        if (!string.IsNullOrEmpty(inferredRoot))
        {
            try
            {
                string self = Application.ExecutablePath;
                string tempExe = Path.Combine(Path.GetTempPath(), "YeGuoUninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(self, tempExe, true);
                Process.Start(new ProcessStartInfo(tempExe, "--uninstall-run \"" + inferredRoot + "\"")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetTempPath()
                });
                return;
            }
            catch
            {
                Application.Run(new UninstallForm(inferredRoot));
                return;
            }
        }
        MessageBox.Show("请在 Windows 设置或控制面板中卸载 YeGuo P。", "卸载 YeGuo P", MessageBoxButtons.OK, MessageBoxIcon.Information);
#else
        Application.Run(new SetupForm());
#endif
    }

    private static string InferInstallRoot(string baseDir)
    {
        try
        {
            var cur = new DirectoryInfo(Path.GetFullPath(baseDir));
            if (cur.Name.Equals("current", StringComparison.OrdinalIgnoreCase) && cur.Parent != null)
            {
                var app = cur.Parent;
                if (app.Name.Equals("App", StringComparison.OrdinalIgnoreCase) && app.Parent != null &&
                    File.Exists(Path.Combine(app.Parent.FullName, ".yeguo-install")))
                    return app.Parent.FullName;
                if (File.Exists(Path.Combine(app.FullName, "Update.exe")))
                    return app.FullName;
            }
        }
        catch { }
        return null;
    }
}

internal sealed class UninstallForm : Form
{
    private readonly string root;
    private readonly CheckBox removeUserData = new CheckBox();
    private readonly Button uninstallBtn = new Button();
    private readonly Button cancelBtn = new Button();
    private readonly Label status = new Label();
    private bool busy;

    internal UninstallForm(string installRoot)
    {
        root = installRoot;
        Text = "卸载 YeGuo P";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 232);
        BackColor = Color.White;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        Controls.Add(new Label
        {
            Text = "卸载 YeGuo P",
            Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(24, 18)
        });
        Controls.Add(new Label
        {
            Text = "安装目录：" + root,
            AutoSize = false,
            AutoEllipsis = true,
            ForeColor = Color.DimGray,
            Bounds = new Rectangle(26, 62, 468, 24)
        });

        removeUserData.Text = "同时删除 UserData（衣柜、收藏、DIY 与已下载的服装资源）";
        removeUserData.AutoSize = true;
        removeUserData.Checked = false;
        removeUserData.Location = new Point(26, 98);

        status.SetBounds(26, 134, 468, 34);
        status.ForeColor = Color.DimGray;
        status.Text = "默认仅移除程序与快捷方式，保留你的 UserData 以便下次重装继续使用。";

        cancelBtn.SetBounds(274, 178, 102, 34);
        cancelBtn.Text = "取消";
        cancelBtn.Click += delegate { if (!busy) Close(); };

        uninstallBtn.SetBounds(386, 178, 108, 34);
        uninstallBtn.Text = "卸载";
        uninstallBtn.Click += StartUninstall;

        Controls.AddRange(new Control[] { removeUserData, status, cancelBtn, uninstallBtn });
        CancelButton = cancelBtn;
        FormClosing += delegate (object sender, FormClosingEventArgs e) { e.Cancel = busy; };
    }

    private async void StartUninstall(object sender, EventArgs e)
    {
        busy = true;
        removeUserData.Enabled = cancelBtn.Enabled = uninstallBtn.Enabled = false;
        bool deleteData = removeUserData.Checked;
        status.Text = "正在关闭运行中的进程并卸载，请稍候…";
        try
        {
            await Task.Run(() => RunUninstall(root, deleteData));
            busy = false;
            MessageBox.Show(
                deleteData ? "YeGuo P 及个人数据已彻底卸载清理完成。" : "YeGuo P 已卸载完成，UserData 已保留。",
                "卸载完成",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex)
        {
            status.Text = ex.GetBaseException().Message;
            busy = false;
            removeUserData.Enabled = cancelBtn.Enabled = uninstallBtn.Enabled = true;
        }
    }

    private static void StopProcesses()
    {
        foreach (string name in new[] { "YeGuo.P", "YeGuo.Cef84", "YeGuo P" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }
        Thread.Sleep(300);
    }

    private static void RunUninstall(string root, bool deleteUserData)
    {
        StopProcesses();

        string appDir = Path.Combine(root, "App");
        string updateExe = Path.Combine(appDir, "Update.exe");
        if (!File.Exists(updateExe))
            updateExe = Path.Combine(root, "Update.exe");

        if (File.Exists(updateExe))
        {
            try
            {
                var psi = new ProcessStartInfo(updateExe, "--uninstall --silent")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetTempPath()
                };
                using (var child = Process.Start(psi))
                {
                    if (child != null) child.WaitForExit(30000);
                }
            }
            catch { }
            Thread.Sleep(500);
        }

        // Clean up desktop shortcut & root shortcut if still present
        TryDeleteFile(Path.Combine(root, "YeGuo P.lnk"));
        try
        {
            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "YeGuo P.lnk");
            TryDeleteFile(desktopLnk);
        }
        catch { }

        // Clean up any leftover App folder and uninstall registry entry
        if (Directory.Exists(appDir)) TryDeleteDir(appDir);
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\YeGuoP", false);
        }
        catch { }

        if (deleteUserData)
        {
            TryDeleteDir(Path.Combine(root, "UserData"));
            TryDeleteFile(Path.Combine(root, ".yeguo-install"));
            TryDeleteFile(Path.Combine(root, "UserData.location.json"));
            TryDeleteFile(Path.Combine(root, "yeguo_light_bridge.dll"));
            try
            {
                if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                    Directory.Delete(root, false);
            }
            catch { }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDir(string path)
    {
        for (int i = 0; i < 4; i++)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                Thread.Sleep(300);
            }
        }
    }
}

#if !UNINSTALLER_ONLY
internal sealed class SetupForm : Form
{
    private readonly TextBox location = new TextBox();
    private readonly Button browse = new Button();
    private readonly Button install = new Button();
    private readonly Label status = new Label();
    private bool busy;

    internal SetupForm()
    {
        Text = "安装 YeGuo P";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(540, 248);
        BackColor = Color.White;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        Controls.Add(new Label { Text = "YeGuo P", Font = new Font(Font.FontFamily, 18, FontStyle.Bold),
            AutoSize = true, Location = new Point(24, 20) });
        Controls.Add(new Label { Text = "程序、个人数据和缓存都保存在这里。卸载时可选择是否保留用户数据。",
            AutoSize = true, Location = new Point(26, 72) });
        location.SetBounds(28, 106, 394, 30);
        location.Text = Suggest();
        browse.SetBounds(430, 104, 82, 30);
        browse.Text = "浏览…";
        browse.Click += delegate {
            using (var dialog = new FolderBrowserDialog { Description = "选择存放 YeGuo P 的位置" })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    location.Text = string.Equals(Path.GetFileName(dialog.SelectedPath), "YeGuo", StringComparison.OrdinalIgnoreCase)
                        ? dialog.SelectedPath : Path.Combine(dialog.SelectedPath, "YeGuo");
        };
        status.SetBounds(26, 148, 484, 38);
        status.ForeColor = Color.DimGray;
        status.Text = "支持全新安装或选择已有目录覆盖更新（完整保留 UserData）。";
        install.SetBounds(388, 190, 124, 36);
        install.Text = "安装";
        install.Click += Start;
        Controls.AddRange(new Control[] { location, browse, status, install });
        AcceptButton = install;
        FormClosing += delegate(object sender, FormClosingEventArgs e) { e.Cancel = busy; };
    }

    private static string Suggest()
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory);
        var drive = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady &&
            !d.Name.Equals(system, StringComparison.OrdinalIgnoreCase) && d.AvailableFreeSpace > 1500L * 1024 * 1024)
            .OrderByDescending(d => d.AvailableFreeSpace).FirstOrDefault();
        return Path.Combine(drive == null ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : drive.Name, drive == null ? "YeGuo Desktop" : "YeGuo");
    }

    private async void Start(object sender, EventArgs e)
    {
        string path = location.Text.Trim();
        string root;
        bool hasExistingApp;
        try
        {
            root = Validate(path, out hasExistingApp);
        }
        catch (Exception ex)
        {
            status.Text = ex.GetBaseException().Message;
            return;
        }

        if (hasExistingApp)
        {
            var confirm = MessageBox.Show(
                "此位置已安装 YeGuo P，是否覆盖更新？\n\n您的 UserData 个人数据、衣柜与已下载服装资源将被完整保留。",
                "确认覆盖更新",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes)
                return;
        }

        busy = true;
        location.Enabled = browse.Enabled = install.Enabled = false;
        status.Text = hasExistingApp ? "正在关闭旧进程并覆盖更新，请稍候…" : "正在安装，请稍候…";
        try
        {
            await Task.Run(() => Install(root, hasExistingApp));
            busy = false;
            Close();
        }
        catch (Exception ex)
        {
            status.Text = ex.GetBaseException().Message;
            busy = false;
            location.Enabled = browse.Enabled = install.Enabled = true;
        }
    }

    internal static string Validate(string path, out bool hasExistingApp)
    {
        hasExistingApp = false;
        if (path.Length < 4 || path[1] != ':' || path[2] != '\\' || path.Contains("\""))
            throw new IOException("请选择本地磁盘上的独立目录。");
        var home = new DirectoryInfo(path);
        if (home.Parent == null || home.FullName.Length > 140)
            throw new IOException("请选择较短的独立目录，不能使用磁盘根目录。");
        for (var p = home; p != null; p = p.Parent)
            if (p.Exists && (p.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装位置不能包含目录联接或符号链接。");
        string marker = Path.Combine(home.FullName, ".yeguo-install");
        if (home.Exists && home.EnumerateFileSystemInfos().Any(x => (x.Attributes & FileAttributes.ReparsePoint) != 0))
            throw new IOException("安装位置含有目录联接或符号链接。");
        if (home.Exists && home.EnumerateFileSystemInfos().Any() &&
            (!File.Exists(marker) || File.ReadAllText(marker) != "YeGuoP/1"))
            throw new IOException("请选择空目录或已有 YeGuo P 安装目录，避免覆盖其他文件。");
        string app = Path.Combine(home.FullName, "App");
        if (File.Exists(app))
            throw new IOException("安装目录下存在同名 App 文件，无法覆盖。");
        if (Directory.Exists(app))
        {
            if ((File.GetAttributes(app) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装位置不能包含目录联接或符号链接。");
            if (Directory.EnumerateFileSystemEntries(app).Any())
                hasExistingApp = true;
        }
        return home.FullName;
    }

    private static void StopProcessesForUpgrade()
    {
        foreach (string name in new[] { "YeGuo.P", "YeGuo.Cef84", "YeGuo P" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }
        Thread.Sleep(350);
    }

    private static void RemoveExistingAppDir(string appDir)
    {
        for (int i = 0; i < 6; i++)
        {
            if (!Directory.Exists(appDir)) return;
            try
            {
                Directory.Delete(appDir, true);
                return;
            }
            catch
            {
                Thread.Sleep(400);
            }
        }
        if (Directory.Exists(appDir))
            throw new IOException("无法清理旧版 App 目录，请先手动退出 YeGuo P 后重试。");
    }

    private static void Install(string root, bool overwriteExisting)
    {
        Directory.CreateDirectory(root);
        if (overwriteExisting)
        {
            StopProcessesForUpgrade();
            RemoveExistingAppDir(Path.Combine(root, "App"));
        }
        string work = Directory.CreateDirectory(Path.Combine(root, ".setup-" + Guid.NewGuid().ToString("N"))).FullName;
        string file = Path.Combine(work, "Setup.exe");
        try
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                input.CopyTo(output);
            var marker = Path.Combine(root, ".yeguo-install");
            if (!File.Exists(marker))
                using (var writer = new StreamWriter(new FileStream(marker, FileMode.CreateNew, FileAccess.Write)))
                    writer.Write("YeGuoP/1");
            var log = Path.Combine(work, "setup.log");
            var start = new ProcessStartInfo(file, "--silent --log \"" + log + "\" --installto \"" + Path.Combine(root, "App") + "\"")
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
            start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = work;
            using (var child = Process.Start(start))
            {
                child.WaitForExit();
                if (child.ExitCode != 0 || !File.Exists(Path.Combine(root, "App", "current", "YeGuo.P.exe"))) throw new IOException("安装未完成，请检查安装位置和可用空间。");
            }
            CreateRootShortcut(root);
            RegisterCustomUninstaller(root);
        }
        finally
        {
            try { File.Delete(file); File.Delete(Path.Combine(work, "setup.log")); Directory.Delete(work); } catch (IOException) { }
        }
        // Launch YeGuo P only after installation, shortcuts, uninstaller registration, and temp cleanup are 100% finished
        try
        {
            string launcher = Path.Combine(root, "App", "YeGuo P.exe");
            if (!File.Exists(launcher)) launcher = Path.Combine(root, "App", "current", "YeGuo.P.exe");
            if (File.Exists(launcher))
            {
                Process.Start(new ProcessStartInfo(launcher)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(launcher)
                });
            }
        }
        catch { }
    }

    private static void CreateRootShortcut(string root)
    {
        try
        {
            string target = Path.Combine(root, "App", "YeGuo P.exe");
            if (!File.Exists(target)) target = Path.Combine(root, "App", "current", "YeGuo.P.exe");
            string linkPath = Path.Combine(root, "YeGuo P.lnk");
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(target) });
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { target + ",0" });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "YeGuo P" });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        catch { }
    }

    private static void RegisterCustomUninstaller(string root)
    {
        try
        {
            string uninstaller = Path.Combine(root, "App", "current", "YeGuo.Uninstall.exe");
            if (!File.Exists(uninstaller)) return;
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\YeGuoP", true))
            {
                if (key == null) return;
                string cmd = "\"" + uninstaller + "\" --uninstall \"" + root + "\"";
                key.SetValue("UninstallString", cmd, RegistryValueKind.String);
                key.SetValue("InstallLocation", root, RegistryValueKind.String);
            }
        }
        catch { }
    }
}
#endif
