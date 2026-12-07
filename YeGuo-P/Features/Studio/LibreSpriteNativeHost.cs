using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;

// Hosts only the LibreSprite process started for this YeGuo work session.
// Explicit detach may preserve a standalone editor, but normal YeGuo shutdown owns
// the process lifecycle and closes it after the project has been saved.
internal sealed class LibreSpriteNativeHost : NativeControlHost
{
    private IntPtr _container, _editor;
    private IntPtr _originalContainerProc, _originalEditorProc;
    private WindowProc? _containerProc, _editorProc;
    private volatile bool _editorRoutingActive;
    private string? _logPath;
    private string? _sessionDirectory;
    private void Log(string message)
    {
        try { if (_logPath != null) System.IO.File.AppendAllText(_logPath, DateTime.Now.ToString("O") + " " + message + Environment.NewLine); }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private int _style, _extendedStyle;
    private Process? _process;
    private IntPtr _nativeModule, _nativeDepsCookie;
    private NativeRunEditor? _nativeRunEditor;
    private NativeGetWindowHandle? _nativeGetWindowHandle;
    private NativeRequestClose? _nativeRequestClose;
    private Task<int>? _nativeRunTask;
    private bool _nativeExitNotified;
    private bool _ownedShutdown;
    private bool _detachedStandalone;
    public bool CanDeleteSessionDirectory => !_detachedStandalone && !HasRunningEditor;
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private int _width, _height;
    public bool HasRunningEditor => _process is { HasExited: false } || (_nativeModule != IntPtr.Zero && _nativeRunTask is { IsCompleted: false });
    public bool IsEmbedded => _editor != IntPtr.Zero && GetParent(_editor) == _container;
    public event Action? EditorExited;
    public event Action<string[]>? FilesDropped;
    // Fired only after the embedded SDL child actually changes client dimensions.
    public event Action? EditorResized;
    // Handles F11 while the embedded native canvas, rather than Avalonia, has keyboard focus.
    public event Action? AdvancedModeShortcutRequested;
    public Action? Detaching { get; set; }
    public Func<bool>? CanFocusEditor { get; set; }
    public LibreSpriteNativeHost()
    {
        _resize.Tick += (_, _) => {
            if (_nativeModule != IntPtr.Zero) {
                if (_nativeRunTask is { IsCompleted: true }) {
                    _resize.Stop(); RestoreNativeEditorKeyboardRouting(); _editor = IntPtr.Zero;
                    UnloadNativeModule();
                    NotifyEditorExited();
                    return;
                }
                ResizeEditor();
                return;
            }
            if (_process == null) return;
            if (_process.HasExited) {
                _resize.Stop(); _editor = IntPtr.Zero;
                _process.Dispose(); _process = null;
                NotifyEditorExited();
                return;
            }
            ResizeEditor();
        };
    }
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = base.CreateNativeControlCore(parent);
        _container = handle.Handle;
        _containerProc = ContainerWindowProc;
        _originalContainerProc = SetWindowLongPtr(_container, -4, Marshal.GetFunctionPointerForDelegate(_containerProc));
        DragAcceptFiles(_container, true);
        return handle;
    }
    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Detach();
        if (_originalContainerProc != IntPtr.Zero && _container != IntPtr.Zero)
            SetWindowLongPtr(_container, -4, _originalContainerProc);
        _container = IntPtr.Zero; _originalContainerProc = IntPtr.Zero;
        base.DestroyNativeControlCore(control);
        _containerProc = null;
    }
    public async Task StartAsync(string executable, string project, string? sessionDirectory = null)
    {
        // A completed loop can be reclaimed even if its timer has not yet ticked.
        if (_nativeModule != IntPtr.Zero && _nativeRunTask is { IsCompleted: true })
        {
            RestoreNativeEditorKeyboardRouting();
            _editor = IntPtr.Zero;
            UnloadNativeModule();
            CleanupOwnedSessionDirectory();
        }
        if (HasRunningEditor || _nativeModule != IntPtr.Zero)
            throw new InvalidOperationException("绘图内核仍在退出，请稍候再打开。");
        _ownedShutdown = false;
        _deferSessionCleanup = false;
        _sessionDirectory = sessionDirectory == null ? null : System.IO.Path.GetFullPath(sessionDirectory);
        _nativeExitNotified = false;
        _detachedStandalone = false;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("内嵌绘图目前支持 Windows。");
        if (Environment.GetEnvironmentVariable("YEGUO_FORCE_EXTERNAL_EDITOR") != "1")
        {
            await StartNativeAsync(executable, project, sessionDirectory);
            return;
        }
        for (int i = 0; i < 100; i++)
        {
            if (_container != IntPtr.Zero && GetClientRect(_container, out var available) &&
                available.Right > 100 && available.Bottom > 100) break;
            await Task.Delay(50);
        }
        if (_container == IntPtr.Zero) throw new InvalidOperationException("绘图区域还没有准备好。");
        _logPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(executable)!, "embedded-editor.log");
        Log($"start parent=0x{_container:X} parentDpi={GetWindowDpiAwarenessContext(_container)} project={project}");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false,
            WorkingDirectory = System.IO.Path.GetDirectoryName(executable)!, WindowStyle = ProcessWindowStyle.Hidden };
        start.Environment["SDL_WINDOWS_DPI_AWARENESS"] = "permonitorv2";
        if (sessionDirectory != null) start.Environment["YEGUO_SESSION_DIR"] = sessionDirectory;
        start.ArgumentList.Add(project);
        _process = Process.Start(start) ?? throw new InvalidOperationException("LibreSprite 启动失败。");
        if (sessionDirectory != null)
            ResourcePaths.WriteEmbeddedSessionProcess(sessionDirectory, "editor.pid", _process.Id);
        var process = _process;
        IntPtr readyCandidate = IntPtr.Zero;
        DateTime readySince = DateTime.MinValue;
        string expectedTitle = System.IO.Path.GetFileName(project) + " - ";
        for (int i = 0; i < 300 && !process.HasExited; i++)
        {
            if (_container == IntPtr.Zero) return;
            IntPtr candidate = IntPtr.Zero;
            EnumWindows((hwnd, _) => {
                GetWindowThreadProcessId(hwnd, out uint id);
                if (id != process.Id) return true;
                var name = new StringBuilder(128); GetClassName(hwnd, name, name.Capacity);
                if (!name.ToString().Equals("SDL_app", StringComparison.Ordinal)) return true;
                var caption = new StringBuilder(1024); GetWindowText(hwnd, caption, caption.Capacity);
                string text = caption.ToString();
                // SDL creates and destroys an untitled probe window during startup.
                // A document title is assigned only after LibreSprite loads the ASE.
                if (!text.StartsWith(expectedTitle, StringComparison.OrdinalIgnoreCase) ||
                    !text.Contains("LibreSprite", StringComparison.OrdinalIgnoreCase)) return true;
                candidate = hwnd;
                return false;
            }, IntPtr.Zero);
            if (candidate == IntPtr.Zero || candidate != readyCandidate)
            {
                readyCandidate = candidate; readySince = DateTime.UtcNow;
                await Task.Delay(100); continue;
            }
            if ((DateTime.UtcNow - readySince).TotalMilliseconds < 300)
            {
                await Task.Delay(100); continue;
            }
            if (candidate != IntPtr.Zero && IsWindow(candidate))
            {
                _editor = candidate;
                var title = new StringBuilder(512); GetWindowText(_editor, title, title.Capacity);
                var className = new StringBuilder(128); GetClassName(_editor, className, className.Capacity);
                Log($"candidate pid={process.Id} hwnd=0x{_editor:X} class={className} title={title} dpi={GetWindowDpiAwarenessContext(_editor)}");
                _style = GetWindowLong(_editor, -16); _extendedStyle = GetWindowLong(_editor, -20);
                ShowWindow(_editor, 9); // undo remembered maximization before reparenting
                SetWindowLong(_editor, -16, (_style & unchecked((int)~0x80CF0000u)) | 0x50000000);
                SetWindowLong(_editor, -20, _extendedStyle & ~0x00040000);
                Marshal.SetLastPInvokeError(0);
                var oldParent = SetParent(_editor, _container);
                int parentError = Marshal.GetLastWin32Error();
                Log($"SetParent result=0x{oldParent:X} error={parentError} actualParent=0x{GetParent(_editor):X}");
                if (GetParent(_editor) != _container)
                {
                    // The handle can disappear between discovery and reparenting.
                    // Retry discovery instead of touching or claiming to preserve a dead window.
                    if (parentError == 1400 || !IsWindow(_editor))
                    {
                        _editor = IntPtr.Zero; readyCandidate = IntPtr.Zero;
                        await Task.Delay(100); continue;
                    }
                    int error = parentError; Detach();
                    throw new Win32Exception(error, $"无法嵌入 LibreSprite（Windows 错误 {error}），编辑器已切为独立窗口。");
                }
                SetWindowPos(_editor, IntPtr.Zero, 0, 0, 0, 0, 0x0037);
                InstallNativeEditorKeyboardRouting();
                _width = _height = -1; ResizeEditor(); ShowWindow(_editor, 5);
                Log($"attached pid={process.Id} hwnd=0x{_editor:X} size={_width}x{_height}");
                _resize.Start(); FocusEditor(); return;
            }
            await Task.Delay(100);
        }
        bool exitedBeforeReady = process.HasExited;
        int earlyExitCode = exitedBeforeReady ? process.ExitCode : -1;
        if (HasRunningEditor) _resize.Start();
        else {
            process.Dispose();
            if (ReferenceEquals(_process, process)) _process = null;
            CleanupOwnedSessionDirectory();
            Log($"editor exited before ready: {earlyExitCode}");
        }
        throw new InvalidOperationException(exitedBeforeReady
            ? $"LibreSprite 在模板加载前退出（退出码 {earlyExitCode}）。可重新打开，工程文件未被修改。"
            : "LibreSprite 还未加载完模板。请稍后重试；启动日志已保存在绘图工作目录。");
    }
    private async Task StartNativeAsync(string executable, string project, string? sessionDirectory)
    {
        if (_nativeModule != IntPtr.Zero)
            throw new InvalidOperationException("原生绘图内核已经启动。");

        for (int i = 0; i < 100; i++)
        {
            if (_container != IntPtr.Zero && GetClientRect(_container, out var available) &&
                available.Right > 100 && available.Bottom > 100) break;
            await Task.Delay(50);
        }
        if (_container == IntPtr.Zero) throw new InvalidOperationException("绘图区域还没有准备好。");

        string runtimeDirectory = System.IO.Path.GetDirectoryName(executable)!;
        string depsDirectory = System.IO.Path.Combine(runtimeDirectory, "InProcessDeps");
        string modulePath = System.IO.Path.Combine(depsDirectory, "yeguo-editor-host.dll");
        if (!System.IO.File.Exists(modulePath))
            throw new FileNotFoundException("找不到 YeGuo 原生绘图内核。", modulePath);

        ResourcePaths.Ensure();
        System.IO.Directory.CreateDirectory(ResourcePaths.Logs);
        _logPath = System.IO.Path.Combine(ResourcePaths.Logs, "embedded-editor.log");
        Log($"native start parent=0x{_container:X} project={project} module={modulePath}");
        try
        {
            // Load native dependencies only from the version-matched in-process set.
            // The root runtime contains legacy DLLs (including a different SDL2 build).
            _nativeDepsCookie = AddDllDirectory(depsDirectory);
            if (_nativeDepsCookie == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法注册原生依赖目录。");

            _nativeModule = LoadLibraryEx(modulePath, IntPtr.Zero, 0x1500);
            if (_nativeModule == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法加载 YeGuo 原生绘图内核。");

            IntPtr runAddress = GetProcAddress(_nativeModule, "yeguo_run_editor");
            IntPtr windowAddress = GetProcAddress(_nativeModule, "yeguo_get_window_handle");
            IntPtr closeAddress = GetProcAddress(_nativeModule, "yeguo_request_close");
            if (runAddress == IntPtr.Zero || windowAddress == IntPtr.Zero || closeAddress == IntPtr.Zero)
                throw new EntryPointNotFoundException("原生绘图内核缺少必要的启动、窗口或关闭接口。");

            _nativeRunEditor = Marshal.GetDelegateForFunctionPointer<NativeRunEditor>(runAddress);
            _nativeGetWindowHandle = Marshal.GetDelegateForFunctionPointer<NativeGetWindowHandle>(windowAddress);
            _nativeRequestClose = Marshal.GetDelegateForFunctionPointer<NativeRequestClose>(closeAddress);
            _nativeExitNotified = false;

            string session = sessionDirectory ?? System.IO.Path.Combine(ResourcePaths.EmbeddedSessions, Guid.NewGuid().ToString("N"));
            _sessionDirectory = System.IO.Path.GetFullPath(session);
            System.IO.Directory.CreateDirectory(session);
            ResourcePaths.WriteEmbeddedSessionProcess(session, "editor.pid", Environment.ProcessId);
            NativeRunEditor runEditor = _nativeRunEditor;
            // Supply the existing Avalonia child HWND before SDL creates its window.
            IntPtr parentWindow = _container;
            var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            _nativeRunTask = completion.Task;
            var editorThread = new Thread(() =>
            {
                try { completion.TrySetResult(runEditor(project, session, executable, parentWindow)); }
                catch (Exception ex) { completion.TrySetException(ex); }
            }) { IsBackground = true, Name = "YeGuo native editor" };
            try { editorThread.Start(); }
            catch (Exception ex) { completion.TrySetException(ex); throw; }

            IntPtr readyCandidate = IntPtr.Zero;
            DateTime readySince = DateTime.MinValue;
            for (int i = 0; i < 300; i++)
            {
                if (_nativeRunTask.IsCompleted)
                {
                    int result;
                    try { result = await _nativeRunTask; }
                    catch (Exception ex) { Log($"native editor failed: {ex}"); throw new InvalidOperationException("原生绘图内核启动失败，请查看 embedded-editor.log。", ex); }
                    throw new InvalidOperationException($"原生绘图内核在创建窗口前退出（退出码 {result}）。请查看 embedded-editor.log。");
                }

                // A native SDL child is not returned by EnumWindows. Ask the in-process
                // engine for its HWND directly, then confirm that the document is ready.
                IntPtr candidate = _nativeGetWindowHandle?.Invoke() ?? IntPtr.Zero;
                if (candidate != IntPtr.Zero && IsWindow(candidate))
                {
                    GetWindowThreadProcessId(candidate, out uint nativeProcessId);
                    var name = new StringBuilder(128);
                    GetClassName(candidate, name, name.Capacity);
                    var caption = new StringBuilder(1024);
                    GetWindowText(candidate, caption, caption.Capacity);
                    string expectedTitle = System.IO.Path.GetFileName(project) + " - ";
                    if (nativeProcessId != Environment.ProcessId ||
                        !name.ToString().Equals("SDL_app", StringComparison.Ordinal) ||
                        !caption.ToString().StartsWith(expectedTitle, StringComparison.OrdinalIgnoreCase) ||
                        !caption.ToString().Contains("LibreSprite", StringComparison.OrdinalIgnoreCase))
                        candidate = IntPtr.Zero;
                }
                if (candidate == IntPtr.Zero || !IsWindow(candidate))
                {
                    readyCandidate = IntPtr.Zero;
                    await Task.Delay(100);
                    continue;
                }
                if (candidate != readyCandidate)
                {
                    readyCandidate = candidate;
                    readySince = DateTime.UtcNow;
                    await Task.Delay(100);
                    continue;
                }
                if ((DateTime.UtcNow - readySince).TotalMilliseconds < 300)
                {
                    await Task.Delay(100);
                    continue;
                }

                _editor = candidate;
                var title = new StringBuilder(512); GetWindowText(_editor, title, title.Capacity);
                var className = new StringBuilder(128); GetClassName(_editor, className, className.Capacity);
                Log($"native candidate hwnd=0x{_editor:X} class={className} title={title} dpi={GetWindowDpiAwarenessContext(_editor)}");
                bool bornEmbedded = GetParent(_editor) == _container;
                _style = GetWindowLong(_editor, -16);
                _extendedStyle = GetWindowLong(_editor, -20);
                if (bornEmbedded)
                {
                    // Retain a valid top-level style for the existing emergency
                    // detach/preserve-unsaved-document path.
                    _style = (_style & ~0x40000000) | 0x00CF0000;
                    _extendedStyle |= 0x00040000;
                    Log("SDL window was parented during native creation");
                }
                // Only reveal the embedded SDL child after SetParent succeeds.
                ShowWindow(_editor, 0);
                SetWindowLong(_editor, -16, (_style & unchecked((int)~0x80CF0000u)) | 0x50000000);
                SetWindowLong(_editor, -20, _extendedStyle & ~0x00040000);
                Marshal.SetLastPInvokeError(0);
                // The normal in-process path already has the correct parent.
                // SetParent is only a compatibility fallback for older native builds.
                IntPtr oldParent = bornEmbedded ? _container : SetParent(_editor, _container);
                int parentError = bornEmbedded ? 0 : Marshal.GetLastWin32Error();
                if (GetParent(_editor) != _container)
                {
                    Log($"native SetParent failed old=0x{oldParent:X} error={parentError} actual=0x{GetParent(_editor):X}");
                    if (IsWindow(_editor))
                    {
                        SetParent(_editor, IntPtr.Zero);
                        SetWindowLong(_editor, -16, _style);
                        SetWindowLong(_editor, -20, _extendedStyle);
                        SetWindowPos(_editor, IntPtr.Zero, 80, 80, 1120, 720, 0x0034);
                        ShowWindow(_editor, 5);
                    }
                    _resize.Start();
                    throw new Win32Exception(parentError, "原生绘图窗口启动了，但无法嵌入 YeGuo。");
                }

                SetWindowPos(_editor, IntPtr.Zero, 0, 0, 0, 0, 0x0037);
                InstallNativeEditorKeyboardRouting();
                _width = _height = -1;
                ResizeEditor();
                ShowWindow(_editor, 5);
                Log($"native attached hwnd=0x{_editor:X} size={_width}x{_height}");
                _resize.Start();
                FocusEditor();
                return;
            }

            Log("native editor readiness timeout");
            _nativeRequestClose?.Invoke();
            if (_nativeRunTask != null)
                await Task.WhenAny(_nativeRunTask, Task.Delay(2500));
            if (_nativeRunTask is { IsCompleted: false }) _resize.Start();
            throw new TimeoutException("原生绘图内核未能及时创建窗口。请查看 embedded-editor.log。");
        }
        catch
        {
            if (_nativeRunTask == null || _nativeRunTask.IsCompleted) {
                UnloadNativeModule();
                CleanupOwnedSessionDirectory();
            }
            else _resize.Start(); // Keep observing a partially started editor until it exits.
            throw;
        }
    }

    private void CleanupOwnedSessionDirectory()
    {
        string? directory = _sessionDirectory;
        _sessionDirectory = null;
        if (directory != null && _deferSessionCleanup)
        {
            // The editor has exited. Leave its PID-marked temporary files for
            // the existing background cleanup on the next startup.
            Log("completed bridge cleanup deferred to next startup");
            return;
        }
        if (ResourcePaths.TryDeleteEmbeddedSession(directory))
            Log("removed completed bridge session directory");
    }

    private void NotifyEditorExited()
    {
        if (_nativeExitNotified) return;
        _nativeExitNotified = true;
        CleanupOwnedSessionDirectory();
        EditorExited?.Invoke();
    }

    private void UnloadNativeModule()
    {
        if (_nativeRunTask is { IsCompleted: false })
        {
            Log("native module unload deferred while editor loop is active");
            return;
        }
        _nativeRunEditor = null;
        _nativeGetWindowHandle = null;
        _nativeRequestClose = null;
        if (_nativeModule != IntPtr.Zero)
        {
            FreeLibrary(_nativeModule);
            _nativeModule = IntPtr.Zero;
        }
        if (_nativeDepsCookie != IntPtr.Zero)
        {
            RemoveDllDirectory(_nativeDepsCookie);
            _nativeDepsCookie = IntPtr.Zero;
        }
        // The native window thread has exited; no callback can still execute.
        _editorRoutingActive = false;
        _originalEditorProc = IntPtr.Zero;
        _editorProc = null;
        _nativeRunTask = null;
    }

    private void InstallNativeEditorKeyboardRouting()
    {
        if (_nativeModule == IntPtr.Zero || _editor == IntPtr.Zero || !IsWindow(_editor) || _editorProc != null) return;
        IntPtr previous = GetWindowLongPtr(_editor, -4);
        if (previous == IntPtr.Zero) { Log("F11 routing could not read the native canvas window procedure"); return; }

        // Capture the previous procedure in the callback itself. A callback already
        // executing on SDL's thread must never read a cleared mutable pointer.
        _originalEditorProc = previous;
        _editorRoutingActive = true;
        _editorProc = (hwnd, message, wparam, lparam) =>
        {
            if (_editorRoutingActive && message == 0x0233) { ReceiveNativeFileDrop(wparam); return IntPtr.Zero; }
            if (_editorRoutingActive && (message == 0x0100 || message == 0x0104) && wparam.ToInt32() == 0x7A)
            {
                if ((lparam.ToInt64() & (1L << 30)) == 0)
                    Dispatcher.UIThread.Post(() => { if (_editorRoutingActive) AdvancedModeShortcutRequested?.Invoke(); });

                return IntPtr.Zero;
            }
            return CallWindowProc(previous, hwnd, message, wparam, lparam);
        };
        Marshal.SetLastPInvokeError(0);
        SetWindowLongPtr(_editor, -4, Marshal.GetFunctionPointerForDelegate(_editorProc));
        if (Marshal.GetLastPInvokeError() != 0)
        {
            _editorRoutingActive = false;
            Log("F11 routing could not attach to the native canvas window procedure");
            return;
        }
        DragAcceptFiles(_editor, true);
        Log("F11 and file-drop routing attached to native canvas");
    }

    private void RestoreNativeEditorKeyboardRouting()
    {
        _editorRoutingActive = false;
        if (_editorProc != null && _originalEditorProc != IntPtr.Zero &&
            _editor != IntPtr.Zero && IsWindow(_editor) &&
            GetWindowLongPtr(_editor, -4) == Marshal.GetFunctionPointerForDelegate(_editorProc))
        {
            Marshal.SetLastPInvokeError(0);
            SetWindowLongPtr(_editor, -4, _originalEditorProc);
            if (Marshal.GetLastPInvokeError() != 0) Log("F11 routing restoration deferred to editor exit");
        }
        // Keep the delegate and captured previous pointer alive until the native
        // loop exits, even when restoration succeeds or the window disappears.
    }
    private void ReceiveNativeFileDrop(IntPtr handle)
    {
        try {
            uint count = DragQueryFile(handle, 0xFFFFFFFF, null, 0);
            var paths = new System.Collections.Generic.List<string>();
            for (uint i = 0; i < count; i++) {
                uint length = DragQueryFile(handle, i, null, 0);
                if (length == 0) continue;
                var path = new StringBuilder((int)length + 1);
                if (DragQueryFile(handle, i, path, length + 1) != 0) paths.Add(path.ToString());
            }
            if (paths.Count > 0) Dispatcher.UIThread.Post(() => FilesDropped?.Invoke(paths.ToArray()));
        } catch (Exception ex) { Log("File drop failed: " + ex.Message); }
        finally { DragFinish(handle); }
    }
    private IntPtr ContainerWindowProc(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam)
    {
        if (message == 0x0233) { ReceiveNativeFileDrop(wparam); return IntPtr.Zero; }
        // A foreign SDL child does not participate in Avalonia's focus manager.
        // Mouse activation must transfer keyboard focus to its input thread.
        if (message == 0x0007 || (message == 0x0210 &&
            ((wparam.ToInt64() & 0xFFFF) is 0x0201 or 0x0204))) FocusEditor();
        return CallWindowProc(_originalContainerProc, hwnd, message, wparam, lparam);
    }
    public void FocusEditor()
    {
        if (_ownedShutdown || !Dispatcher.UIThread.CheckAccess() || !IsEmbedded || !IsWindow(_editor)) return;
        // A popup owns keyboard focus until dismissed. A transient native
        // container focus notification must not steal it back from the menu.
        if (CanFocusEditor?.Invoke() == false) return;
        uint editorThread = GetWindowThreadProcessId(_editor, out _);
        uint currentThread = GetCurrentThreadId();
        bool attached = editorThread != currentThread && AttachThreadInput(currentThread, editorThread, true);
        try { SetFocus(_editor); }
        finally { if (attached) AttachThreadInput(currentThread, editorThread, false); }
    }
    // Hide the actual child HWND before the last document is destroyed. Do not
    // hide/detach the Avalonia NativeControlHost itself while the engine owns it.
    private bool _deferSessionCleanup;
    public void BeginOwnedShutdown(bool deferSessionCleanup = false)
    {
        _deferSessionCleanup |= deferSessionCleanup && ResourcePaths.Storage.AutoClean;
        if (_ownedShutdown) return;
        _ownedShutdown = true;
        if (_editor != IntPtr.Zero && IsWindow(_editor))
            ShowWindow(_editor, 0);
        Log("owned shutdown: native canvas hidden");
    }

    public void CancelOwnedShutdown()
    {
        if (!_ownedShutdown) return;
        _ownedShutdown = false;
        _deferSessionCleanup = false;
        if (IsEmbedded && IsWindow(_editor))
            ShowWindow(_editor, 5);
        Log("owned shutdown cancelled: native canvas restored");
    }

    public void RequestClose()
    {
        if (_nativeModule != IntPtr.Zero && _nativeRunTask is { IsCompleted: false }) { _nativeRequestClose?.Invoke(); return; }
        if (_editor != IntPtr.Zero) PostMessage(_editor, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }
    private void ResizeEditor()
    {
        if (_container == IntPtr.Zero || _editor == IntPtr.Zero || !GetClientRect(_container, out var rect)) return;
        int width = Math.Max(1, rect.Right - rect.Left), height = Math.Max(1, rect.Bottom - rect.Top);
        if (width == _width && height == _height) return;
        _width = width; _height = height;
        MoveWindow(_editor, 0, 0, width, height, true);
        EditorResized?.Invoke();
    }
    public async Task ShutdownOwnedEditorAsync()
    {
        if (_detachedStandalone) return;
        BeginOwnedShutdown();
        _resize.Stop();
        if (_nativeModule != IntPtr.Zero)
        {
            Task<int>? nativeTask = _nativeRunTask;
            if (nativeTask is { IsCompleted: false })
            {
                _nativeRequestClose?.Invoke();
                await Task.WhenAny(nativeTask, Task.Delay(3000));
                if (!nativeTask.IsCompleted)
                {
                    Log("native editor did not exit after SDL_QUIT; keeping its module loaded and observing exit");
                    _resize.Start();
                    throw new TimeoutException("绘图内核尚未退出，请稍候重试关闭。");
                }
            }
            _resize.Stop();
            RestoreNativeEditorKeyboardRouting();
            _editor = IntPtr.Zero;
            if (nativeTask != null)
            {
                try { await nativeTask; }
                catch (Exception ex) { Log($"native editor shutdown: {ex.Message}"); }
            }
            UnloadNativeModule();
            CleanupOwnedSessionDirectory();
            return;
        }
        Process? process = _process;
        if (process == null) { _editor = IntPtr.Zero; CleanupOwnedSessionDirectory(); return; }
        try
        {
            if (!process.HasExited)
            {
                if (_editor != IntPtr.Zero && IsWindow(_editor)) PostMessage(_editor, 0x0010, IntPtr.Zero, IntPtr.Zero);
                else process.CloseMainWindow();
                // The owning window has already awaited the SaveFile acknowledgement.
                // SDL child windows in this embedded build usually ignore WM_CLOSE;
                // give it a short 250ms grace period before ending the saved editor.
                await Task.Run(() => process.WaitForExit(250));
                if (!process.HasExited)
                {
                    Log($"editor did not exit after close request; terminating owned process pid={process.Id}");
                    process.Kill(entireProcessTree: true);
                    await Task.Run(() => process.WaitForExit(1200));
                }
            }
        }
        finally
        {
            _editor = IntPtr.Zero;
            bool exited = process.HasExited;
            process.Dispose();
            if (ReferenceEquals(_process, process)) _process = null;
            if (exited) CleanupOwnedSessionDirectory();
        }
    }

    public void Detach()
    {
        if (_ownedShutdown)
        {
            // A normal last-document/owner shutdown is never an emergency
            // standalone detach. In particular do not reparent and ShowWindow.
            RestoreNativeEditorKeyboardRouting();
            if (_editor != IntPtr.Zero && IsWindow(_editor))
                ShowWindow(_editor, 0);
            if (HasRunningEditor)
            {
                RequestClose();
                _resize.Start();
            }
            else
            {
                _resize.Stop();
                _editor = IntPtr.Zero;
                if (_nativeModule != IntPtr.Zero) UnloadNativeModule();
                if (_process is { HasExited: true }) { _process.Dispose(); _process = null; }
                if (!HasRunningEditor) CleanupOwnedSessionDirectory();
            }
            return;
        }
        if (_nativeModule != IntPtr.Zero)
        {
            if (HasRunningEditor) Detaching?.Invoke();
            RestoreNativeEditorKeyboardRouting();
            if (_editor != IntPtr.Zero && IsWindow(_editor))
            {
                SetParent(_editor, IntPtr.Zero);
                SetWindowLong(_editor, -16, _style);
                SetWindowLong(_editor, -20, _extendedStyle);
                SetWindowPos(_editor, IntPtr.Zero, 80, 80, 1120, 720, 0x0034);
                ShowWindow(_editor, 5);
            }
            _editor = IntPtr.Zero;
            if (_nativeRunTask is { IsCompleted: false }) _resize.Start();
            else { UnloadNativeModule(); CleanupOwnedSessionDirectory(); }
            return;
        }
        bool keepStandalone = HasRunningEditor;
        if (keepStandalone) { Detaching?.Invoke(); _detachedStandalone = true; }
        _resize.Stop();
        if (_editor != IntPtr.Zero && IsWindow(_editor))
        {
            SetParent(_editor, IntPtr.Zero);
            SetWindowLong(_editor, -16, _style); SetWindowLong(_editor, -20, _extendedStyle);
            SetWindowPos(_editor, IntPtr.Zero, 80, 80, 1120, 720, 0x0034);
            ShowWindow(_editor, 5);
        }
        _editor = IntPtr.Zero;
        // Do not kill or dispose a live editor. It owns the user's unsaved document.
        if (_process is { HasExited: true }) {
            _process.Dispose();
            _process = null;
            CleanupOwnedSessionDirectory();
        }
        else if (_process != null && keepStandalone) {
            // Keep observing the detached process. Its session is removed only
            // after the standalone editor exits, never while it is still open.
            _resize.Start();
        }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NativeRunEditor([MarshalAs(UnmanagedType.LPUTF8Str)] string projectPath, [MarshalAs(UnmanagedType.LPUTF8Str)] string sessionDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string resourceExecutable, IntPtr parentWindow);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr NativeGetWindowHandle();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NativeRequestClose();
    private delegate IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
    [DllImport("shell32.dll")] private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
    [DllImport("shell32.dll", EntryPoint="DragQueryFileW", CharSet=CharSet.Unicode)] private static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder? path, uint length);
    [DllImport("shell32.dll")] private static extern void DragFinish(IntPtr drop);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CallWindowProc(IntPtr previous, IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr AddDllDirectory(string path);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool RemoveDllDirectory(IntPtr cookie);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint first, uint second, bool attach);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    private delegate bool EnumWindowProc(IntPtr hwnd, IntPtr param);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr hwnd, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
}
