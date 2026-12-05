using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace YeGuo.UI.Prototype;

// A tiny native window is available before Avalonia, fonts and drawing resources
// initialize. Its own message loop remains responsive while the main STA loads.
internal static class StartupProgress
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly object Sync = new();
    private static string message = "正在启动…";
    private static int percent;
    private static IntPtr window, title, bar;
    private static uint threadId;
    private static bool completed;
    private static bool loggingReady;
    private static Thread? worker;
    private static readonly WndProc Callback = WindowProc;
    private const uint WM_UPDATE = 0x8001, WM_FINISH = 0x8002;
    private const string ClassName = "YeGuoStartupProgress";
    private static string LogPath => Path.Combine(ResourcePaths.Logs, "startup-timing.log");

    public static void Begin()
    {
        Mark("process entry");
        if (!OperatingSystem.IsWindows()) return;
        worker = new Thread(Run) { IsBackground = true, Name = "YeGuo startup progress" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public static void Report(int value, string status)
    {
        IntPtr handle;
        lock (Sync)
        {
            if (completed) return;
            percent = Math.Clamp(value, 0, 100);
            message = status;
            handle = window;
        }
        Mark(status);
        if (handle != IntPtr.Zero) PostMessage(handle, WM_UPDATE, IntPtr.Zero, IntPtr.Zero);
    }

    public static void EnableLogging() { loggingReady = true; Mark("data location ready"); }

    public static void Mark(string stage)
    {
        if (!loggingReady) return;
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"{DateTime.Now:O} PID={Environment.ProcessId} {Clock.ElapsedMilliseconds}ms {stage}{Environment.NewLine}");
            }
        }
        catch { /* diagnostics should never prevent startup */ }
    }

    public static void Complete()
    {
        IntPtr handle;
        uint id;
        lock (Sync) { completed = true; handle = window; id = threadId; }
        if (handle != IntPtr.Zero) PostMessage(handle, WM_FINISH, IntPtr.Zero, IntPtr.Zero);
        else if (id != 0) PostThreadMessage(id, 0x0012, IntPtr.Zero, IntPtr.Zero);
    }

    private static void Run()
    {
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            var module = GetModuleHandle(null);
            var wc = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(), Instance = module,
                WndProc = Marshal.GetFunctionPointerForDelegate(Callback),
                ClassName = ClassName, Cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)),
                Background = new IntPtr(6)
            };
            if (RegisterClassEx(ref wc) == 0) return;
            var controls = new CommonControls { Size = 8, Classes = 0x20 };
            InitCommonControlsEx(ref controls);
            lock (Sync) { threadId = GetCurrentThreadId(); if (completed) return; }
            // Keep the native splash small and centered; no external process.
            int width = 400, height = 152;
            hwnd = CreateWindowEx(0x00040000, ClassName, "YeGuo P · 正在启动",
                0x00C80000, (GetSystemMetrics(0) - width) / 2, (GetSystemMetrics(1) - height) / 2,
                width, height, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return;
            var heading = CreateWindowEx(0, "STATIC", "YeGuo P", 0x50000000,
                16, 16, 352, 24, hwnd, IntPtr.Zero, module, IntPtr.Zero);
            title = CreateWindowEx(0, "STATIC", "", 0x50000000,
                16, 48, 352, 32, hwnd, IntPtr.Zero, module, IntPtr.Zero);
            bar = CreateWindowEx(0, "msctls_progress32", "", 0x50000000,
                16, 88, 352, 12, hwnd, IntPtr.Zero, module, IntPtr.Zero);
            IntPtr font = GetStockObject(17);
            foreach (var control in new[] { heading, title })
                SendMessage(control, 0x0030, font, new IntPtr(1));
            lock (Sync) { if (completed) return; window = hwnd; }
            RefreshProgress();
            ShowWindow(hwnd, 5);
            UpdateWindow(hwnd);
            Mark("preload window visible");
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            { TranslateMessage(ref msg); DispatchMessage(ref msg); }
        }
        catch (Exception ex) { Mark("preload window unavailable: " + ex.Message); }
        finally
        {
            if (hwnd != IntPtr.Zero && IsWindow(hwnd)) DestroyWindow(hwnd);
            lock (Sync) { window = IntPtr.Zero; threadId = 0; }
        }
    }

    private static void RefreshProgress()
    {
        string text; int value;
        lock (Sync) { text = message; value = percent; }
        if (title != IntPtr.Zero) SetWindowText(title, text);
        if (bar != IntPtr.Zero) SendMessage(bar, 0x0402, new IntPtr(value), IntPtr.Zero);
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp)
    {
        if (msg == WM_UPDATE) { RefreshProgress(); return IntPtr.Zero; }
        if (msg == WM_FINISH) { DestroyWindow(hwnd); return IntPtr.Zero; }
        if (msg == 0x0010) // User explicitly closes the startup window.
        {
            lock (Sync) { if (!completed) Environment.Exit(0); }
            DestroyWindow(hwnd); return IntPtr.Zero;
        }
        if (msg == 0x0002) { PostQuitMessage(0); return IntPtr.Zero; }
        return DefWindowProc(hwnd, msg, wp, lp);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size, Style; public IntPtr WndProc; public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName, ClassName; public IntPtr SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct CommonControls { public uint Size, Classes; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Hwnd; public uint Msg; public IntPtr WParam, LParam; public uint Time; public int X, Y; public uint Private; }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WindowClass wc);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint ex, string cls, string text, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursor);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool UpdateWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetMessage(out Message msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message msg);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref Message msg);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool PostThreadMessage(uint thread, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool SetWindowText(IntPtr h, string text);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int index);
    [DllImport("comctl32.dll")] private static extern bool InitCommonControlsEx(ref CommonControls controls);
}
