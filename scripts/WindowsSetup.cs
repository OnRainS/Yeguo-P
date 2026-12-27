// Bootstrap only. Velopack owns application registration, updates and uninstall.
// Built separately with the Windows .NET Framework compiler by scripts/pack-release.ps1.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Setup : Form
{
    private readonly TextBox location = new TextBox();
    private readonly Button browse = new Button();
    private readonly Button install = new Button();
    private readonly Label status = new Label();
    private bool busy;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Setup());
    }

    private Setup()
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
        Controls.Add(new Label { Text = "程序、个人数据和缓存都保存在这里。卸载时保留用户数据。",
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
        status.Text = "以后由应用自动更新，无需再次运行安装程序。";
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
        busy = true;
        location.Enabled = browse.Enabled = install.Enabled = false;
        status.Text = "正在安装，请稍候…";
        string path = location.Text.Trim();
        try
        {
            await Task.Run(() => Install(path));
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

    internal static string Validate(string path)
    {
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
            throw new IOException("请选择空目录，避免覆盖已有文件。");
        string app = Path.Combine(home.FullName, "App");
        if (File.Exists(app) || (Directory.Exists(app) &&
            ((File.GetAttributes(app) & FileAttributes.ReparsePoint) != 0 || Directory.EnumerateFileSystemEntries(app).Any())))
            throw new IOException("此位置已有程序。请在应用内更新，或先从 Windows 卸载旧程序。");
        return home.FullName;
    }

    private static void Install(string path)
    {
        string root = Validate(path);
        Directory.CreateDirectory(root);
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
            var start = new ProcessStartInfo(file, "--log \"" + log + "\" " + "--installto \"" + Path.Combine(root, "App") + "\"")
                { UseShellExecute = false, WorkingDirectory = root };
            start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = work;
            using (var child = Process.Start(start))
            {
                child.WaitForExit();
                if (child.ExitCode != 0 || !File.Exists(Path.Combine(root, "App", "current", "YeGuo.P.exe"))) throw new IOException("安装未完成，请检查安装位置和可用空间。");
            }
            CreateRootShortcut(root);
        }
        finally
        {
            try { File.Delete(file); File.Delete(Path.Combine(work, "setup.log")); Directory.Delete(work); } catch (IOException) { }
        }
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
}
