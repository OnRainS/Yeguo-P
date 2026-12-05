using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YeGuo.UI.Prototype;

internal sealed record StudioPalettePreset(
    string Id,
    string Name,
    string[] Colors,
    string? SourcePath = null,
    bool IsBuiltIn = true);

internal static class StudioPalettePresets
{
    internal static StudioPalettePreset Read(string path, bool builtIn = true)
    {
        string[] lines = File.ReadAllLines(path);
        if (lines.Length == 0 || lines[0].Trim() != "GIMP Palette")
            throw new InvalidDataException("GPL 调色板文件头无效。");

        string id = Path.GetFileNameWithoutExtension(path), name = id;
        var colors = new List<string>();
        foreach (string line in lines.Skip(1))
        {
            string text = line.Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            if (text.StartsWith("Name:", StringComparison.OrdinalIgnoreCase))
            {
                name = text[5..].Trim();
                continue;
            }
            if (text.StartsWith("Columns:", StringComparison.OrdinalIgnoreCase)) continue;
            var fields = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 ||
                !int.TryParse(fields[0], out int r) ||
                !int.TryParse(fields[1], out int g) ||
                !int.TryParse(fields[2], out int b) ||
                r is < 0 or > 255 || g is < 0 or > 255 || b is < 0 or > 255)
                throw new InvalidDataException("GPL 调色板包含无效颜色。");
            colors.Add($"#{r:X2}{g:X2}{b:X2}");
        }
        if (colors.Count == 0) throw new InvalidDataException("GPL 调色板没有颜色。");
        return new(id, name, colors.ToArray(), path, builtIn);
    }

    internal static StudioPalettePreset[] Load(string directory, bool builtIn = true)
    {
        if (!Directory.Exists(directory)) return Array.Empty<StudioPalettePreset>();
        var result = new List<StudioPalettePreset>();
        foreach (string path in Directory.EnumerateFiles(directory, "*.gpl"))
        {
            try { result.Add(Read(path, builtIn)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
        }
        return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static StudioPalettePreset[] LoadUser(string directory)
    {
        if (!Directory.Exists(directory)) return Array.Empty<StudioPalettePreset>();

        var result = new Dictionary<string, StudioPalettePreset>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(directory))
        {
            if (string.Equals(Path.GetFileNameWithoutExtension(path), "default", StringComparison.OrdinalIgnoreCase))
                continue;
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".gpl" or ".ase" or ".pal" or ".col")) continue;
            try
            {
                StudioPalettePreset item = extension == ".gpl"
                    ? Read(path, builtIn: false)
                    : new StudioPalettePreset(
                        Path.GetFileNameWithoutExtension(path),
                        Path.GetFileNameWithoutExtension(path),
                        Array.Empty<string>(),
                        path,
                        false);
                result[path] = item;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
        }
        return result.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
