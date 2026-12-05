from pathlib import Path
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''    var bundleItems = DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"));'''
replacement='''    // Official-origin ZIP imports inherit the H5 CostumeConfig snapshot rather
    // than applying the same DIY render defaults to every official part.
    string officialMetaDir = Path.Combine(batchDir, "official-meta");
    Directory.CreateDirectory(officialMetaDir);
    File.WriteAllText(Path.Combine(officialMetaDir, "costume_render_meta.json"),
        "{\\\"f_clot001\\\":{\\\"coverHead\\\":true,\\\"displaytemplate\\\":false,\\\"useMask\\\":true,\\\"motionName\\\":\\\"official-motion\\\"}}");
    var inherited = DiyGarmentLibrary.ReadOfficialRenderSettings(officialMetaDir, "f_clot001");
    Check(inherited is { CoverHead: true, DisplayTemplate: false, UseMask: true, MotionName: "official-motion" } &&
        DiyGarmentLibrary.ReadOfficialRenderSettings(officialMetaDir, "f_clot999") == null,
        "official-origin DIY import can inherit the exact registered H5 CostumeConfig settings");
    var bundleItems = DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"));'''
assert needle in s;s=s.replace(needle,replacement)
p.write_text(s,"utf8")
print("added official CostumeConfig source inheritance regression")
