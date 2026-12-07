using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private static readonly Lazy<JsonDocument?> StudioChineseLocale = new(() =>
    {
        string path = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "LibreSprite", "data", "languages", "zh.json");
        try { return File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    });

    private static bool TryLocalizeNativeString(string value, out string localized)
    {
        localized = value;
        JsonDocument? locale = StudioChineseLocale.Value;
        if (locale != null && locale.RootElement.ValueKind == JsonValueKind.Object &&
            locale.RootElement.TryGetProperty(value, out JsonElement entry) && entry.ValueKind == JsonValueKind.String)
        {
            string? translation = entry.GetString();
            if (!string.IsNullOrWhiteSpace(translation))
            {
                localized = translation;
                return true;
            }
        }
        return false;
    }

    private static bool ContainsAsciiLetters(string value) =>
        value.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z');

    private string _studioAlertRequest = "";
    private bool _studioAlertOpen;
    private string _studioFilePickerRequest = "";
    private bool _studioFilePickerOpen;
    private string _studioOptionsRequest = "";
    private bool _studioOptionsOpen;
    private string _studioProgressId = "";
    private string _studioProgressTerminalId = "";
    private string _studioProgressDirectory = "";
    private Window? _studioProgressWindow;
    private ProgressBar? _studioProgressBar;
    private TextBlock? _studioProgressLabel;
    private TextBlock? _studioProgressStatus;
    private Button? _studioProgressCancelButton;
    private bool _studioProgressAllowClose;

    private static string DecodeStudioHex(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        try { return Encoding.UTF8.GetString(Convert.FromHexString(value)); }
        catch (FormatException) { return ""; }
    }

    private static Task WriteStudioProtocolFileAsync(string path, string value) =>
        AtomicTextFile.WriteProtocolAsync(path, value);

    private void CheckStudioAlertRequest(LibreSpriteBridge bridge)
    {
        try
        {
            string raw = LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "alert-request.txt"));
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] lines = raw.Replace("\r", "").Split('\n');
            if (lines.Length < 2 || string.IsNullOrWhiteSpace(lines[0])) return;
            string id = lines[0];
            if (id == _studioAlertRequest || _studioAlertOpen) return;
            string message = DecodeStudioHex(lines[1]);
            if (message.Length == 0) message = "操作未能完成。";
            _studioAlertRequest = id;
            _studioAlertOpen = true;
            _ = ShowStudioNativeAlertAsync(bridge.DirectoryPath, id, message);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task ShowStudioNativeAlertAsync(string directory, string id, string formatted)
    {
        int result = 0;
        try
        {
            var parsed = ParseStudioAlertFormat(formatted);
            var dialog = new Window
            {
                Title = LocalizeStudioAlertTitle(parsed.Title),
                Width = 520, MinWidth = 380, MaxWidth = 680,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false, Background = Brush("#F4F5F7"), ShowInTaskbar = false
            };
            DialogUiStyles.Apply(dialog);
            var body = new TextBlock
            {
                Text = parsed.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 620,
                Foreground = Brush("#303642"), FontSize = 14
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            for (int i = 0; i < parsed.Buttons.Length; i++)
            {
                int buttonResult = i + 1;
                bool primary = i == 0;
                var button = new Button
                {
                    Content = parsed.Buttons[i], MinWidth = 84, Height = 34,
                    Background = Brush(primary ? "#252A34" : "#FFFFFF"),
                    Foreground = Brush(primary ? "#FFFFFF" : "#303642")
                };
                button.Click += (_, _) => dialog.Close(buttonResult);
                buttons.Children.Add(button);
            }
            var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 18, Margin = new Thickness(24) };
            layout.Children.Add(new ScrollViewer
            {
                Content = body, MaxHeight = 360,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
            });
            Grid.SetRow(buttons, 1);
            layout.Children.Add(buttons);
            dialog.Content = layout;
            dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(0); e.Handled = true; } };
            result = await dialog.ShowDialog<int>(this);
        }
        catch (Exception ex) { SetStudioStatusMessage("工作台提示框异常：" + ex.Message); }
        finally
        {
            try { await WriteStudioProtocolFileAsync(Path.Combine(directory, "alert-response.txt"), id + "\n" + result.ToString(CultureInfo.InvariantCulture) + "\n"); }
            catch (Exception ex) { SetStudioStatusMessage("无法返回提示框结果：" + ex.Message); }
            _studioAlertOpen = false;
        }
    }

    private static (string Title, string Message, string[] Buttons) ParseStudioAlertFormat(string formatted)
    {
        int marker = FindStudioAlertMarker(formatted, 0, out string firstMarker);
        if (marker < 0) return ("YeGuo", formatted.Trim(), new[] { "确定" });
        string title = formatted.Substring(0, marker).Trim();
        string remainder = formatted.Substring(marker + firstMarker.Length);
        if (firstMarker == "||")
        {
            string[] directButtons = remainder.Split(new[] { "||" }, StringSplitOptions.None)
                .Select(x => x.Trim().TrimStart('&').Replace("&&", "&"))
                .Where(x => x.Length > 0).Take(5).Select(LocalizeStudioAlertButton).ToArray();
            return (title.Length == 0 ? "YeGuo P" : title, "", directButtons.Length == 0 ? new[] { "确定" } : directButtons);
        }
        int buttonStart = remainder.IndexOf("||", StringComparison.Ordinal);
        string body = buttonStart >= 0 ? remainder.Substring(0, buttonStart) : remainder;
        body = body.Replace("<<", "\n").Replace(">>", "\n").Replace("==", "\n").Replace("--", "\n").Trim();
        body = LocalizeStudioAlertMessage(body);
        string[] labels = buttonStart < 0
            ? new[] { "确定" }
            : remainder.Substring(buttonStart + 2).Split(new[] { "||" }, StringSplitOptions.None)
                .Select(x => x.Trim().TrimStart('&').Replace("&&", "&"))
                .Where(x => x.Length > 0).Take(5).Select(LocalizeStudioAlertButton).ToArray();
        if (labels.Length == 0) labels = new[] { "确定" };
        return (title.Length == 0 ? "YeGuo P" : title, body, labels);
    }

    private static int FindStudioAlertMarker(string value, int start, out string marker)
    {
        string[] markers = { "<<", ">>", "==", "--", "||" };
        int best = -1;
        marker = "";
        foreach (string candidate in markers)
        {
            int index = value.IndexOf(candidate, start, StringComparison.Ordinal);
            if (index >= 0 && (best < 0 || index < best)) { best = index; marker = candidate; }
        }
        return best;
    }

    private static string LocalizeStudioAlertMessage(string message)
    {
        if (TryLocalizeNativeString(message, out string directTranslation)) return directTranslation;
        if (message == "Please close or switch projects from the YeGuo workbench. The embedded template cannot be closed directly.")
            return "请在 YeGuo 工作台中关闭或切换工程。嵌入式绘图工程不能从 LibreSprite 内核直接关闭。";
        if (message == "Use the YeGuo workbench to finish the current editing session. The embedded drawing engine will remain open until the workbench closes it.")
            return "请通过 YeGuo 工作台结束当前编辑会话。嵌入式绘图内核会保持运行，直到工作台安全关闭它。";
        if (message == "Sharing is handled by the workbench. Export the project from YeGuo instead of opening the engine share UI.")
            return "分享与导出由 YeGuo 工作台统一处理。请从 YeGuo 导出工程，不再打开 LibreSprite 原生分享界面。";

        (string English, string Chinese)[] replacements =
        {
            ("Loading palette file", "加载调色板文件失败"),
            ("Saving palette file", "保存调色板文件失败"),
            ("You cannot delete all layers.", "不能删除全部图层。"),
            ("You cannot delete the last layer.", "不能删除最后一个图层。"),
            ("Error saving .msk file", "保存 .msk 文件失败"),
            ("You must save before you share!", "分享前请先保存工程。"),
            ("You must restart the program to see your changes to:", "以下更改需要重新启动绘图内核后生效："),
            ("You must restart the program to see the selected theme", "主题更改需要重新启动绘图内核后生效"),
            ("File exists, overwrite it?", "文件已存在，是否覆盖？"),
            ("Invalid filename:", "文件名无效："),
            ("Invalid folder name:", "文件夹名称无效："),
            ("Invalid or inaccessible path:", "路径无效或无法访问："),
            ("The name contains an invalid", "名称中包含无效字符"),
            ("Cannot access to the clipboard.", "无法访问剪贴板。"),
            ("Maybe other application is using it.", "可能有其他程序正在占用剪贴板。"),
            ("The current clipboard image format is not supported.", "当前剪贴板中的图像格式不受支持。"),
            ("The operation failed.", "操作失败。"),
            ("There is not enough memory to complete the action.", "内存不足，无法完成当前操作。"),
            ("A problem has occurred.", "发生了一个问题。"),
            ("Details:", "详细信息："),
            ("LibreSprite crash report UI is disabled inside the YeGuo workbench.", "YeGuo P 工作台已接管崩溃处理，不再打开 LibreSprite 原生崩溃报告窗口。"),
            ("Cannot open file:", "无法打开文件："),
            ("Cannot open folder:", "无法打开文件夹："),
            ("Nothing to report", "当前没有可报告的信息"),
            ("File format", "文件格式"),
            ("doesn't support:", "不支持以下内容："),
            ("The specified rectangle does not create any tile.", "当前选定区域无法生成任何图块。"),
            ("Select a rectangle inside the sprite region.", "请在精灵图区域内选择一个有效矩形。"),
            ("Do you really want to delete them?", "确定要删除这些图层吗？"),
            ("Do you really want to delete it?", "确定要删除该图层吗？"),
            ("Do you really want to delete '", "确定要删除快捷键“"),
            ("' keyboard shortcut?", "”吗？"),
            ("Do you want to restore all keyboard shortcuts", "是否恢复全部快捷键"),
            ("to their original default settings?", "为原始默认设置？"),
            ("Restart LibreSprite to apply this change", "重新启动绘图内核后此更改才会生效"),
            ("One or more of the selected layers are hidden.", "一个或多个选中的图层当前处于隐藏状态。"),
            ("Do you really want to delete them?", "确定要删除这些图层吗？"),
            ("The layer \"", "图层 \""),
            ("\" is hidden.", "\" 当前处于隐藏状态。"),
            ("Do you really want to delete it?", "确定要删除它吗？"),
            ("The selected file is read-only. Try with other file.", "所选文件为只读文件，请选择其他文件。"),
            ("Possible animation with:", "检测到可能的动画序列："),
            ("Do you want to load the sequence of bitmaps?", "是否按位图序列方式载入？"),
            ("Do you want to export the animation in", "是否将动画导出为"),
            ("files?", "个文件？"),
            ("Do you want continue with", "是否仍要继续使用"),
            ("anyway?", "？"),
            ("contains layer groups, which", "包含图层组，但"),
            ("does not support.", "不支持图层组。"),
            ("Open it anyway? Layers inside groups will become top-level layers", "是否仍然打开？组内图层将转换为顶层图层"),
            ("named \"Group-Layer\", and the groups will be lost if you save the file.", "并命名为“组-图层”；保存后原图层组信息将丢失。"),
            ("and the groups will be lost if you save the file.", "并且保存文件后原图层组信息将丢失。"),
            ("You can use \".ase\" format to keep all this information.", "可以使用 .ase 格式保留这些信息。"),
            ("Do you really want to delete this backup?", "确定要删除这个备份吗？"),
            ("Do you want to delete the whole session?", "确定要删除整个会话吗？"),
            ("You will lost all backups related to this session.", "此操作会删除与该会话关联的所有备份。"),
            ("Saving changes to the sprite", "保存精灵图的更改"),
            ("before quitting?", "后退出吗？"),
            ("before closing?", "后关闭吗？"),
            ("The remap operation cannot be perfectly done for more than 256 colors.", "颜色重映射在颜色数量超过 256 时无法保证完全准确。"),
            ("Do you want to continue anyway?", "是否仍要继续？"),
            (" character.", " 字符。")
        };

        string localized = message;
        foreach (var (english, chinese) in replacements)
            localized = localized.Replace(english, chinese, StringComparison.Ordinal);
        if (ContainsAsciiLetters(localized))
        {
            System.Diagnostics.Debug.WriteLine("[YeGuo 原生弹窗英文原文] " + message);
            return "该操作未能完成，请检查当前工程、文件权限或所选参数后重试。";
        }
        return localized;
    }
    private static string LocalizeStudioAlertTitle(string title)
    {
        if (TryLocalizeNativeString(title, out string directTranslation)) return directTranslation;
        if (title.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) return "操作失败";
        if (title.StartsWith("Warning", StringComparison.OrdinalIgnoreCase)) return "请确认";
        if (title.StartsWith("YeGuo Workspace", StringComparison.OrdinalIgnoreCase)) return "YeGuo P 工作台";
        if (title.Equals("LibreSprite", StringComparison.OrdinalIgnoreCase)) return "YeGuo P 工作台";
        if (title.StartsWith("Problem", StringComparison.OrdinalIgnoreCase)) return "处理异常";
        if (title.StartsWith("Notice", StringComparison.OrdinalIgnoreCase)) return "提示";
        if (title.StartsWith("Crash Report", StringComparison.OrdinalIgnoreCase)) return "崩溃报告";
        if (title.StartsWith("Import Sprite Sheet", StringComparison.OrdinalIgnoreCase)) return "导入精灵图集";
        if (title.StartsWith("Automatic Remap", StringComparison.OrdinalIgnoreCase)) return "自动颜色重映射";
        if (title.Equals("About", StringComparison.OrdinalIgnoreCase)) return "关于 YeGuo P";
        if (title.StartsWith("New", StringComparison.OrdinalIgnoreCase)) return "新建";
        if (title.StartsWith("Open", StringComparison.OrdinalIgnoreCase)) return "打开";
        if (title.StartsWith("Save", StringComparison.OrdinalIgnoreCase)) return "保存";
        if (title.StartsWith("Export", StringComparison.OrdinalIgnoreCase)) return "导出";
        if (title.StartsWith("Import", StringComparison.OrdinalIgnoreCase)) return "导入";
        if (title.StartsWith("Palette", StringComparison.OrdinalIgnoreCase)) return "调色板";
        if (title.StartsWith("Layer", StringComparison.OrdinalIgnoreCase)) return "图层";
        if (title.StartsWith("Frame", StringComparison.OrdinalIgnoreCase)) return "帧";
        if (title.StartsWith("Sprite", StringComparison.OrdinalIgnoreCase)) return "精灵图";
        if (title.StartsWith("Selection", StringComparison.OrdinalIgnoreCase)) return "选区";
        if (title.StartsWith("Keyboard", StringComparison.OrdinalIgnoreCase)) return "快捷键";
        if (title.StartsWith("Color", StringComparison.OrdinalIgnoreCase)) return "颜色";
        if (title.StartsWith("Tag", StringComparison.OrdinalIgnoreCase)) return "标签";
        if (title.StartsWith("Text", StringComparison.OrdinalIgnoreCase)) return "文本";
        if (title.StartsWith("Script", StringComparison.OrdinalIgnoreCase)) return "脚本";
        if (title.StartsWith("Preferences", StringComparison.OrdinalIgnoreCase)) return "偏好设置";
        if (title.StartsWith("Settings", StringComparison.OrdinalIgnoreCase)) return "设置";
        return ContainsAsciiLetters(title) ? "提示" : title;
    }

    private static string LocalizeStudioAlertButton(string label) => label switch
    {
        "OK" or "Ok" or "Close" or "确定" => "确定",
        "Cancel" or "取消" => "取消",
        "Yes" or "是" => "是",
        "No" or "否" => "否",
        "Retry" or "重试" => "重试",
        "Go back" => "返回",
        "Open" => "打开",
        "Agree" => "确定",
        "Skip" => "跳过",
        "Overwrite" => "覆盖",
        "Apply" => "应用",
        "Reset" => "重置",
        "Delete" or "Remove" => "删除",
        "Replace" => "替换",
        "Add" => "添加",
        "Continue" or "Continue Anyway" => "继续",
        "Discard" or "Don't Save" => "放弃更改",
        "Save" or "Save All" => "保存",
        "Ignore" => "忽略",
        "Abort" or "Stop" => "中止",
        "Try Again" => "重试",
        "Keep" => "保留",
        "Finish" => "完成",
        "Create" => "创建",
        "Rename" => "重命名",
        "Load" => "加载",
        "Import" => "导入",
        "Export" => "导出",
        "Select" => "选择",
        "Yes to All" => "全部是",
        "No to All" => "全部否",
        _ => TryLocalizeNativeString(label, out var translated) ? translated : ContainsAsciiLetters(label) ? "确定" : label
    };
    private void CheckStudioFilePickerRequest(LibreSpriteBridge bridge)
    {
        try
        {
            string raw = LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "file-picker-request.txt"));
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] lines = raw.Replace("\r", "").Split('\n');
            if (lines.Length < 5 || string.IsNullOrWhiteSpace(lines[0])) return;
            string id = lines[0];
            if (id == _studioFilePickerRequest || _studioFilePickerOpen) return;
            string type = lines[1];
            if (type is not ("open" or "save")) return;
            bool withResizeOptions = lines.Length >= 6 && lines[5] == "1";
            double initialScale = 1.0;
            if (lines.Length >= 7)
                double.TryParse(lines[6], NumberStyles.Float, CultureInfo.InvariantCulture, out initialScale);
            if (initialScale < 0.25 || initialScale > 9.0) initialScale = 1.0;
            _studioFilePickerRequest = id;
            _studioFilePickerOpen = true;
            // Let the menu popup close and retain Avalonia focus before displaying
            // the Windows dialog. Focusing the SDL canvas before Show() can make
            // the native dialog wait on the editor thread that is awaiting us.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                StudioMainMenu.Focus();
                _ = ShowStudioNativeFilePickerAsync(bridge.DirectoryPath, id, type == "save",
                    DecodeStudioHex(lines[2]), DecodeStudioHex(lines[3]), DecodeStudioHex(lines[4]),
                    withResizeOptions, initialScale);
            }, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string LocalizeStudioFilePickerTitle(string title) => title switch
    {
        "Load .msk File" => "加载 .msk 选区文件",
        "Save .msk File" => "保存 .msk 选区文件",
        "Load Palette" => "加载调色板",
        "Save Palette" => "保存调色板",
        "Save File" => "保存文件",
        "Save As" => "另存为",
        "Save File As" => "另存文件",
        "Save Copy As" => "另存副本",
        "Open File" => "打开文件",
        _ => ContainsAsciiLetters(title)
            ? title.StartsWith("Save", StringComparison.OrdinalIgnoreCase) ? "保存文件"
            : title.StartsWith("Open", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Load", StringComparison.OrdinalIgnoreCase) ? "打开文件"
            : title.StartsWith("Import", StringComparison.OrdinalIgnoreCase) ? "导入文件"
            : title.StartsWith("Export", StringComparison.OrdinalIgnoreCase) ? "导出文件"
            : "文件操作"
            : title
    };

    private async Task ShowStudioNativeFilePickerAsync(string directory, string id, bool save, string title, string initialPath, string extensions, bool withResizeOptions, double initialScale)
    {
        title = TryLocalizeNativeString(title, out string translatedTitle) ? translatedTitle : LocalizeStudioFilePickerTitle(title);
        string? selectedPath = null;
        double? selectedScale = null;
        try
        {
            var picker = StorageProvider;
            string? startPath = Directory.Exists(initialPath) ? initialPath : Path.GetDirectoryName(initialPath);
            // Keep LibreSprite's file-picker protocol. Only expose a user-visible starting folder
            // when its initial path points to a generated working file in AppData.
            if (string.IsNullOrWhiteSpace(startPath) || IsInternalStudioPath(startPath))
                startPath = PortableData.Projects;
            IStorageFolder? startLocation = null;
            if (!string.IsNullOrWhiteSpace(startPath) && Directory.Exists(startPath))
                startLocation = await picker.TryGetFolderFromPathAsync(startPath);

            string[] patterns = extensions.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().TrimStart('.'))
                .Where(x => x.Length > 0 && x != "*" && x != "*.*")
                .Select(x => x.StartsWith("*.", StringComparison.Ordinal) ? x : "*." + x)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (patterns.Length == 0) patterns = new[] { "*.*" };
            var choices = new[]
            {
                new FilePickerFileType(string.IsNullOrWhiteSpace(title) ? "文件" : title) { Patterns = patterns },
                new FilePickerFileType("所有文件") { Patterns = new[] { "*.*" } }
            };

            if (save)
            {
                string suggested = Directory.Exists(initialPath) ? "untitled" : Path.GetFileName(initialPath);
                if (string.IsNullOrWhiteSpace(suggested)) suggested = "untitled";
                string defaultExtension = patterns.FirstOrDefault(x => x.StartsWith("*.", StringComparison.Ordinal))?.Substring(2) ?? "";
                var picked = await picker.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = title, SuggestedFileName = suggested, SuggestedStartLocation = startLocation,
                    DefaultExtension = defaultExtension, FileTypeChoices = choices
                });
                selectedPath = picked?.TryGetLocalPath();
            }
            else
            {
                var picked = await picker.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = title, SuggestedStartLocation = startLocation,
                    AllowMultiple = false, FileTypeFilter = choices
                });
                selectedPath = picked.FirstOrDefault()?.TryGetLocalPath();
            }
            if (withResizeOptions && !string.IsNullOrWhiteSpace(selectedPath))
            {
                selectedScale = await ShowStudioResizeOptionsAsync(initialScale);
                if (!selectedScale.HasValue) selectedPath = null;
            }
        }
        catch (Exception ex) { SetStudioStatusMessage("文件选择器异常：" + ex.Message); }
        finally
        {
            try
            {
                string value = string.IsNullOrWhiteSpace(selectedPath) ? "-" : Convert.ToHexString(Encoding.UTF8.GetBytes(selectedPath));
                string scale = (selectedScale ?? initialScale).ToString("0.##", CultureInfo.InvariantCulture);
                await WriteStudioProtocolFileAsync(Path.Combine(directory, "file-picker-response.txt"), id + "\n" + value + "\n" + scale + "\n");
            }
            catch (Exception ex) { SetStudioStatusMessage("无法返回文件选择结果：" + ex.Message); }
            _studioFilePickerOpen = false;
        }
    }

    private async Task<double?> ShowStudioResizeOptionsAsync(double initialScale)
    {
        double[] scales = { 0.25, 0.5, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        string[] labels = { "25%", "50%", "100%", "200%", "300%", "400%", "500%", "600%", "700%", "800%", "900%" };
        int selectedIndex = Array.FindIndex(scales, value => Math.Abs(value - initialScale) < 0.001);
        if (selectedIndex < 0) selectedIndex = 2;

        var dialog = new Window
        {
            Title = "另存副本 · 缩放设置",
            Width = 420,
            MinWidth = 360,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Background = Brush("#F4F5F7")
        };
        DialogUiStyles.Apply(dialog);
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        content.Children.Add(new TextBlock { Text = "选择导出缩放比例", FontSize = 16, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock { Text = "只影响另存的副本，不会改变当前工程尺寸。", FontSize = 12, Foreground = Brush("#596273") });
        var scalePicker = new ComboBox { ItemsSource = labels, SelectedIndex = selectedIndex, MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Stretch };
        content.Children.Add(scalePicker);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
        var confirm = new Button { Content = "确定", MinWidth = 84, Height = 34, Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        content.Children.Add(buttons);
        dialog.Content = content;
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(false); e.Handled = true; } };
        bool accepted = await dialog.ShowDialog<bool>(this);
        if (!accepted) return null;
        return scales[Math.Clamp(scalePicker.SelectedIndex, 0, scales.Length - 1)];
    }

    private static string LocalizeStudioProgressName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "当前操作";
        string localized = name
            .Replace("LibreSprite - 正在应用效果", "正在应用绘图效果", StringComparison.OrdinalIgnoreCase)
            .Replace("LibreSprite - Applying effect", "正在应用绘图效果", StringComparison.OrdinalIgnoreCase)
            .Replace("LibreSprite", "绘图内核", StringComparison.OrdinalIgnoreCase)
            .Replace("Applying effect", "正在应用效果", StringComparison.OrdinalIgnoreCase)
            .Replace("Applying filter", "正在应用滤镜", StringComparison.OrdinalIgnoreCase)
            .Replace("Exporting", "正在导出", StringComparison.OrdinalIgnoreCase)
            .Replace("Importing", "正在导入", StringComparison.OrdinalIgnoreCase)
            .Replace("Saving", "正在保存", StringComparison.OrdinalIgnoreCase)
            .Replace("Loading", "正在加载", StringComparison.OrdinalIgnoreCase)
            .Replace("Processing", "正在处理", StringComparison.OrdinalIgnoreCase)
            .Replace("Compressing", "正在压缩", StringComparison.OrdinalIgnoreCase)
            .Replace("Rendering", "正在渲染", StringComparison.OrdinalIgnoreCase)
            .Replace("Writing", "正在写入", StringComparison.OrdinalIgnoreCase)
            .Replace("Reading", "正在读取", StringComparison.OrdinalIgnoreCase)
            .Replace("Sprite", "精灵图", StringComparison.OrdinalIgnoreCase)
            .Replace("Frames", "帧", StringComparison.OrdinalIgnoreCase)
            .Replace("Frame", "帧", StringComparison.OrdinalIgnoreCase)
            .Replace("Layers", "图层", StringComparison.OrdinalIgnoreCase)
            .Replace("Layer", "图层", StringComparison.OrdinalIgnoreCase)
            .Replace("Effect", "效果", StringComparison.OrdinalIgnoreCase)
            .Replace("Filter", "滤镜", StringComparison.OrdinalIgnoreCase)
            .Replace(" - ", " · ", StringComparison.Ordinal);
        return ContainsAsciiLetters(localized) ? "正在处理" : localized;
    }

    private void CheckStudioProgressRequest(LibreSpriteBridge bridge)
    {
        try
        {
            string raw = LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "progress-state.txt"));
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] lines = raw.Replace(((char)13).ToString(), "").Split((char)10);
            if (lines.Length < 4 || string.IsNullOrWhiteSpace(lines[0])) return;

            string id = lines[0];
            string status = lines[1];
            double.TryParse(lines[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double progress);
            string name = DecodeStudioHex(lines[3]);
            string displayName = LocalizeStudioProgressName(name);

            if (status == "done" || status == "canceled" || status == "error")
            {
                if (id != _studioProgressTerminalId)
                {
                    _studioProgressTerminalId = id;
                    string message = status == "done" ? displayName + " 已完成" :
                        (status == "canceled" ? displayName + " 已取消" : displayName + " 失败，请检查工作台状态提示");
                    SetStudioStatusMessage(message);
                }

                if (id != _studioProgressId)
                {
                    CloseStudioProgressWindow();
                    _studioProgressId = id;
                    _studioProgressDirectory = bridge.DirectoryPath;
                }
                else
                {
                    CloseStudioProgressWindow();
                }
                return;
            }

            if (status != "running") return;
            if (id != _studioProgressId)
            {
                CloseStudioProgressWindow();
                _studioProgressId = id;
                _studioProgressDirectory = bridge.DirectoryPath;
                CreateStudioProgressWindow(name);
            }
            if (_studioProgressWindow == null) CreateStudioProgressWindow(name);
            if (_studioProgressBar != null) _studioProgressBar.Value = Math.Clamp(progress * 100.0, 0.0, 100.0);
            if (_studioProgressLabel != null) _studioProgressLabel.Text = displayName;
            if (_studioProgressStatus != null && _studioProgressStatus.Text != "正在取消…")
                _studioProgressStatus.Text = "进度 " + Math.Clamp(progress * 100.0, 0.0, 100.0).ToString("0", CultureInfo.InvariantCulture) + "%";
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void CreateStudioProgressWindow(string jobName)
    {
        var window = new Window
        {
            Title = "YeGuo P · 正在处理", Width = 440, MinWidth = 360, Height = 206, MinHeight = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false,
            ShowInTaskbar = false, Background = Brush("#F4F5F7")
        };
        DialogUiStyles.Apply(window);
        var label = new TextBlock { Text = string.IsNullOrWhiteSpace(jobName) ? "正在处理" : jobName, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var status = new TextBlock { Text = "正在准备…", FontSize = 12, Foreground = Brush("#596273") };
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 8, MinHeight = 8 };
        var cancel = new Button { Content = "取消操作", MinWidth = 88, Height = 32 };
        cancel.Click += (_, _) => RequestStudioProgressCancel();
        var layout = new StackPanel { Spacing = 14, Margin = new Thickness(24) };
        layout.Children.Add(label);
        layout.Children.Add(progress);
        layout.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        layout.Children.Add(buttons);
        window.Content = layout;
        window.Closing += (_, e) =>
        {
            if (_studioProgressAllowClose) return;
            e.Cancel = true;
            RequestStudioProgressCancel();
        };
        _studioProgressWindow = window;
        _studioProgressLabel = label;
        _studioProgressStatus = status;
        _studioProgressBar = progress;
        _studioProgressCancelButton = cancel;
        window.Show(this);
    }

    private bool _studioProgressCancelPending;
    private async void RequestStudioProgressCancel()
    {
        if (_studioProgressCancelPending || string.IsNullOrWhiteSpace(_studioProgressId) || string.IsNullOrWhiteSpace(_studioProgressDirectory)) return;
        _studioProgressCancelPending = true;
        string id = _studioProgressId;
        try
        {
            await WriteStudioProtocolFileAsync(Path.Combine(_studioProgressDirectory, "progress-cancel.txt"), _studioProgressId + "\n");
            if (_studioProgressId != id) return;
            if (_studioProgressStatus != null) _studioProgressStatus.Text = "正在取消…";
            if (_studioProgressCancelButton != null) _studioProgressCancelButton.IsEnabled = false;
        }
        catch (Exception ex) { CrashLog.Write("Studio progress cancel", ex); SetStudioStatusMessage("无法取消当前操作：" + ex.Message); }
        finally { _studioProgressCancelPending = false; }
    }

    private void CloseStudioProgressWindow()
    {
        if (_studioProgressWindow != null)
        {
            _studioProgressAllowClose = true;
            try { _studioProgressWindow.Close(); } catch { }
            _studioProgressAllowClose = false;
        }
        _studioProgressWindow = null;
        _studioProgressBar = null;
        _studioProgressLabel = null;
        _studioProgressStatus = null;
        _studioProgressCancelButton = null;
    }
    private void CheckStudioOptionsRequest(LibreSpriteBridge bridge)
    {
        try
        {
            string raw = LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "options-request.txt"));
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] lines = raw.Replace("\r", "").Split('\n');
            if (lines.Length < 3 || string.IsNullOrWhiteSpace(lines[0])) return;
            string id = lines[0];
            if (id == _studioOptionsRequest || _studioOptionsOpen) return;
            string kind = lines[1];
            if (kind is not ("gif" or "jpeg" or "webp")) return;
            if (!int.TryParse(lines[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count is < 1 or > 8 || lines.Length < count + 3) return;
            var values = new int[count];
            for (int i = 0; i < count; i++)
                if (!int.TryParse(lines[i + 3], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])) return;
            _studioOptionsRequest = id;
            _studioOptionsOpen = true;
            _ = ShowStudioFormatOptionsAsync(bridge.DirectoryPath, id, kind, values);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task ShowStudioFormatOptionsAsync(string directory, string id, string kind, int[] initial)
    {
        bool accepted = false;
        int[] values = initial.ToArray();
        try
        {
            string title = kind switch { "gif" => "GIF 导出设置", "jpeg" => "JPEG 导出设置", _ => "WebP 导出设置" };
            var dialog = new Window
            {
                Title = title, Width = 480, MinWidth = 380, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false,
                Background = Brush("#F4F5F7"), ShowInTaskbar = false
            };
            DialogUiStyles.Apply(dialog);
            var content = new StackPanel { Spacing = 14, Margin = new Thickness(24) };
            content.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeight.SemiBold });
            CheckBox? interlaced = null;
            CheckBox? loop = null;
            CheckBox? lossless = null;
            Slider? quality = null;
            Slider? compression = null;
            ComboBox? hint = null;
            ComboBox? preset = null;

            if (kind == "gif")
            {
                interlaced = new CheckBox { Content = "交错编码", IsChecked = initial[0] != 0 };
                loop = new CheckBox { Content = "动画循环播放", IsChecked = initial[1] != 0 };
                content.Children.Add(interlaced);
                content.Children.Add(loop);
            }
            else if (kind == "jpeg")
            {
                content.Children.Add(new TextBlock { Text = "图像质量（0–10）" });
                quality = new Slider { Minimum = 0, Maximum = 10, Value = Math.Clamp(initial[0], 0, 10), TickFrequency = 1, IsSnapToTickEnabled = true };
                content.Children.Add(quality);
                content.Children.Add(new TextBlock { Text = "数值越高，画质越好，文件通常也越大。", FontSize = 12, Foreground = Brush("#596273") });
            }
            else
            {
                lossless = new CheckBox { Content = "无损压缩", IsChecked = initial[0] != 0 };
                content.Children.Add(lossless);
                content.Children.Add(new TextBlock { Text = "质量（0–100）" });
                quality = new Slider { Minimum = 0, Maximum = 100, Value = Math.Clamp(initial[1], 0, 100), TickFrequency = 5, IsSnapToTickEnabled = false };
                content.Children.Add(quality);
                content.Children.Add(new TextBlock { Text = "压缩方法（0–9）" });
                compression = new Slider { Minimum = 0, Maximum = 9, Value = Math.Clamp(initial[2], 0, 9), TickFrequency = 1, IsSnapToTickEnabled = true };
                content.Children.Add(compression);
                content.Children.Add(new TextBlock { Text = "图像提示" });
                hint = new ComboBox { ItemsSource = new[] { "默认", "图片", "照片", "图表" }, SelectedIndex = Math.Clamp(initial[3], 0, 3) };
                content.Children.Add(hint);
                content.Children.Add(new TextBlock { Text = "图像预设" });
                preset = new ComboBox { ItemsSource = new[] { "默认", "图片", "照片", "绘图", "图标", "文本" }, SelectedIndex = Math.Clamp(initial[4], 0, 5) };
                content.Children.Add(preset);
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            var cancel = new Button { Content = "取消", MinWidth = 84, Height = 34 };
            var ok = new Button { Content = "导出", MinWidth = 84, Height = 34, Background = Brush("#252A34"), Foreground = Brush("#FFFFFF") };
            cancel.Click += (_, _) => dialog.Close(false);
            ok.Click += (_, _) => dialog.Close(true);
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            content.Children.Add(buttons);
            dialog.Content = content;
            dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(false); e.Handled = true; } };
            accepted = await dialog.ShowDialog<bool>(this);
            if (accepted)
            {
                if (kind == "gif")
                    values = new[] { interlaced?.IsChecked == true ? 1 : 0, loop?.IsChecked == true ? 1 : 0 };
                else if (kind == "jpeg")
                    values = new[] { (int)Math.Round(quality?.Value ?? 8) };
                else
                    values = new[]
                    {
                        lossless?.IsChecked == true ? 1 : 0,
                        (int)Math.Round(quality?.Value ?? 75),
                        (int)Math.Round(compression?.Value ?? 4),
                        hint?.SelectedIndex ?? 0,
                        preset?.SelectedIndex ?? 0
                    };
            }
        }
        catch (Exception ex) { SetStudioStatusMessage("格式设置窗口异常：" + ex.Message); accepted = false; }
        finally
        {
            try
            {
                string response = id + "\n" + (accepted ? "ok" : "cancel") + "\n" +
                    (accepted ? values.Length : 0).ToString(CultureInfo.InvariantCulture) + "\n" +
                    (accepted ? string.Join("\n", values.Select(v => v.ToString(CultureInfo.InvariantCulture))) + "\n" : "");
                await WriteStudioProtocolFileAsync(Path.Combine(directory, "options-response.txt"), response);
            }
            catch (Exception ex) { SetStudioStatusMessage("无法返回格式设置：" + ex.Message); }
            _studioOptionsOpen = false;
        }
    }
}