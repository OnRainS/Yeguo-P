using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private bool _studioBindingBusy;

    // Called before ordinary interface synchronization, including tab switches.
    private async Task EnsureStudioTemplateBindingAsync(LibreSpriteBridge bridge)
    {
        if (_studioBindingBusy) return;
        using var document = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
        var state = document.RootElement;
        string project = state.GetProperty("project").GetString() ?? "";
        if ((Path.GetExtension(project).ToLowerInvariant() is not (".ase" or ".aseprite")) || !File.Exists(project)) return;
        // The engine reports whether the active document is actually pinned.
        // _lastTemplate is only a recent-file pointer and may already have changed during UI sync.
        if (!_studioReferenceSession && state.GetProperty("sessionProject").GetBoolean()) return;
        string manifest = Path.ChangeExtension(project, ".yeguo.json");
        if (!File.Exists(manifest)) return;
        long documentId = state.GetProperty("documentId").GetInt64();
        long generation = state.GetProperty("editGeneration").GetInt64();
        bool ContextMatches(bool requireGeneration) {
            if (_studioBridge != bridge) return false;
            using var current = JsonDocument.Parse(LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
            var value = current.RootElement;
            return value.GetProperty("documentId").GetInt64() == documentId &&
                value.GetProperty("project").GetString() == project &&
                (!requireGeneration || value.GetProperty("editGeneration").GetInt64() == generation);
        }
        string job = Guid.NewGuid().ToString("N");
        _studioBindingBusy = true;
        try {
            var metadata = await Task.Run(() => {
                using var meta = JsonDocument.Parse(File.ReadAllText(manifest)); var root = meta.RootElement;
                if (!root.TryGetProperty("canvas", out var canvas) || canvas.GetProperty("width").GetInt32() != 240 || canvas.GetProperty("height").GetInt32() != 250 ||
                    !root.TryGetProperty("part", out var partNode) || !DiyGarmentLibrary.Parts.Contains(partNode.GetString()) ||
                    !root.TryGetProperty("sex", out var sexNode) || (sexNode.GetString() is not ("m" or "f"))) return ((string Part, int Sex, string[] Layers)?)null;
                return (partNode.GetString()!, sexNode.GetString() == "m" ? 1 : 2,
                    root.GetProperty("layers").EnumerateArray().Where(x => x.GetProperty("export").GetBoolean()).Select(x => x.GetProperty("name").GetString()!).ToArray());
            });
            if (metadata is not { } binding || !ContextMatches(requireGeneration: true)) return;
            var (part, sex, layers) = binding;
            File.WriteAllLines(Path.Combine(bridge.DirectoryPath, "binding-" + job + ".txt"), new[] { project }.Concat(layers), new UTF8Encoding(false));
            await bridge.SendAsync("bind-template", $"{state.GetProperty("documentId").GetInt64()} {state.GetProperty("editGeneration").GetInt64()} {job}");
            if (!ContextMatches(requireGeneration: false)) return;
            _lastTemplate = project; _studioPart = part; _studioSex = sex; _studioReferenceSession = false;
            _studioSessionProject = true; _studioRevision = 0; _studioDraft = null; _studioInterfaceText = "";
            ExternalEditorPart.SelectedIndex = Array.IndexOf(DiyGarmentLibrary.Parts, part); ExternalEditorSex.SelectedIndex = sex;
            ExternalEditorName.Text = Path.GetFileNameWithoutExtension(project).Replace("素材_", "");
            Directory.CreateDirectory(WorkshopDirectory); File.WriteAllText(Path.Combine(WorkshopDirectory, "last-project.txt"), PortableData.StoreProjectPath(project));
            UpdateStudioResumeButton();
            RefreshStudioPreview();
        } finally {
            _studioBindingBusy = false;
            try { File.Delete(Path.Combine(bridge.DirectoryPath, "binding-" + job + ".txt")); } catch (IOException) { }
        }
    }
}
