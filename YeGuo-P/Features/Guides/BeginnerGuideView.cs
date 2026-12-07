using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private int _beginnerLessonIndex;

    private void RefreshBeginnerLesson()
    {
        // The initial ComboBox selection may change before XAML fields are fully loaded.
        if (BeginnerLessonTitle == null || BeginnerLessonProgress == null) return;
        string part = TemplatePart;
        var lesson = BeginnerStudyGuide.Get(part, _beginnerLessonIndex);
        BeginnerLessonProgress.Text = $"第 {lesson.Index + 1} / {BeginnerStudyGuide.StageCount} 步";
        BeginnerLessonTitle.Text = lesson.Title;
        BeginnerLessonBody.Text = lesson.Body;
        BeginnerLessonTask.Text = lesson.Task;
        BeginnerLessonTip.Text = "注意：" + lesson.Tip;
        BeginnerLessonPrevious.IsEnabled = _beginnerLessonIndex > 0;
        BeginnerLessonNext.IsEnabled = _beginnerLessonIndex < BeginnerStudyGuide.StageCount - 1;
    }

    private void BeginnerPart_Changed(object? sender, SelectionChangedEventArgs e)
    {
        // ComboBox raises SelectionChanged during InitializeComponent; keep the
        // first-ever lesson on step 1 instead of jumping ahead before the UI opens.
        if (BeginnerLessonTitle == null || ExternalEditorPart == null) return;
        _beginnerLessonIndex = 1;
        RefreshBeginnerLesson();
    }

    private void BeginnerPrevious_Click(object? sender, RoutedEventArgs e)
    {
        _beginnerLessonIndex = Math.Max(0, _beginnerLessonIndex - 1);
        RefreshBeginnerLesson();
    }

    private void BeginnerNext_Click(object? sender, RoutedEventArgs e)
    {
        _beginnerLessonIndex = Math.Min(BeginnerStudyGuide.StageCount - 1, _beginnerLessonIndex + 1);
        RefreshBeginnerLesson();
    }

    private async void BeginnerCheck_Click(object? sender, RoutedEventArgs e)
    {
        string output = Path.Combine(ManagedCache.TemporaryDirectory,
            "yeguo-beginner-check-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            if (_lastTemplate == null || !File.Exists(_lastTemplate) ||
                !string.Equals(Path.GetExtension(_lastTemplate), ".ase",
                    StringComparison.OrdinalIgnoreCase))
            {
                LibreSpriteStatus.Text = "还没有绘图工程。请先点击「打开模板并绘制」，在 LibreSprite 中画好并按 Ctrl+S 保存。";
                _beginnerLessonIndex = 2;
                RefreshBeginnerLesson();
                return;
            }
            string manifest = Path.ChangeExtension(_lastTemplate, ".yeguo.json");
            if (!File.Exists(manifest))
                throw new FileNotFoundException("绘图工程缺少教程对应的转换配置。", manifest);
            string chosenPart = TemplatePart;
            using (var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest)))
            {
                string part = config.RootElement.GetProperty("part").GetString() ?? "";
                if (part != chosenPart)
                {
                    LibreSpriteStatus.Text = "当前模板和所选部位不一致。请切回原部位，或者重新打开相应模板。";
                    return;
                }
            }
            LibreSpriteStatus.Text = "正在检查保存后的像素图与必要区域…";
            string snapshotDirectory = await CaptureStudioSnapshotDirectoryAsync(saveDocument: true);
            await System.Threading.Tasks.Task.Run(() =>
                PicaLayerExporter.Export(manifest, output, snapshotDirectory));
            var result = DiyAtlasDraft.Inspect(output, chosenPart);
            if (result.CanWearInSimulator)
            {
                _beginnerLessonIndex = 6;
                RefreshBeginnerLesson();
                LibreSpriteStatus.Text =
                    "必要图像区域已齐全，点击「加入自制服装」后填写名称。" +
                    Environment.NewLine +
                    "注意：这只检查基本结构；还需要查看遮挡、动作和像素质量。";
            }
            else
            {
                _beginnerLessonIndex = 4;
                RefreshBeginnerLesson();
                LibreSpriteStatus.Text =
                    "还没画完：" + string.Join("、", result.Missing) +
                    Environment.NewLine +
                    "可以先加入自制服装试穿，缺失方向暂不显示；完全空白的图集不可入库。";
            }
        }
        catch (Exception ex)
        {
            SetStudioStatusMessage("绘制检查失败：" + ex.Message);
        }
        finally
        {
            try { if (File.Exists(output)) File.Delete(output); }
            catch (IOException) { /* temporary file can be cleaned by OS */ }
            catch (UnauthorizedAccessException) { /* do not hide the primary result */ }
        }
    }

    private void BeginnerOfficial_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string part = TemplatePart;
            string sex = ExternalEditorSex.SelectedIndex switch
            {
                1 => "m",
                2 => "f",
                _ => RenderState.Sex == 1 ? "m" : "f"
            };
            string root = ResourcePaths.CostumeCache;
            if (!Directory.Exists(root))
            {
                LibreSpriteStatus.Text =
                    "本机还没有官方 H5 素材缓存。先在 YeGuo 的资源更新功能中下载服装，再查看实样。";
                return;
            }
            // Only the app's own updated H5 cache is inspected, never the
            // decompiled repository or a third-party wrapper.
            var prefixes = new[] { sex + "_" + part, "u_" + part };
            string? zip = prefixes
                .SelectMany(prefix => Directory.EnumerateDirectories(root, prefix + "*",
                    SearchOption.TopDirectoryOnly))
                .Select(folder => Path.Combine(folder, "asset.zip"))
                .FirstOrDefault(File.Exists);
            if (zip == null)
            {
                LibreSpriteStatus.Text =
                    "没有找到这一类的官方 ZIP。请在资源管理中更新后重试；不要把示例练习当成官方原图。";
                return;
            }
            string code = Path.GetFileName(Path.GetDirectoryName(zip)!)!;
            string folderOut = Path.Combine(ManagedCache.TemporaryDirectory, "YeGuo-H5-Learning");
            Directory.CreateDirectory(folderOut);
            string imagePath = Path.Combine(folderOut, code + "-official-sheet.png");
            H5CostumePackageCodec.ExtractPrimaryImage(zip, imagePath);
            string imageMeta = Path.ChangeExtension(imagePath, ".yeguo.json");
            File.WriteAllText(imageMeta, "{\"part\":\"" + part + "\",\"sex\":\"" + sex + "\",\"layers\":[{\"name\":\"参考素材\",\"export\":true}]}");
            OpenLibreSpriteOrFolder(imagePath, true, part, sex == "m" ? 1 : 2);
            LibreSpriteStatus.Text = "官方实样：" + code +
                "。这里只打开素材图片副本，不改动官方 ZIP。" +
                Environment.NewLine +
                "对照左侧小人物方向和右侧大人物图，注意动作格与时间动画不同。";
        }
        catch (Exception ex)
        {
            SetStudioStatusMessage("读取官方素材失败：" + ex.Message);
        }
    }

    private void BeginnerExample_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string part = TemplatePart;
            string sex = ExternalEditorSex.SelectedIndex switch
            {
                1 => "m",
                2 => "f",
                _ => RenderState.Sex == 1 ? "m" : "f"
            };
            string name = $"yeguo_{part}_{sex}_practice.ase";
            string? example = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "PicaTemplate", name),
                Path.Combine(ResourceLocator.SourceRoot, "Tools", "PicaTemplate", "output", name)
            }.FirstOrDefault(File.Exists);
            if (example == null)
                throw new FileNotFoundException("没有找到练习案例工程，请重新编译包含 PicaTemplate 的版本。", name);

            // Open a disposable copy inside the YeGuo workbench so the bundled
            // practice project cannot be modified and never becomes _lastTemplate.
            string learningDir = Path.Combine(ManagedCache.TemporaryDirectory, "YeGuo-Learning");
            Directory.CreateDirectory(learningDir);
            string learningCopy = Path.Combine(learningDir, name);
            File.Copy(example, learningCopy, true);
            string sourceMeta = Path.ChangeExtension(example, ".yeguo.json");
            string learningMeta = Path.ChangeExtension(learningCopy, ".yeguo.json");
            if (File.Exists(sourceMeta)) File.Copy(sourceMeta, learningMeta, true);
            OpenLibreSpriteOrFolder(learningCopy, true, part, sex == "m" ? 1 : 2);
            LibreSpriteStatus.Text = "已打开" + BeginnerStudyGuide.PartName(part) +
                "练习范例。观察图层和像素位置，正式绘制请点击「打开模板并绘制」。";
        }
        catch (Exception ex)
        {
            SetStudioStatusMessage("打开练习范例失败：" + ex.Message);
        }
    }
}
