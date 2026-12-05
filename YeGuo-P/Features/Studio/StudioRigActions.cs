using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Interactivity;

namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private bool _studioRigGenerating;
    private async void GenerateStudioActions_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioRigGenerating) return;
        var bridge = _studioBridge;
        if (bridge == null || !_studioSessionProject || _studioPart is not ("clot" or "pant")) {
            SetStudioStatusMessage("先打开普通上衣或裤子模板，画好小人物正背基础图，再生成动作草稿。", 12000); return;
        }
        _studioRigGenerating = true; StudioGenerateActionsButton.IsEnabled = false;
        long documentId = 0, generation = -1; int sourceFrame = 1; string? snapshotCopy = null;
        try {
            await bridge.SendAsync("stop"); await bridge.SendAsync("transform-commit");
            using var initial = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
            var state = initial.RootElement;
            documentId = state.GetProperty("documentId").GetInt64(); generation = state.GetProperty("editGeneration").GetInt64(); sourceFrame = state.GetProperty("frame").GetInt32();
            string project = state.GetProperty("project").GetString() ?? "", manifest = Path.ChangeExtension(project, ".yeguo.json");
            if (!state.GetProperty("sessionProject").GetBoolean() || !File.Exists(manifest)) throw new InvalidOperationException("当前工程没有衣裤模板映射。");
            bool Matches() {
                if (_studioBridge != bridge) return false;
                using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
                return current.RootElement.GetProperty("documentId").GetInt64() == documentId && current.RootElement.GetProperty("editGeneration").GetInt64() == generation;
            }
            SetStudioStatusMessage("正在把正背基础图绑定到预设关节，生成独立动作草稿…", 30000);
            await bridge.SendAsync("frame", "1"); await bridge.SendAsync("snapshot");
            if (!Matches()) throw new InvalidOperationException("工程已变化，请重新生成；原画未覆盖。");
            long revision = bridge.Read()?.Revision ?? throw new InvalidOperationException("未收到基础图快照。");
            string snapshot = Path.Combine(bridge.DirectoryPath, "snapshot-" + revision);
            snapshotCopy = Path.Combine(bridge.DirectoryPath, "rig-source-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(snapshotCopy);
            foreach (string file in Directory.EnumerateFiles(snapshot)) File.Copy(file, Path.Combine(snapshotCopy, Path.GetFileName(file)));
            string neutral = Path.Combine(snapshotCopy, "neutral.png"), title = (ExternalEditorName.Text ?? "").Trim();
            var draft = await Task.Run(() => {
                PicaLayerExporter.Export(manifest, neutral, snapshotCopy);
                return ClothingRigGenerator.Create(neutral, WorkshopDirectory, manifest, title);
            });
            if (!Matches()) { SetStudioStatusMessage("原工程在生成期间发生变化，未切换画布。动作草稿已保留：" + draft.Project, 20000); return; }
            await bridge.SendAsync("frame", sourceFrame.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await bridge.SendAsync("open-document", Convert.ToHexString(Encoding.UTF8.GetBytes(draft.Project)));
            await EnsureStudioTemplateBindingAsync(bridge); SyncStudioInterface(bridge); await bridge.SendAsync("zoom", "fit");
            ExternalEditorName.Text = (title.Length == 0 ? "衣裤" : title) + " · 动作草稿";
            SetStudioStatusMessage($"已生成{draft.GeneratedFrames}个动作的正背草稿，原工程仍保留。逐帧检查袖口、膝肘接缝和遮挡，再保存ASE。", 20000);
        } catch (Exception ex) {
            if (_studioBridge == bridge && generation >= 0) {
                try {
                    using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
                    if (current.RootElement.GetProperty("documentId").GetInt64() == documentId && current.RootElement.GetProperty("editGeneration").GetInt64() == generation)
                        await bridge.SendAsync("frame", sourceFrame.ToString(System.Globalization.CultureInfo.InvariantCulture));
                } catch (Exception) { /* Original work remains in its existing document. */ }
            }
            SetStudioStatusMessage("未生成：" + ex.Message, 15000);
        } finally {
            _studioRigGenerating = false;
            if (_studioBridge != null) SyncStudioInterface(_studioBridge);
            StudioGenerateActionsButton.IsEnabled = _studioBridge != null && _studioSessionProject && (_studioPart is "clot" or "pant");
        }
    }
}
