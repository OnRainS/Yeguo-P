from pathlib import Path
p=Path("H5CostumePackageCodec.cs");s=p.read_text("utf8")
needle='''    public static H5PackageImage ExtractPrimaryImage(string zipPath, string outputPng)'''
assert needle in s
method='''    // Validate the actual H5 symbol graph, not merely a ZIP with the right filenames.
    // Animation packages may have more than one symbol and separate alpha references.
    internal static void ValidateOfficialLayout(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var dataEntry = archive.GetEntry("data.json")
            ?? throw new InvalidDataException("H5 ZIP 缺少 data.json");
        var libraryEntry = archive.GetEntry("library.json")
            ?? throw new InvalidDataException("H5 ZIP 缺少 library.json");
        JObject data, library;
        using (var input = new StreamReader(dataEntry.Open(), Encoding.UTF8))
            data = JObject.Parse(input.ReadToEnd());
        using (var input = new StreamReader(libraryEntry.Open(), Encoding.UTF8))
            library = JObject.Parse(input.ReadToEnd());
        if (data.Value<int?>("root") != 0 ||
            data["symbols"] is not JArray symbols || symbols.Count < 2 ||
            symbols.OfType<JObject>().All(x => x.Value<int?>("type") != 5))
            throw new InvalidDataException("H5 符号根节点结构不符合已验证的官方素材");
        if (library["assets"] is not JArray assets ||
            library["libraryArgs"] is not JArray args || args.Count < 2 ||
            (string?)args[0] != "data.json" ||
            (string?)args[1] != data.Value<string>("uuid") ||
            library.Value<string>("libraryType") != "swf.exporters.animate.AnimateLibrary")
            throw new InvalidDataException("H5 library.json 与 data.json 的资源库引用不匹配");
        foreach (var symbol in symbols.OfType<JObject>())
        {
            foreach (string property in new[] { "path", "alpha" })
            {
                string? path = symbol.Value<string>(property);
                if (!string.IsNullOrWhiteSpace(path) && archive.GetEntry(path) == null)
                    throw new InvalidDataException("H5 符号引用丢失：" + path);
            }
        }
        foreach (var asset in assets.OfType<JObject>())
        {
            string? path = asset.Value<string>("path");
            if (string.IsNullOrWhiteSpace(path) || archive.GetEntry(path) == null)
                throw new InvalidDataException("H5 素材清单引用丢失：" + path);
        }
        if (!symbols.OfType<JObject>().Any(x => x.Value<int?>("type") == 0 &&
            !string.IsNullOrWhiteSpace(x.Value<string>("className")) &&
            !string.IsNullOrWhiteSpace(x.Value<string>("path"))))
            throw new InvalidDataException("H5 ZIP 缺少可识别的服装图像符号");
    }

'''
s=s.replace(needle,method+needle)
needle='''                CreateSinglePackage(item, costumeFolder, packagePath);
                string relative ='''
replacement='''                CreateSinglePackage(item, costumeFolder, packagePath);
                ValidateOfficialLayout(packagePath);
                string relative ='''
assert needle in s;s=s.replace(needle,replacement)
p.write_text(s,"utf8")
print("H5 package graph validator integrated into export")
