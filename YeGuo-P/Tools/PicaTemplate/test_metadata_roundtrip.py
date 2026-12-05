from pathlib import Path
p=Path("DiyGarmentLibrary.cs");s=p.read_text("utf8")
s=s.replace('''CostumePackageProcessor.ProcessOfficialZip(sourcePackagePath, code, part, dest, false, sourceSymbolCode)''','''CostumePackageProcessor.ProcessOfficialZip(sourcePackagePath, code, part, dest,
                    entry.UseMask, sourceSymbolCode)''')
s=s.replace('''CostumePackageProcessor.ProcessLooseImage(pngPath, code, part, dest);''','''CostumePackageProcessor.ProcessLooseImage(pngPath, code, part, dest, entry.UseMask);''')
p.write_text(s,"utf8")
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
old='''    H5CostumePackageCodec.ExportBundle(DiyGarmentLibrary.Load(Path.Combine(batchDir, "data")),
        Path.Combine(batchDir, "cache"), bundlePath);'''
new='''    var bundleItems = DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"));
    bundleItems[0].CoverHead = true;
    bundleItems[0].DisplayTemplate = false;
    bundleItems[0].UseMask = true;
    bundleItems[0].MotionName = "test-motion";
    H5CostumePackageCodec.ExportBundle(bundleItems,
        Path.Combine(batchDir, "cache"), bundlePath);'''
assert old in s;s=s.replace(old,new)
s=s.replace('''roundtripCandidates.All(x => x.RenderSettings != null && x.RenderSettings.DisplayTemplate),''','''roundtripCandidates.All(x => x.RenderSettings != null) &&
        roundtripCandidates.Any(x => x.RenderSettings is
            { CoverHead: true, DisplayTemplate: false, UseMask: true, MotionName: "test-motion" }),''')
needle='''    Check(roundtrip.Imported == 2 && reimportedDiy.Count == 2 &&
        reimportedDiy.All(x => originalDiy.Any(y => WorkshopResourceIndex.YgCode(x) == WorkshopResourceIndex.YgCode(y))),
        "DIY H5 package export/import roundtrip preserves portable yg identifiers");'''
newneedle='''    Check(roundtrip.Imported == 2 && reimportedDiy.Count == 2 &&
        reimportedDiy.All(x => originalDiy.Any(y => WorkshopResourceIndex.YgCode(x) == WorkshopResourceIndex.YgCode(y))),
        "DIY H5 package export/import roundtrip preserves portable yg identifiers");
    Check(reimportedDiy.Any(x => x.CoverHead && !x.DisplayTemplate && x.UseMask &&
        x.MotionName == "test-motion"),
        "H5 bundle roundtrip preserves non-default CostumeConfig-like render parameters");'''
assert needle in s;s=s.replace(needle,newneedle)
p.write_text(s,"utf8")
print("mask flags respected during import; test non-default render metadata")
