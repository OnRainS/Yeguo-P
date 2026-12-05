from pathlib import Path
p=Path("DiyGarmentLibrary.cs");s=p.read_text("utf8")
needle='''        var entry = new DiyGarment
        {'''
assert needle in s
s=s.replace(needle,'''        // Original H5 ZIPs get their CostumeConfig from the same official config
        // snapshot as the normal outfit library. An explicitly imported DIY setting
        // from a YeGuo bundle takes priority. Never write into the official snapshot.
        renderSettings ??= ReadOfficialRenderSettings(dataFolder, sourceSymbolCode);
        var entry = new DiyGarment
        {''')
needle='''    public static DiyGarment Import(string pngPath, string name, string part, int sex,'''
assert needle in s
method='''    internal static DiyRenderSettings? ReadOfficialRenderSettings(string dataFolder, string? sourceCode)
    {
        if (string.IsNullOrWhiteSpace(sourceCode)) return null;
        string file = Path.Combine(dataFolder, "costume_render_meta.json");
        if (!File.Exists(file)) return null;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            if (!json.RootElement.TryGetProperty(sourceCode, out var config) ||
                config.ValueKind != JsonValueKind.Object) return null;
            static bool Flag(JsonElement node, string key) =>
                node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
            string? motion = config.TryGetProperty("motionName", out var m) &&
                m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            return new DiyRenderSettings(Flag(config, "coverHead"),
                Flag(config, "displaytemplate"), Flag(config, "useMask"), motion);
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

'''
s=s.replace(needle,method+needle)
p.write_text(s,"utf8")
print("official-import source metadata inheritance")
