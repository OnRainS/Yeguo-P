using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

internal sealed record CustomStudioTemplate(string Name, string Project, string Part, string Sex)
{
    public override string ToString() => Name + " · " + BeginnerStudyGuide.PartName(Part) + " · " + (Sex == "m" ? "男款" : "女款");
}

internal static class CustomStudioTemplates
{
    internal static string DirectoryPath => PortableData.Templates;

    internal static CustomStudioTemplate Validate(string project, string name)
    {
        string mapping = Path.ChangeExtension(project, ".yeguo.json");
        if (!File.Exists(project) || !File.Exists(mapping))
            throw new InvalidDataException("自制模板需要已保存的服装工程及同名映射文件，请先从服装模板开始制作。");
        using var metadata = JsonDocument.Parse(File.ReadAllText(mapping));
        var root = metadata.RootElement;
        var part = root.GetProperty("part").GetString();
        var sex = root.GetProperty("sex").GetString();
        var canvas = root.GetProperty("canvas");
        if (part == null || !DiyGarmentLibrary.Parts.Contains(part) || sex is not ("m" or "f") ||
            canvas.GetProperty("width").GetInt32() != 240 || canvas.GetProperty("height").GetInt32() != 250)
            throw new InvalidDataException("仅支持具有服装映射的标准分层工程。");
        string[] mapped = root.GetProperty("layers").EnumerateArray()
            .Where(x => x.GetProperty("export").GetBoolean()).Select(x => x.GetProperty("name").GetString() ?? "").ToArray();
        if (mapped.Length == 0 || mapped.Any(string.IsNullOrWhiteSpace) || mapped.Distinct(StringComparer.Ordinal).Count() != mapped.Length ||
            root.GetProperty("regions").GetArrayLength() == 0 ||
            root.GetProperty("regions").EnumerateArray().Any(x => !mapped.Contains(x.GetProperty("name").GetString(), StringComparer.Ordinal)))
            throw new InvalidDataException("服装绘制层或区域映射不完整。");
        // Check actual ASE layer names so an unrelated JSON file cannot stand in for a valid template.
        using var stream = File.OpenRead(project);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        if (stream.Length < 144) throw new InvalidDataException("工程文件不完整。");
        stream.Position = 4;
        if (reader.ReadUInt16() != 0xA5E0 || reader.ReadUInt16() == 0 ||
            reader.ReadUInt16() != 240 || reader.ReadUInt16() != 250 || reader.ReadUInt16() != 32)
            throw new InvalidDataException("工程尺寸或颜色模式与服装模板不匹配。");
        stream.Position = 128;
        long end = 128L + reader.ReadUInt32();
        if (end > stream.Length || end < 144 || reader.ReadUInt16() != 0xF1FA)
            throw new InvalidDataException("工程帧结构无效。");
        var names = new List<string>();
        stream.Position = 144;
        while (stream.Position < end)
        {
            long at = stream.Position;
            if (end - at < 6) throw new InvalidDataException("工程图层块无效。");
            uint size = reader.ReadUInt32(); ushort type = reader.ReadUInt16();
            if (size < 6 || at + size > end) throw new InvalidDataException("工程图层块长度无效。");
            if (type == 0x2004)
            {
                if (size < 24) throw new InvalidDataException("工程图层块无效。");
                stream.Position = at + 22;
                int length = reader.ReadUInt16();
                if (stream.Position + length > at + size) throw new InvalidDataException("工程图层名称无效。");
                names.Add(Encoding.UTF8.GetString(reader.ReadBytes(length)));
            }
            stream.Position = at + size;
        }
        if (mapped.Any(layer => names.Count(n => n == layer) != 1))
            throw new InvalidDataException("必要绘制层已被删除或重名，请先修复工程中的服装映射。");
        return new CustomStudioTemplate(name, project, part, sex);
    }

    internal static CustomStudioTemplate Save(string project, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > 48 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("模板名称需为一至四十八个有效字符。");
        var template = Validate(project, name);
        Directory.CreateDirectory(DirectoryPath);
        string final = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N"));
        string stage = final + ".tmp";
        Directory.CreateDirectory(stage);
        try
        {
            File.Copy(project, Path.Combine(stage, "template.ase"));
            File.Copy(Path.ChangeExtension(project, ".yeguo.json"), Path.Combine(stage, "template.yeguo.json"));
            File.WriteAllText(Path.Combine(stage, "name.txt"), name, new UTF8Encoding(false));
            Directory.Move(stage, final);
            return template with { Project = Path.Combine(final, "template.ase") };
        }
        catch
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            throw;
        }
    }

    internal static CustomStudioTemplate[] List()
    {
        if (!Directory.Exists(DirectoryPath)) return Array.Empty<CustomStudioTemplate>();
        var templates = new List<CustomStudioTemplate>();
        foreach (var folder in Directory.EnumerateDirectories(DirectoryPath))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) continue;
            try { templates.Add(Validate(Path.Combine(folder, "template.ase"), File.ReadAllText(Path.Combine(folder, "name.txt")).Trim())); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException) { }
        }
        return templates.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static string CreateWorkingCopy(CustomStudioTemplate template, string workshop)
    {
        Validate(template.Project, template.Name);
        Directory.CreateDirectory(workshop);
        var stem = string.Concat(template.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(stem)) stem = "自制模板";
        string target = Path.Combine(workshop, stem + "_" + Guid.NewGuid().ToString("N")[..8] + ".ase");
        try
        {
            File.Copy(template.Project, target);
            File.Copy(Path.ChangeExtension(template.Project, ".yeguo.json"), Path.ChangeExtension(target, ".yeguo.json"));
            return target;
        }
        catch
        {
            if (File.Exists(target)) File.Delete(target);
            throw;
        }
    }
}
