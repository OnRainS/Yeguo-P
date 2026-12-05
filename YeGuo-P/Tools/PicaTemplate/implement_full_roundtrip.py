from pathlib import Path
p=Path("DiyBatchImport.cs");s=p.read_text("utf8")
s=s.replace('''    string? PackagePath = null, string? PackageCode = null, string? YgCode = null);''','''    string? PackagePath = null, string? PackageCode = null, string? YgCode = null,
    DiyRenderSettings? RenderSettings = null);''')
s=s.replace('''if ((string?)bundle["format"] != "YeGuo.DIY.Bundle" || bundle.Value<int?>("version") != 1)''','''if ((string?)bundle["format"] != "YeGuo.DIY.Bundle" || bundle.Value<int?>("version") is not (1 or 2))''')
old='''                        result.Add(ScanH5Package(nestedPath, tempFolder, file + " / " + rel,
                            (string?)item["name"], (string?)item["part"], item.Value<int?>("sex")));'''
new='''                        var candidate = ScanH5Package(nestedPath, tempFolder, file + " / " + rel,
                            (string?)item["name"], (string?)item["part"], item.Value<int?>("sex"));
                        var config = item["renderConfig"] as Newtonsoft.Json.Linq.JObject;
                        result.Add(candidate with
                        {
                            YgCode = (string?)item["ygCode"] ?? candidate.YgCode,
                            RenderSettings = config == null ? null : new DiyRenderSettings(
                                config.Value<bool?>("coverHead") ?? false,
                                config.Value<bool?>("displaytemplate") ?? true,
                                config.Value<bool?>("useMask") ?? false,
                                config.Value<string>("motionName"))
                        });'''
assert old in s;s=s.replace(old,new)
s=s.replace('''                    candidate.PackagePath, candidate.PackageCode, candidate.YgCode);''','''                    candidate.PackagePath, candidate.PackageCode, candidate.YgCode,
                    candidate.RenderSettings);''')
p.write_text(s,"utf8")
p=Path("DiyGarmentLibrary.cs");s=p.read_text("utf8")
marker="internal sealed class DiyGarment\n"
assert marker in s;s=s.replace(marker,'''internal sealed record DiyRenderSettings(
    bool CoverHead, bool DisplayTemplate, bool UseMask, string? MotionName);

'''+marker)
s=s.replace('''string? sourcePackagePath = null, string? sourceSymbolCode = null, string? sourceYgCode = null)''','''string? sourcePackagePath = null, string? sourceSymbolCode = null, string? sourceYgCode = null,
        DiyRenderSettings? renderSettings = null)''')
old='''        var entry = new DiyGarment { Id = id, Serial = serial, Part = part, Sex = sex, Name = name, YgCode = publicCode };'''
new='''        var entry = new DiyGarment
        {
            Id = id, Serial = serial, Part = part, Sex = sex, Name = name, YgCode = publicCode,
            CoverHead = renderSettings?.CoverHead ?? false,
            DisplayTemplate = renderSettings?.DisplayTemplate ?? true,
            UseMask = renderSettings?.UseMask ?? false,
            MotionName = renderSettings?.MotionName
        };'''
assert old in s;s=s.replace(old,new)
p.write_text(s,"utf8")
p=Path("H5CostumePackageCodec.cs");s=p.read_text("utf8")
s=s.replace('''new JObject { ["type"] = 5, ["className"] = code + "_fla.MainTimeline", ["baseClassName"] = JValue.CreateNull(), ["frames"] = new JArray(new JObject()) },''','''new JObject { ["type"] = 5, ["frames"] = new JArray(new JObject()) },''')
# Do not accept an incomplete upstream package if failed validation; never silently fall through.
s=s.replace('''        if (File.Exists(originalZip) && TryRewriteOriginalPackage(originalZip, outputPath, item)) return;''','''        if (File.Exists(originalZip))
        {
            if (!TryRewriteOriginalPackage(originalZip, outputPath, item))
                throw new InvalidDataException("已有 H5 ZIP 不完整，无法安全保留官方符号和动画结构：" + originalZip);
            return;
        }''')
s=s.replace('''            if (source.GetEntry("data.json") == null) return false;''','''            if (source.GetEntry("data.json") == null || source.GetEntry("library.json") == null ||
                !source.Entries.Any(e => e.FullName.StartsWith("symbols/", StringComparison.OrdinalIgnoreCase)))
                return false;''')
p.write_text(s,"utf8")
print("roundtrip v1/v2 and local render settings, official data symbols shape")
