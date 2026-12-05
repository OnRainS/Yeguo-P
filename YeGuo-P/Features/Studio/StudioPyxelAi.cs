using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkiaSharp;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private Action<bool>? _pyxelBusyUi;
    private Action<string>? _pyxelAiReport;
    private DispatcherTimer? _pyxelAiTimer;
    private string? _pyxelAiDirectory;
    private bool _pyxelAiPolling;
    private string? _pyxelAiRenderId;
    private StudioPyxelResult? _pyxelAiResult;
    private string? _pyxelAiSource;
    private LibreSpriteBridge? _pyxelAiBridge;
    private (long Document, long Layer, long Generation)? _pyxelAiTarget;
    private static string PyxelAiConnection => Path.Combine(PortableData.Root, "Cache", "PyxelAI", "connection.json");

    private string StartPyxelAi()
    {
        if (_pyxelAiDirectory != null) return _pyxelAiDirectory;
        string folder = Path.Combine(Path.GetDirectoryName(PyxelAiConnection)!, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        _pyxelAiDirectory = folder;
        WriteAiJson(PyxelAiConnection, new { version = 1, directory = folder, pid = Environment.ProcessId,
            operations = new[] { "state", "render", "apply" }, scriptTimeoutSeconds = 20 });
        _pyxelAiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _pyxelAiTimer.Tick += async (_, _) => await PollPyxelAiAsync();
        _pyxelAiTimer.Start();
        return folder;
    }

    private void StopPyxelAi()
    {
        string? folder = _pyxelAiDirectory;
        _pyxelAiDirectory = null;
        _pyxelAiTimer?.Stop(); _pyxelAiTimer = null;
        _pyxelCancel?.Cancel();
        _pyxelAiResult = null; _pyxelAiRenderId = null;
        _pyxelAiSource = null; _pyxelAiBridge = null; _pyxelAiTarget = null;
        try {
            if (File.Exists(PyxelAiConnection)) {
                using var json = JsonDocument.Parse(File.ReadAllText(PyxelAiConnection));
                if (json.RootElement.GetProperty("directory").GetString() == folder) File.Delete(PyxelAiConnection);
            }
        } catch (IOException) { } catch (JsonException) { }
    }

    private static void WriteAiJson(string path, object value)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value), new UTF8Encoding(false));
        File.Move(path + ".tmp", path, true);
    }

    // Expose the active YeGuo template contract to AI clients without implying that
    // generic Pyxel frames are already mapped to garment atlas regions.
    private static object? BuildAiTemplateContext(JsonElement interfaceState)
    {
        if (!interfaceState.TryGetProperty("project", out var projectNode) ||
            projectNode.ValueKind != JsonValueKind.String) return null;

        string? project = projectNode.GetString();
        if (string.IsNullOrWhiteSpace(project)) return null;
        string extension = Path.GetExtension(project);
        if (!extension.Equals(".ase", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".aseprite", StringComparison.OrdinalIgnoreCase)) return null;

        string manifest = Path.ChangeExtension(project, ".yeguo.json");
        if (!File.Exists(manifest)) return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifest));
            var root = document.RootElement;
            if (!root.TryGetProperty("canvas", out var canvas) ||
                !root.TryGetProperty("part", out var part) ||
                !root.TryGetProperty("sex", out var sex) ||
                canvas.ValueKind != JsonValueKind.Object ||
                part.ValueKind != JsonValueKind.String ||
                sex.ValueKind != JsonValueKind.String) return null;

            string partName = part.GetString() ?? "";
            string sexName = sex.GetString() ?? "";
            if (!DiyGarmentLibrary.Parts.Contains(partName) || sexName is not ("m" or "f")) return null;

            var exportLayers = root.GetProperty("layers").EnumerateArray()
                .Where(layer => layer.GetProperty("export").GetBoolean())
                .Select(layer => layer.GetProperty("name").GetString())
                .Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();

            JsonElement? regions = root.TryGetProperty("regions", out var regionNode)
                ? regionNode.Clone() : null;
            return new
            {
                available = true,
                binding = "context-only",
                project,
                manifest,
                part = partName,
                sex = sexName,
                canvas = canvas.Clone(),
                layout = root.TryGetProperty("layout", out var layout) ? layout.GetString() : null,
                exportLayers,
                regions,
                motionExpansion = root.TryGetProperty("motionExpansion", out var motion) ? motion.GetString() : null,
                limitation = "Pyxel render/apply still creates ordinary animation frames; it does not yet map pixels to these garment regions or publish a dynamic costume."
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new { available = false, binding = "context-only", error = "Template manifest could not be read: " + ex.Message };
        }
    }

    private async Task PollPyxelAiAsync()
    {
        if (_pyxelAiPolling || _pyxelRunning || _pyxelAiDirectory == null) return;
        _pyxelAiPolling = true;
        string folder = _pyxelAiDirectory;
        string? response = null;
        try {
            string? request = Directory.EnumerateFiles(folder, "*.request.json").OrderBy(File.GetCreationTimeUtc).FirstOrDefault();
            if (request == null) return;
            string id = Path.GetFileName(request).Replace(".request.json", "");
            if (!Guid.TryParseExact(id, "N", out _)) { File.Move(request, request + ".invalid"); return; }
            response = Path.Combine(folder, id + ".response.json");
            // Claim once. A lost client reply never causes the same transaction to run twice.
            File.Move(request, request + ".processing");
            if (new FileInfo(request + ".processing").Length > 262144) throw new InvalidOperationException("Request exceeds 256 KiB");
            using var document = JsonDocument.Parse(File.ReadAllText(request + ".processing"));
            var data = document.RootElement;
            if (data.GetProperty("version").GetInt32() != 1) throw new InvalidOperationException("Unsupported protocol version");
            string? operation = data.GetProperty("operation").GetString();
            if (operation == "state") {
                object? state = null;
                object? templateContext = null;
                if (_studioBridge != null) {
                    using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(_studioBridge.DirectoryPath, "interface.json")));
                    state = current.RootElement.Clone();
                    templateContext = BuildAiTemplateContext(current.RootElement);
                }
                WriteAiJson(response, new { version = 1, ok = true, state, renderId = _pyxelAiRenderId,
                    scope = "ordinary-animation-document", garmentMapping = false, templateContext,
                    target = _pyxelTarget == null ? null : new { documentId = _pyxelTarget.Value.Document, layerId = _pyxelTarget.Value.Layer, generation = _pyxelTarget.Value.Generation } });
                return;
            }
            _pyxelRunning = true; _pyxelBusyUi?.Invoke(true);
            _pyxelCancel = new CancellationTokenSource();
            if (operation == "render") {
                string source = data.GetProperty("source").GetString() ?? throw new InvalidOperationException("Missing source");
                if (Encoding.UTF8.GetByteCount(source) > 131072) throw new InvalidOperationException("Source exceeds 128 KiB");
                var bridge = _studioBridge ?? throw new InvalidOperationException("Open the Pyxel workbench first");
                var target = data.TryGetProperty("fresh", out var fresh) && fresh.GetBoolean() ? null : _pyxelTarget;
                if (_pyxelBridge != bridge) target = null;
                string artifact = Path.Combine(folder, id); Directory.CreateDirectory(artifact);
                string script = Path.Combine(artifact, "scene.py");
                File.WriteAllText(script, source, new UTF8Encoding(false));
                var result = await _pyxelService.RenderAsync(script, source, _pyxelCancel.Token);
                _pyxelCancel.Token.ThrowIfCancellationRequested();
                if (_pyxelAiDirectory != folder || _studioBridge != bridge) throw new InvalidOperationException("Session ended; result was not applied");
                string preview = Path.Combine(artifact, "preview.png");
                await Task.Run(() => WritePyxelContactSheet(result, preview));
                _pyxelCancel.Token.ThrowIfCancellationRequested();
                if (_pyxelAiDirectory != folder || _studioBridge != bridge) throw new InvalidOperationException("Session ended");
                _pyxelAiRenderId = id; _pyxelAiResult = result; _pyxelAiSource = source;
                _pyxelAiBridge = bridge; _pyxelAiTarget = target;
                WriteAiJson(response, new { version = 1, ok = true, renderId = id, preview, script,
                    result.Width, result.Height, result.Frames, result.Duration, log = result.Log,
                    applied = false, columns = Math.Min(8, result.Frames) });
            _pyxelAiReport?.Invoke($"AI 已生成 {result.Width}×{result.Height} · {result.Frames}帧预览，等待应用。\n预览图：{preview}\n{result.Log}");
            } else if (operation == "apply") {
                string renderId = data.GetProperty("renderId").GetString() ?? "";
                if (_pyxelAiRenderId != renderId || _pyxelAiResult == null) throw new InvalidOperationException("Render expired; render again before applying");
                var bridge = _pyxelAiBridge;
                if (bridge == null || _studioBridge != bridge) throw new InvalidOperationException("Workbench session changed");
                var result = _pyxelAiResult; var target = _pyxelAiTarget;
                string prefix = Path.Combine(bridge.DirectoryPath, "pyxel-" + id);
                string archive = Path.Combine(WorkshopDirectory, "PyxelProjects", id);
                Directory.CreateDirectory(archive);
                string archivedScript = Path.Combine(archive, "scene.py");
                File.WriteAllText(archivedScript, _pyxelAiSource!, new UTF8Encoding(false));
                result.Write(prefix + ".bin");
                File.WriteAllText(prefix + ".source", Convert.ToHexString(Encoding.UTF8.GetBytes(archivedScript)), new UTF8Encoding(false));
                try {
                    await bridge.SendAsync("commit-generated-frames", $"{target?.Document ?? 0} {target?.Generation ?? 0} {target?.Layer ?? 0} {id}");
                    string[] receipt = File.ReadAllLines(prefix + ".receipt");
                    _pyxelTarget = (long.Parse(receipt[0]), long.Parse(receipt[1]), long.Parse(receipt[2]));
                    _pyxelBridge = bridge;
                    _pyxelAiResult = null; _pyxelAiRenderId = null;
                    SyncStudioInterface(bridge);
                    await bridge.SendAsync("zoom", "fit");
                    _pyxelAiReport?.Invoke("AI 动画已应用到工作台，可手绘、播放、保存 ASE，或一次撤销整次生成。\nAI 接口仍开启。关闭面板会关闭接口。");
                    WriteAiJson(response, new { version = 1, ok = true, applied = true,
                        documentId = _pyxelTarget.Value.Document, layerId = _pyxelTarget.Value.Layer, generation = _pyxelTarget.Value.Generation });
                } finally { File.Delete(prefix + ".bin"); }
            } else throw new InvalidOperationException("Unknown operation; use state, render or apply");
        } catch (Exception ex) {
            if (response != null) {
                try { WriteAiJson(response, new { version = 1, ok = false, error = ex.Message }); } catch (IOException) { }
            }
            SetStudioStatusMessage("Pyxel AI：" + ex.Message);
            _pyxelAiReport?.Invoke("AI 请求失败：" + ex.Message);
        } finally {
            _pyxelCancel?.Dispose(); _pyxelCancel = null;
            _pyxelRunning = false; _pyxelBusyUi?.Invoke(false); _pyxelAiPolling = false;
        }
    }

    private static void WritePyxelContactSheet(StudioPyxelResult result, string path)
    {
        int columns = Math.Min(8, result.Frames), rows = (result.Frames + columns - 1) / columns;
        using var bitmap = new SKBitmap(new SKImageInfo(result.Width * columns, result.Height * rows, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        bitmap.Erase(SKColors.Transparent);
        for (int frame = 0; frame < result.Frames; frame++)
            for (int y = 0; y < result.Height; y++)
                Marshal.Copy(result.Pixels, (frame * result.Height + y) * result.Width * 4,
                    bitmap.GetPixels() + ((frame / columns * result.Height + y) * bitmap.RowBytes + frame % columns * result.Width * 4), result.Width * 4);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(path); png.SaveTo(output);
    }
}
