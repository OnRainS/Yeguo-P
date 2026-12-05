from pathlib import Path
p=Path("H5CostumePackageCodec.cs");s=p.read_text("utf8")
s=s.replace('''    private static void CreateSinglePackage(DiyGarment item, string costumeFolder, string outputPath)''','''    internal static void CreateSinglePackage(DiyGarment item, string costumeFolder, string outputPath)''')
p.write_text(s,"utf8")
p=Path("DiyGarmentLibrary.cs");s=p.read_text("utf8")
needle='''            File.WriteAllText(Path.Combine(dest, "player_override.flag"), "diy");'''
assert needle in s
s=s.replace(needle,'''            // Every completed DIY material also has a stand-alone H5-style asset.zip,
            // rather than only an intermediate PNG. The editor keeps source.png/ASE separate.
            if (sourcePackagePath == null)
                H5CostumePackageCodec.CreateSinglePackage(entry, costumeFolder,
                    Path.Combine(dest, "asset.zip"));
            File.WriteAllText(Path.Combine(dest, "player_override.flag"), "diy");''')
p.write_text(s,"utf8")
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
s=s.replace('''incomplete.Missing.Contains("正面头部方向帧") &&
          incomplete.Missing.Contains("背面头部方向帧")''','''incomplete.Missing.Contains(DiyAtlasDraft.Cell("dir-head-front").Label) &&
          incomplete.Missing.Contains(DiyAtlasDraft.Cell("dir-head-back").Label)''')
s=s.replace('''bundleArchive.GetEntry("yeguo_bundle.json") != null && bundleArchive.Entries.Count == 3,''','''bundleArchive.GetEntry("yeguo_bundle.json") != null &&
            bundleArchive.GetEntry("data/costume_render_meta.json") != null &&
            bundleArchive.Entries.Count == 7,''')
needle='''        Check(packageArchive.GetEntry("data.json") != null && packageArchive.GetEntry("library.json") != null &&
            packageArchive.Entries.Any(x => x.FullName.StartsWith("symbols/", StringComparison.OrdinalIgnoreCase)),
            "exported item follows H5 data/library/symbols structure");'''
replacement='''        Check(packageArchive.GetEntry("data.json") != null && packageArchive.GetEntry("library.json") != null &&
            packageArchive.Entries.Any(x => x.FullName.StartsWith("symbols/", StringComparison.OrdinalIgnoreCase)) &&
            packageArchive.GetEntry("yeguo_resource.json") == null &&
            packageArchive.Entries.Count == 3,
            "exported H5 item matches official minimal ZIP layout without injecting YeGuo metadata");
        var h5meta = Newtonsoft.Json.Linq.JObject.Parse(new StreamReader(packageArchive.GetEntry("data.json")!.Open()).ReadToEnd());
        var symbols = (Newtonsoft.Json.Linq.JArray)h5meta["symbols"]!;
        Check(symbols.Count == 2 && symbols[0]!["type"]!.Value<int>() == 5 &&
            symbols[0]!["className"] == null &&
            symbols[1]!["className"] != null,
            "minimal export matches official timeline and image symbol schema");'''
assert needle in s;s=s.replace(needle,replacement)
needle='''    Check(roundtripCandidates.Count == 2 && roundtripCandidates.All(x => x.PackagePath != null),
        "H5 bundle export can be read by the same batch importer");'''
replacement='''    Check(roundtripCandidates.Count == 2 && roundtripCandidates.All(x => x.PackagePath != null) &&
        roundtripCandidates.All(x => x.RenderSettings != null && x.RenderSettings.DisplayTemplate),
        "H5 v2 bundle roundtrips both original packages and render settings");'''
assert needle in s;s=s.replace(needle,replacement)
p.write_text(s,"utf8")
print("individual asset.zip created on import; tests updated")
