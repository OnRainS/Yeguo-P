using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using SkiaSharp;
using System.Linq;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed record StudioAssetCopy(string Path, string Name, string? Part, int Sex, bool IsTemplate);

internal static class StudioAssetImporter
{
    internal static bool Supports(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".zip" or ".png" or ".gif" or ".ase" or ".aseprite" or ".jpg" or ".jpeg" or ".bmp" or ".webp";
    internal static bool SupportsReference(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp";

    // Always create an independent editable copy; never save back into the resource cache.
    internal static StudioAssetCopy Prepare(string source, string workspace, string? name = null, string? part = null, int sex = 0)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("找不到素材原文件，请先更新资源。", source);
        string extension = System.IO.Path.GetExtension(source).ToLowerInvariant();
        if (!Supports(source))
            throw new InvalidDataException("支持 PNG、GIF、JPG、BMP、WebP、ASE / ASEPRITE 和 H5 ZIP。");
        string folder = System.IO.Path.Combine(workspace, "ImportedAssets", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        bool explicitPart = part != null;
        bool standardAtlas = false;
        if (extension == ".png") {
            using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("无法读取 PNG 图片。");
            standardAtlas = codec.Info.Width == 700 && codec.Info.Height == 840;
        }
        if (part == null && standardAtlas) { var inferred = DiyBatchImport.Infer(source); part = inferred.Part; sex = inferred.Sex ?? sex; }
        string? animationCode = StudioAnimationImporter.SourceCode(source);
        if (part == null && standardAtlas && animationCode != null) {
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
            if (extension is ".jpg" or ".jpeg" or ".bmp" or ".webp") {
                using var bitmap = SKBitmap.Decode(source) ?? throw new InvalidDataException("无法读取图片。");
                using var image = SKImage.FromBitmap(bitmap);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                target = Path.Combine(folder, "material.png");
                File.WriteAllBytes(target, png.ToArray());
            } else File.Copy(source, target);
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
            // A garment-like filename is not enough to establish an atlas mapping.
            // Catalog imports may still supply real animation metadata for a compact image.
            try {
                bool animated = (extension == ".zip" || explicitPart) &&
                    StudioAnimationImporter.TryCreate(source, target, animationCode, mapped, part, sex);
                if (!animated && (extension == ".zip" || standardAtlas)) {
                    StudioTemplateImporter.Create(target, mapped, part, sex);
                    animated = true;
                }
                if (animated) {
                    StudioPoseImporter.Append(mapped);
                    target = mapped; template = true;
                }
            } catch (Exception ex) when (extension == ".png" && !explicitPart &&
                (ex is InvalidDataException or FileNotFoundException)) {
                // An arbitrary PNG remains editable even if a guessed category cannot be mapped.
                File.Delete(mapped);
                File.Delete(Path.ChangeExtension(mapped, ".yeguo.json"));
            }
        }
        if (template) { StudioPoseImporter.RefreshActorReferences(target); StudioPoseImporter.SharePortraitCels(target); }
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

    // A base image starts an ordinary full-size ASE project, with a locked
    // reference below an empty editable layer. No garment mapping is invented.
    internal static StudioAssetCopy PrepareReference(string source, string workspace, int sex)
    {
        if (!SupportsReference(source)) throw new InvalidDataException("底模支持 PNG、JPG、BMP、WebP 图片。");
        using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("无法读取底模图片。");
        int width = codec.Info.Width, height = codec.Info.Height;
        if (width < 1 || height < 1 || width > 65535 || height > 65535 || (long)width * height > 16_777_216)
            throw new InvalidDataException("底模画布最多支持 16777216 像素。");
        using var bitmap = SKBitmap.Decode(source) ?? throw new InvalidDataException("无法解码底模图片。");
        string name = Path.GetFileNameWithoutExtension(source);
        string folder = Path.Combine(workspace, "ImportedAssets", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string stem = name.Length > 60 ? name[..60] : name;
        string path = Path.Combine(folder, "底模_" + stem + ".ase");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(0); writer.Write((ushort)0xA5E0); writer.Write((ushort)1);
        writer.Write((ushort)width); writer.Write((ushort)height); writer.Write((ushort)32);
        writer.Write(1u); writer.Write((ushort)100); writer.Write(0u); writer.Write(0u);
        writer.Write(0u); writer.Write((ushort)256); writer.Write((byte)1); writer.Write((byte)1);
        writer.Write(new byte[128 - (int)stream.Position]);
        writer.Write(0); writer.Write((ushort)0xF1FA); writer.Write((ushort)3);
        writer.Write((ushort)100); writer.Write((ushort)0); writer.Write(3u);
        void Chunk(ushort type, Action<BinaryWriter> body) {
            long start = stream.Position; writer.Write(0); writer.Write(type); body(writer);
            long end = stream.Position; stream.Position = start; writer.Write((int)(end - start)); stream.Position = end;
        }
        void Layer(string label, ushort flags) => Chunk(0x2004, w => {
            w.Write(flags); for (int i = 0; i < 5; i++) w.Write((ushort)0);
            w.Write((byte)255); w.Write(new byte[3]); byte[] utf = Encoding.UTF8.GetBytes(label);
            w.Write((ushort)utf.Length); w.Write(utf);
        });
        Layer("参考底模", 1); // visible, locked
        Layer("绘制", 3); // visible, editable
        Chunk(0x2005, w => {
            w.Write((ushort)0); w.Write((short)0); w.Write((short)0); w.Write((byte)255);
            w.Write((ushort)2); w.Write(new byte[7]); w.Write((ushort)width); w.Write((ushort)height);
            using var z = new ZLibStream(stream, CompressionLevel.Fastest, true);
            z.Write(StudioActorPose.ReadRgba(bitmap));
        });
        int size = (int)stream.Length;
        stream.Position = 0; writer.Write(size); stream.Position = 128; writer.Write(size - 128); writer.Flush();
        File.WriteAllBytes(path, stream.ToArray());
        return new(path, name, null, sex, false);
    }
}
