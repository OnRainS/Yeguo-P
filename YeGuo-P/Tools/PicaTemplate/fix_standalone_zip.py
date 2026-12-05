from pathlib import Path
p=Path("DiyBatchImport.cs");s=p.read_text("utf8")
needle='''string name = nameOverride ?? info.Name ?? OfficialCostumeNameResolver.Resolve(info.Code) ?? "";'''
assert needle in s;s=s.replace(needle,'''string name = nameOverride ?? info.Name ?? OfficialCostumeNameResolver.Resolve(info.Code) ?? info.Code;''')
p.write_text(s,"utf8")
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''    var roundtripCandidates = DiyBatchImport.Scan(new[] { bundlePath }, Path.Combine(batchDir, "roundtrip-temp"));'''
replacement='''    var singleAsset = Path.Combine(batchDir, "cache",
        DiyGarmentLibrary.Code(DiyGarmentLibrary.Load(Path.Combine(batchDir, "data"))[0]), "asset.zip");
    Check(File.Exists(singleAsset), "individual DIY import generates its own official-structure asset.zip");
    var independentCandidates = DiyBatchImport.Scan(new[] { singleAsset },
        Path.Combine(batchDir, "individual-asset-scan"));
    Check(independentCandidates.Count == 1 &&
        independentCandidates[0].Name.Length > 0 &&
        independentCandidates[0].PackagePath != null,
        "standalone H5 asset.zip can be imported without a YeGuo-specific manifest");
    var roundtripCandidates = DiyBatchImport.Scan(new[] { bundlePath }, Path.Combine(batchDir, "roundtrip-temp"));'''
assert needle in s;s=s.replace(needle,replacement)
p.write_text(s,"utf8")
print("standalone H5 ZIP retains sensible fallback name and can roundtrip")
