using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private Window? _pyxelWindow;
    private readonly StudioPyxelService _pyxelService = new();
    private CancellationTokenSource? _pyxelCancel;
    private bool _pyxelRunning;
    private string? _pyxelScript;
    private (long Document, long Layer, long Generation)? _pyxelTarget;
    private LibreSpriteBridge? _pyxelBridge;
private static string LocalizePyxelException(Exception exception)
    {
        string message = exception.Message;
        System.Diagnostics.Debug.WriteLine("[YeGuo 代码绘图异常] " + message);
        return message switch
        {
            "Pyxel: document changed; create a new code project to keep your edits" =>
                "工程在生成期间被修改或切换，结果未应用。请生成到新工程以保留修改。",
            "Pyxel: dimensions or frame count changed; create a new code project" =>
                "画布尺寸或帧数已变化，请选择“下次生成到新工程”以保留原动画。",
            "Pyxel generated layer was removed or locked" =>
                "代码绘图图层已删除或锁定，请生成到新工程。",
            "Pyxel document context unavailable" => "无法取得代码绘图工程上下文。",
            "Invalid Pyxel dimensions" => "代码绘图的尺寸、帧数或时长超出允许范围。",
            "Truncated Pyxel package" or "Truncated Pyxel pixels" => "代码绘图数据不完整，未修改当前工程。",
            _ => "操作未能完成，请检查脚本、工程状态和文件权限后重试。"
        };
    }


    private async void StudioPyxel_Click(object? sender, RoutedEventArgs e) => await ShowStudioPyxelAsync();

    private async Task ShowStudioPyxelAsync()
    {
        if (_pyxelWindow != null) { _pyxelWindow.Activate(); return; }
        // Use the existing reference-session bootstrap, without changing garment mappings.
        if (_studioBridge == null)
        {
            string project = Path.Combine(ResourceLocator.SourceRoot, "Tools", "PicaTemplate", "output", "yeguo_clot_f_compact.ase");
            if (!File.Exists(project)) project = Path.Combine(AppContext.BaseDirectory, "PicaTemplate", "yeguo_clot_f_compact.ase");
            string exe = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "libresprite.exe");
            try { await StartStudioSessionAsync(exe, project, true, "clot", 2); }
            catch (Exception ex) { SetStudioStatusMessage("无法启动代码绘图：" + ex.Message); return; }
        }
        var dialog = new Window { Title = "Pyxel 代码绘图", Width = 640, Height = 440, MinWidth = 520, MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Brush("#F4F5F7") };
        _pyxelWindow = dialog; DialogUiStyles.Apply(dialog);
        var path = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#303642") };
        var log = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top, FontFamily = new FontFamily("Consolas"), Text = "选择本地 Python 脚本，或先运行连帽衫示例。\n动画会出现在原工作台，可播放、手绘、保存 ASE、撤销。\n本阶段是普通动画工程，尚未接入服装试穿。仅运行你信任的脚本。" };
        var choose = new Button { Content = "选择脚本" };
        var example = new Button { Content = "连帽衫示例" };
        var edit = new Button { Content = "编辑脚本" };
        var run = new Button { Content = "运行到工作台", Background = Brush("#252A34"), Foreground = Brushes.White };
        var stop = new Button { Content = "停止", IsEnabled = false };
        var ai = new Button { Content = "开启 AI 接口" };
        ai.Click += (_, _) => {
            if (_pyxelAiDirectory == null) {
                StartPyxelAi(); ai.Content = "关闭 AI 接口";
                log.Text = "AI 接口已开启，仅供你信任的本机 AI 使用。脚本具有当前用户的文件访问权限，并非安全沙箱。\n连接信息：" + PyxelAiConnection + "\nAI 先 render 获取预览，再 apply 写入工作台；失败不覆盖画布。";
            } else { StopPyxelAi(); ai.Content = "开启 AI 接口"; log.Text = "AI 接口已关闭。"; }
        };
        var fresh = new Button { Content = "下次生成到新工程" };
        void RefreshPath() => path.Text = _pyxelScript ?? "尚未选择脚本";
        void Busy(bool value) { _pyxelRunning = value; choose.IsEnabled = example.IsEnabled = edit.IsEnabled = run.IsEnabled = fresh.IsEnabled = !value; stop.IsEnabled = value; }
        _pyxelBusyUi = Busy;
        _pyxelAiReport = text => log.Text = text;
        void UseExample()
        {
            string folder = Path.Combine(WorkshopDirectory, "PyxelProjects", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            _pyxelScript = Path.Combine(folder, "scene.py");
            File.Copy(Path.Combine(StudioPyxelService.LabPath, "scene.py"), _pyxelScript);
            _pyxelTarget = null; RefreshPath();
        }
        choose.Click += async (_, _) => {
            try {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "选择 Pyxel 绘图脚本", AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("Python 脚本") { Patterns = new[] { "*.py" } } } });
                string? selected = files.FirstOrDefault()?.TryGetLocalPath();
                if (selected != null) { _pyxelScript = selected; _pyxelTarget = null; RefreshPath(); }
            } catch (Exception ex) { log.Text = LocalizePyxelException(ex); }
        };
        example.Click += (_, _) => { try { UseExample(); } catch (Exception ex) { log.Text = LocalizePyxelException(ex); } };
        edit.Click += (_, _) => { try { if (_pyxelScript == null) UseExample(); Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true, ArgumentList = { _pyxelScript! } }); } catch (Exception ex) { log.Text = LocalizePyxelException(ex); } };
        fresh.Click += (_, _) => { _pyxelTarget = null; log.Text = "下一次运行会创建新工程，保留原工程和手绘修改。"; };
        stop.Click += (_, _) => _pyxelCancel?.Cancel();
        run.Click += async (_, _) => {
            if (_pyxelRunning) return;
            Busy(true); _pyxelCancel = new CancellationTokenSource();
            try {
                if (_pyxelScript == null) UseExample();
                var bridge = _studioBridge ?? throw new InvalidOperationException("请重新打开工作台。");
                if (_pyxelBridge != bridge) { _pyxelTarget = null; _pyxelBridge = bridge; }
                var target = _pyxelTarget;
                if (target != null) {
                    using var state = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
                    if (state.RootElement.GetProperty("documentId").GetInt64() != target.Value.Document || state.RootElement.GetProperty("editGeneration").GetInt64() != target.Value.Generation)
                        throw new InvalidOperationException("生成工程已被修改或切换。为保留手绘，请点击“下次生成到新工程”。");
                }
                string script = File.ReadAllText(_pyxelScript!, Encoding.UTF8);
                log.Text = "正在后台生成…（最长20秒，可停止）";
                var result = await _pyxelService.RenderAsync(_pyxelScript!, script, _pyxelCancel.Token);
                _pyxelCancel.Token.ThrowIfCancellationRequested();
                if (_studioBridge != bridge) throw new InvalidOperationException("工作台会话已结束，结果未写入。");
                string job = Guid.NewGuid().ToString("N"), prefix = Path.Combine(bridge.DirectoryPath, "pyxel-" + job);
                // Retain the exact source separately from an externally edited script.
                string archive = Path.Combine(WorkshopDirectory, "PyxelProjects", job);
                Directory.CreateDirectory(archive); File.WriteAllText(Path.Combine(archive, "scene.py"), script, new UTF8Encoding(false));
                result.Write(prefix + ".bin");
                File.WriteAllText(prefix + ".source", Convert.ToHexString(Encoding.UTF8.GetBytes(Path.Combine(archive, "scene.py"))), new UTF8Encoding(false));
                // Past this point commit is short and atomic; cancellation cannot interrupt a transaction.
                stop.IsEnabled = false;
                try {
                    await bridge.SendAsync("commit-generated-frames", $"{target?.Document ?? 0} {target?.Generation ?? 0} {target?.Layer ?? 0} {job}");
                    string[] receipt = File.ReadAllLines(prefix + ".receipt");
                    _pyxelTarget = (long.Parse(receipt[0]), long.Parse(receipt[1]), long.Parse(receipt[2]));
                } finally { try { File.Delete(prefix + ".bin"); } catch (IOException) { } }
                SyncStudioInterface(bridge);
                await bridge.SendAsync("zoom", "fit");
                log.Text = $"已生成 {result.Width}×{result.Height} · {result.Frames}帧 · 每帧{result.Duration}ms\n关闭此面板即可绘画。整次生成可一次撤销；保存工程请选择 ASE。\n" + result.Log;
                SetStudioStatusMessage("Pyxel 动画已写入工作台。");
            } catch (OperationCanceledException) { log.Text = "已停止，工程未修改。"; }
              catch (Exception ex) { log.Text = LocalizePyxelException(ex); }
            finally { _pyxelCancel?.Dispose(); _pyxelCancel = null; Busy(false); }
        };
        var top = new StackPanel { Spacing = 8 };
        top.Children.Add(new TextBlock { Text = "用代码画像素动画", FontSize = 20, FontWeight = FontWeight.SemiBold });
        top.Children.Add(path);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var button in new[] { choose, example, edit, ai }) tools.Children.Add(button);
        top.Children.Add(tools);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var button in new[] { run, stop, fresh }) actions.Children.Add(button);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 16, Margin = new Thickness(24) };
        Grid.SetRow(log, 1); Grid.SetRow(actions, 2); layout.Children.Add(top); layout.Children.Add(log); layout.Children.Add(actions);
        dialog.Content = layout; RefreshPath();
        dialog.Closed += (_, _) => { StopPyxelAi(); _pyxelBusyUi = null; _pyxelAiReport = null; _pyxelCancel?.Cancel(); _pyxelWindow = null; };
        // Modeless: the workbench remains usable while rendering.
        dialog.Show(this);
    }
}
