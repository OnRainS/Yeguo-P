using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows;

namespace YeGuo.Light.Desktop
{
    internal static class Program
    {
        // Scope single-instance activation to the installed application directory.
        // Debug and Release must never activate each other's older running window.
        private static string InstanceSuffix()
        {
            var path = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path))).Replace("-", "").Substring(0, 20);
        }
        private static string SingleInstanceMutex => @"Local\YeGuo.Light.Desktop.Primary." + InstanceSuffix();
        private static string ActivationEvent => @"Local\YeGuo.Light.Desktop.Activate." + InstanceSuffix();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int RunBundledCefSubprocess()
        {
            return CefSharp.Cef.ExecuteProcess();
        }

        [STAThread]
        private static void Main(string[] args)
        {
            var baseDir = LightPaths.ComponentDirectory;
            var cefDir = Path.Combine(baseDir, "Assets", "CefSharp");
            if (Directory.Exists(cefDir))
            {
                SetDllDirectory(cefDir);
                AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
                {
                    try
                    {
                        var name = new AssemblyName(e.Name).Name;
                        if (string.Equals(name, "YeGuo.Light.Desktop", StringComparison.OrdinalIgnoreCase)) return Assembly.GetExecutingAssembly();
                        var file = Path.Combine(baseDir, name + ".dll");
                        if (!File.Exists(file)) file = Path.Combine(cefDir, name + ".dll");
                        return File.Exists(file) ? Assembly.LoadFrom(file) : null;
                    }
                    catch { return null; }
                };
            }

            // CEF starts this executable again for renderer/GPU/plugin processes.
            // Dispatch before WPF or any Light protocol/session is constructed.
            if (Array.Exists(args ?? new string[0], arg => arg != null &&
                arg.StartsWith("--type=", StringComparison.OrdinalIgnoreCase)))
            {
                var helper = Path.Combine(baseDir, "Assets", "Helpers", "Yeguo.EmptyExe.exe");
                if (!File.Exists(helper)) helper = Path.Combine(baseDir, "Runtime", "Helpers", "Yeguo.EmptyExe.exe");
                if (File.Exists(helper)) Environment.SetEnvironmentVariable("ComSpec", helper);
                Environment.ExitCode = RunBundledCefSubprocess();
                return;
            }

            // CEF child processes are handled above; only the interactive launcher is single-instance.
            bool isFirst;
            using (var mutex = new Mutex(true, SingleInstanceMutex, out isFirst))
            {
                if (!isFirst)
                {
                    try
                    {
                        using (var signal = EventWaitHandle.OpenExisting(ActivationEvent)) signal.Set();
                    }
                    catch (WaitHandleCannotBeOpenedException) { }
                    return;
                }
                try { LightPaths.Initialize(); }
                catch (Exception ex) { MessageBox.Show("无法打开用户数据目录。请检查位置和权限。\n" + ex.GetBaseException().Message, "YeGuo Light"); return; }
                using (var activation = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEvent))
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var channel = Array.Find(args ?? new string[0], arg => arg != null && arg.StartsWith("--channel=", StringComparison.OrdinalIgnoreCase));
                    var embedded = Array.Exists(args ?? new string[0], arg => string.Equals(arg, "--embedded", StringComparison.OrdinalIgnoreCase));
                    MainWindow window; try { window = new MainWindow(channel == null ? null : channel.Substring("--channel=".Length), embedded); } catch(Exception ex) { File.WriteAllText(Path.Combine(LightPaths.Logs,"light-startup-error.log"),ex.ToString()); return; }
                    var listener = new Thread(() =>
                    {
                        while (true)
                        {
                            activation.WaitOne();
                            if (!window.Dispatcher.HasShutdownStarted)
                            {
                                window.Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (!window.IsVisible) window.Show();
                                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                                    window.Activate();
                                    window.Topmost = true;
                                    window.Topmost = false;
                                    window.Focus();
                                }));
                            }
                        }
                    }) { IsBackground = true, Name = "YeGuo Light activation listener" };
                    listener.Start();
                    app.Run(window);
                }
            }        }
    }
}
