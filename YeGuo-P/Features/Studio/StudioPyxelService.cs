using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

internal sealed record StudioPyxelResult(int Width, int Height, int Frames, int Duration, byte[] Pixels, string Log)
{
    public void Write(string path)
    {
        using var writer = new BinaryWriter(File.Create(path + ".tmp"));
        writer.Write(Encoding.ASCII.GetBytes("YGPX0001"));
        writer.Write(Width); writer.Write(Height); writer.Write(Frames); writer.Write(Duration);
        writer.Write(Pixels); writer.Flush(); writer.Dispose();
        File.Move(path + ".tmp", path, true);
    }
}

// Owns only its headless child. No pyxel.init/run and no external windows.
internal sealed class StudioPyxelService : IDisposable
{
    private Process? _worker;
    private Task<string>? _stderr;
    private readonly SemaphoreSlim _gate = new(1);
    public static string LabPath => File.Exists(Path.Combine(AppContext.BaseDirectory, "PyxelLab", "worker.py"))
        ? Path.Combine(AppContext.BaseDirectory, "PyxelLab") : Path.Combine(ResourceLocator.SourceRoot, "Tools", "PyxelLab");

    private void Start()
    {
        if (_worker is { HasExited: false }) return;
        Dispose();
        string? python = Environment.GetEnvironmentVariable("YEGUO_PYTHON");
        if (string.IsNullOrWhiteSpace(python))
        {
            // Portable runtime first; a source checkout may use its development venv.
            foreach (string candidate in new[] {
                Path.Combine(AppContext.BaseDirectory, "ThirdParty", "Pyxel", "python.exe"),
                Path.Combine(ResourceLocator.SourceRoot, "Tools", "PyxelLab", ".venv", "Scripts", "python.exe") })
                if (File.Exists(candidate)) { python = candidate; break; }
        }
        if (string.IsNullOrWhiteSpace(python))
        {
            for (DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                string candidate = Path.Combine(directory.FullName, "Tools", "PyxelLab", ".venv", "Scripts", "python.exe");
                if (File.Exists(Path.Combine(directory.FullName, "YeGuo.UI.Prototype.csproj")) && File.Exists(candidate)) { python = candidate; break; }
            }
        }
        if (string.IsNullOrWhiteSpace(python) || !File.Exists(python))
            throw new InvalidOperationException("找不到 Pyxel Python 环境。请运行 Tools/PyxelLab/Setup.ps1，或设置 YEGUO_PYTHON 指向已安装 Pyxel 2.9.5 的 python.exe。");
        var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), WorkingDirectory = LabPath };
        start.ArgumentList.Add("-B"); start.ArgumentList.Add("-u"); start.ArgumentList.Add(Path.Combine(LabPath, "worker.py"));
        start.Environment["PYTHONUTF8"] = "1";
        _worker = Process.Start(start) ?? throw new IOException("无法启动 Pyxel 后台渲染器。");
        _stderr = _worker.StandardError.ReadToEndAsync();
    }

    public async Task<StudioPyxelResult> RenderAsync(string filename, string source, CancellationToken cancel)
    {
        await _gate.WaitAsync(cancel);
        try
        {
            Start();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                await _worker!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { filename, source }).AsMemory(), timeout.Token);
                await _worker.StandardInput.FlushAsync(timeout.Token);
                var stream = _worker.StandardOutput.BaseStream;
                byte[] length = new byte[4]; await stream.ReadExactlyAsync(length, timeout.Token);
                int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(length);
                if (size is < 2 or > 65536) throw new InvalidDataException("Pyxel 返回了无效协议头。");
                byte[] header = new byte[size]; await stream.ReadExactlyAsync(header, timeout.Token);
                using var document = JsonDocument.Parse(header); var data = document.RootElement;
                if (!data.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(data.GetProperty("error").GetString());
                int w = data.GetProperty("width").GetInt32(), h = data.GetProperty("height").GetInt32();
                int frames = data.GetProperty("frames").GetInt32(), duration = data.GetProperty("duration").GetInt32();
                if (w is < 1 or > 512 || h is < 1 or > 512 || frames is < 1 or > 64 || duration is < 10 or > 65535 ||
                    data.GetProperty("format").GetString() != "RGBA8-straight" || data.GetProperty("bytes").GetInt32() != checked(w*h*frames*4))
                    throw new InvalidDataException("Pyxel 像素包尺寸或格式不正确。");
                byte[] pixels = new byte[checked(w*h*frames*4)]; await stream.ReadExactlyAsync(pixels, timeout.Token);
                return new(w, h, frames, duration, pixels, data.GetProperty("log").GetString() ?? "");
            }
            catch (OperationCanceledException) { Dispose(); if (cancel.IsCancellationRequested) throw; throw new TimeoutException("脚本运行超过20秒，已停止；原工程保持不变。"); }
            catch { Dispose(); throw; }
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        var worker = _worker; _worker = null;
        if (worker == null) return;
        try { if (!worker.HasExited) worker.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        worker.Dispose();
        _stderr = null;
    }
}
