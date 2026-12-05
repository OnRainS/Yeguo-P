using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed record StudioAssetCopy(string Path, string Name, string? Part, int Sex, bool IsTemplate);

internal static class StudioAssetImporter
{
    // Always create an independent editable copy; never save back into the resource cache.
    internal static StudioAssetCopy Prepare(string source, string workspace, string? name = null, string? part = null, int sex = 0)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("找不到素材原文件，请先更新资源。", source);
        string extension = System.IO.Path.GetExtension(source).ToLowerInvariant();
        if (extension is not (".zip" or ".png" or ".gif" or ".ase" or ".aseprite"))
            throw new InvalidDataException("支持 PNG、GIF、ASE / ASEPRITE 和皮卡堂 H5 ZIP。");
        string folder = System.IO.Path.Combine(workspace, "ImportedAssets", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        if (part == null && extension == ".png") { var inferred = DiyBatchImport.Infer(source); part = inferred.Part; sex = inferred.Sex ?? sex; }
        string? animationCode = StudioAnimationImporter.SourceCode(source);
        if (part == null && extension == ".png" && animationCode != null) {
            var inferred = DiyBatchImport.Infer(animationCode + ".png"); part = inferred.Part; sex = inferred.Sex ?? sex;
        }
        bool template = false;
        string target;
        if (extension == ".zip") {
            target = System.IO.Path.Combine(folder, "material.png");
            var info = H5CostumePackageCodec.ExtractPrimaryImage(source, target);
            animationCode = info.Code;
            name ??= info.Name ?? info.Code; part ??= info.Part; sex = info.Sex is 1 or 2 ? info.Sex.Value : sex;
        } else {
            target = System.IO.Path.Combine(folder, "material" + extension);
            File.Copy(source, target);
            string manifest = System.IO.Path.ChangeExtension(source, ".yeguo.json");
            if (extension is ".ase" or ".aseprite" && File.Exists(manifest)) {
                using var document = JsonDocument.Parse(File.ReadAllText(manifest));
                var root = document.RootElement;
                bool supportedCanvas = false;
                if (root.TryGetProperty("canvas", out var canvas))
                {
                    int canvasWidth = canvas.GetProperty("width").GetInt32();
                    int canvasHeight = canvas.GetProperty("height").GetInt32();
                    supportedCanvas = (canvasWidth == 240 && canvasHeight == 250) ||
                                      (canvasWidth == 320 && canvasHeight == 250) ||
                                      (canvasWidth == 700 && canvasHeight == 840);
                }
                template = supportedCanvas &&
                    root.TryGetProperty("part", out var value) && Array.IndexOf(DiyGarmentLibrary.Parts, value.GetString()) >= 0 &&
                    root.TryGetProperty("sex", out var s) && s.GetString() is "m" or "f";
                if (template) {
                    part = root.GetProperty("part").GetString(); sex = root.GetProperty("sex").GetString() == "m" ? 1 : 2;
                    File.Copy(manifest, System.IO.Path.ChangeExtension(target, ".yeguo.json"));
                }
            }
        }
        if (!template && (extension is ".zip" or ".png") && part != null && DiyGarmentLibrary.Parts.Contains(part)) {
            string mapped = System.IO.Path.Combine(folder, "material.ase");
            if (!StudioAnimationImporter.TryCreate(source, target, animationCode, mapped, part, sex))
                StudioTemplateImporter.Create(target, mapped, part, sex);
            StudioPoseImporter.Append(mapped);
            target = mapped; template = true;
        }
        if (template) StudioPoseImporter.RefreshActorReferences(target);
        name ??= System.IO.Path.GetFileNameWithoutExtension(source);
        string stem = string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (stem.Length > 60) stem = stem[..60];
        if (stem.Length == 0) stem = "素材";
        string namedTarget = System.IO.Path.Combine(folder, "素材_" + stem + (template ? ".ase" : System.IO.Path.GetExtension(target)));
        File.Move(target, namedTarget);
        string copiedManifest = System.IO.Path.ChangeExtension(target, ".yeguo.json");
        if (template) File.Move(copiedManifest, System.IO.Path.ChangeExtension(namedTarget, ".yeguo.json"));
        target = namedTarget;
        // Provenance is intentionally not a garment mapping manifest.
        File.WriteAllText(System.IO.Path.Combine(folder, "source.json"), JsonSerializer.Serialize(new {
            version = 1, source = System.IO.Path.GetFullPath(source), name, part, sex,
            scope = template ? "yeguo-template" : "source-image", originalUnchanged = true
        }, new JsonSerializerOptions { WriteIndented = true }));
        return new(target, name, part, sex, template);
    }
}
