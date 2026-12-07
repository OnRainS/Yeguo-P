using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace YeGuo.UI.Prototype;
internal sealed class LibreSpriteBridge
{
    public string DirectoryPath { get; }
    private readonly SemaphoreSlim _commands = new(1);
    private static string? _lastUntranslatedError;
    internal sealed record State(long Revision, bool Dirty, string Reply, string Error, string Layer);
    public LibreSpriteBridge(string runtime, string project, bool templateBindings = true)
    {
        ResourcePaths.Ensure();
        DirectoryPath = Path.Combine(ResourcePaths.EmbeddedSessions, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
        string[] layers = Array.Empty<string>();
        if (templateBindings) {
            using var meta = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(project, ".yeguo.json")));
            layers = meta.RootElement.GetProperty("layers").EnumerateArray()
                .Where(x => x.GetProperty("export").GetBoolean()).Select(x => x.GetProperty("name").GetString()!).ToArray();
        }
        File.WriteAllLines(Path.Combine(DirectoryPath, "layers.txt"), new[] { project }.Concat(layers), new UTF8Encoding(false));
        ResourcePaths.WriteEmbeddedSessionProcess(DirectoryPath, "owner.pid", Environment.ProcessId);
    }
    internal static string ReadTextShared(string path)
    {
        // Native bridge replacement briefly removes the old state file before
        // renaming its complete successor. A missing file in that gap is not
        // a failed save or export. Retry only these transient protocol reads.
        bool protocol = Path.GetFileName(path) is "interface.json" or "state.txt" or "exit-state.json";
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                return reader.ReadToEnd();
            }
            catch (IOException ex) when (protocol && attempt < 10 &&
                (ex is FileNotFoundException || (ex.HResult & 0xffff) is 32 or 33) &&
                Directory.Exists(Path.GetDirectoryName(path)))
            {
                Thread.Sleep(10);
            }
        }
    }
    public State? Read()
    {
        try {
            var lines = ReadTextShared(Path.Combine(DirectoryPath, "state.txt")).Replace("\r", "").Split('\n');
            return lines.Length >= 6 && lines[0] == "YEGUO-BRIDGE-1" && long.TryParse(lines[1], out var revision)
                ? new State(revision, lines[2] == "1", lines[3], LocalizeNativeError(lines[4]), lines[5]) : null;
        } catch (IOException) { return null; }
    }
    private static string LocalizeNativeError(string error)
    {
        if (string.IsNullOrWhiteSpace(error)) return string.Empty;
        (string English, string Chinese)[] translations =
        {
            ("Invalid Pyxel request", "Pyxel 请求无效。"),
            ("Truncated Pyxel package", "Pyxel 文件包不完整或已损坏。"),
            ("Invalid Pyxel package", "Pyxel 文件包格式无效。"),
            ("Invalid Pyxel dimensions", "Pyxel 画布尺寸、帧数或时长超出允许范围。"),
            ("Truncated Pyxel pixels", "Pyxel 像素数据不完整。"),
            ("Unexpected Pyxel trailing data", "Pyxel 文件包含无法识别的多余数据。"),
            ("Missing Pyxel source association", "缺少 Pyxel 源工程关联信息。"),
            ("Pyxel: document changed; create a new code project to keep your edits", "源工程已发生变化。请新建代码项目以保留当前修改。"),
            ("Pyxel: dimensions or frame count changed; create a new code project", "源工程的尺寸或帧数已变化。请新建代码项目。"),
            ("Pyxel generated layer was removed or locked", "Pyxel 生成图层已被删除或锁定。"),
            ("Invalid new Pyxel document target", "新建 Pyxel 工程的目标无效。"),
            ("Pyxel document context unavailable", "无法取得 Pyxel 工程上下文。"),
            ("Invalid filter channel target", "滤镜作用通道无效。"),
            ("Invalid setting", "绘图设置参数无效。"),
            ("Invalid brush pattern", "画笔图案设置无效。"),
            ("Setting outside allowed range", "设置值超出允许范围。"),
            ("Unknown setting", "不支持此绘图设置。"),
            ("Cannot write bridge state", "无法写入绘图内核状态。"),
            ("Bridge state is busy; retry the operation", "绘图内核正忙，请稍后重试。"),
            ("Command unavailable", "当前操作不可用。"),
            ("Unsupported RGBA snapshot dimensions", "当前画布尺寸不受快照导出支持。"),
            ("Cannot write snapshot pixels", "无法写入画布快照像素。"),
            ("Missing session configuration", "缺少绘图会话配置。"),
            ("Save did not finish", "保存尚未完成。"),
            ("Unknown tool", "未知的绘图工具。"),
            ("Invalid color", "颜色值无效。"),
            ("Invalid user data", "画格用户数据参数无效。"),
            ("Invalid user data text", "画格用户数据文本编码无效。"),
            ("No active document", "当前没有打开的绘图工程。"),
            ("Layer no longer exists", "目标图层已不存在。"),
            ("Menu changed; reopen the menu", "菜单内容已变化，请重新打开菜单后再操作。"),
            ("Unknown selection transform algorithm", "不支持此选区变换算法。"),
            ("Open a document first", "请先打开一个绘图工程。"),
            ("Grid bounds must use valid integer coordinates and dimensions", "网格位置与尺寸必须使用有效的整数。"),
            ("Transparent color is only available for indexed sprites", "透明色设置仅适用于索引色精灵图。"),
            ("Frame no longer exists", "目标帧已不存在。"),
            ("Invalid cel range", "画格范围无效。"),
            ("Cannot access to the clipboard.", "无法访问剪贴板。"),
            ("Invalid color index", "颜色索引无效。")
        };
        string localized = error;
        foreach (var (english, chinese) in translations)
            localized = localized.Replace(english, chinese, StringComparison.Ordinal);
        if (localized.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
        {
            if (!string.Equals(Interlocked.Exchange(ref _lastUntranslatedError, error), error, StringComparison.Ordinal))
                CrashLog.Write("Native drawing", error);
            return "绘图操作未能完成，请检查当前画布、图层和参数后重试。";
        }
        return localized;
    }

    public void RequestStandalone()
    {
        try {
            string target = Path.Combine(DirectoryPath, "request.txt");
            File.WriteAllText(target + ".detach", Guid.NewGuid().ToString("N") + "\nstandalone\n\n", new UTF8Encoding(false));
            File.Move(target + ".detach", target, true);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    public void Prune(long olderThan)
    {
        // Delete only revision-numbered outputs owned by this private session.
        string root = Path.GetFullPath(DirectoryPath) + Path.DirectorySeparatorChar;
        foreach (var directory in new DirectoryInfo(DirectoryPath).EnumerateDirectories()) {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            string name = directory.Name;
            string? suffix = name.StartsWith("snapshot-", StringComparison.Ordinal) ? name[9..] : name.StartsWith("preview-", StringComparison.Ordinal) ? name[8..] : null;
            if (suffix == null || !long.TryParse(suffix, out long revision) || revision >= olderThan) continue;
            if (!Path.GetFullPath(directory.FullName).StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            try { directory.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
    public async Task SendAsync(string command, string argument = "")
    {
        await _commands.WaitAsync();
        try {
            string id = Guid.NewGuid().ToString("N");
            string target = Path.Combine(DirectoryPath, "request.txt");
            await AtomicTextFile.WriteProtocolAsync(target, id + "\n" + command + "\n" + argument + "\n").ConfigureAwait(false);
            // Tool selection should not wait up to 100ms after native acknowledgement.
            int pollDelayMs = command is "tool" or "palette-pick" or "palette-range" or "color" or "background-color" or "open-document" or "bind-template" or "layer-index" or "zoom" or "document" or "stop" or "transform-commit" or "save-document-as" or "close-document" or "shutdown-empty" or "exit-prepare" or "exit-select" or "exit-close-saved" or "exit-cancel" ? 25 : 100;
            int maxPolls = command == "menu" ? 6000 : 15000 / pollDelayMs;
            for (int i = 0; i < maxPolls; i++) {
                await Task.Delay(pollDelayMs).ConfigureAwait(false);
                var state = Read();
                if (state?.Reply != id) continue;
                if (state.Error.Length != 0) throw new InvalidOperationException(state.Error);
                return;
            }
            throw new TimeoutException("绘图内核未响应，请保留工程后重新打开。");
        } finally { _commands.Release(); }
    }
}
