using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

namespace YeGuo.Light.Desktop
{
    internal static class Program
    {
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
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var cefDir = Path.Combine(baseDir, "Assets", "CefSharp");
            if (Directory.Exists(cefDir))
            {
                SetDllDirectory(cefDir);
                AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
                {
                    try
                    {
                        var name = new AssemblyName(e.Name).Name;
                        var file = Path.Combine(cefDir, name + ".dll");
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

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Run(new MainWindow());
        }
    }
}
