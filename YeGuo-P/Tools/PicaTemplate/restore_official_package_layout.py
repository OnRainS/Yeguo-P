from pathlib import Path
p=Path("H5CostumePackageCodec.cs");s=p.read_text("utf8")
# Move individual H5 package to official per-costume path in the portable bundle.
s=s.replace('string relative = "items/" + code + ".zip";','string relative = "costumes/" + code + "/asset.zip";')
# Store renderer configuration outside asset.zip, mirroring official separation of asset and CostumeConfig.
s=s.replace('''            var manifestItems = new JArray();
            using var output = ZipFile.Open(outputPath, ZipArchiveMode.Create);''','''            var manifestItems = new JArray();
            var renderMeta = new JObject();
            var indexItems = new JArray();
            var nameMap = new JObject();
            using var output = ZipFile.Open(outputPath, ZipArchiveMode.Create);''')
s=s.replace('''                manifestItems.Add(new JObject
                {
                    ["code"] = code, ["ygCode"] = WorkshopResourceIndex.YgCode(item), ["name"] = item.Name,
                    ["part"] = item.Part, ["sex"] = item.Sex, ["serial"] = item.Serial, ["package"] = relative
                });''','''                manifestItems.Add(new JObject
                {
                    ["code"] = code, ["ygCode"] = WorkshopResourceIndex.YgCode(item), ["name"] = item.Name,
                    ["part"] = item.Part, ["sex"] = item.Sex, ["serial"] = item.Serial, ["package"] = relative,
                    ["renderConfig"] = new JObject
                    {
                        ["coverHead"] = item.CoverHead, ["displaytemplate"] = item.DisplayTemplate,
                        ["useMask"] = item.UseMask, ["motionName"] = item.MotionName ?? ""
                    }
                });
                renderMeta[code] = new JObject
                {
                    ["type"] = item.Part, ["coverHead"] = item.CoverHead,
                    ["displaytemplate"] = item.DisplayTemplate, ["useMask"] = item.UseMask,
                    ["motionName"] = item.MotionName ?? ""
                };
                indexItems.Add(new JObject
                {
                    ["type"] = item.Id, ["serial"] = item.Serial, ["part"] = item.Part,
                    ["sex"] = item.Sex, ["logical"] = "player:" + WorkshopResourceIndex.YgCode(item),
                    ["url"] = relative, ["name"] = item.Name
                });
                nameMap[item.Id.ToString()] = item.Name;''')
s=s.replace('''            var bundle = new JObject { ["format"] = "YeGuo.DIY.Bundle", ["version"] = 1, ["items"] = manifestItems };
            var manifestEntry = output.CreateEntry("yeguo_bundle.json", CompressionLevel.Optimal);
            using var writer = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false));
            writer.Write(bundle.ToString(Newtonsoft.Json.Formatting.Indented));''','''            WriteEntry(output, "data/costume_render_meta.json",
                renderMeta.ToString(Newtonsoft.Json.Formatting.Indented));
            WriteEntry(output, "data/diy_garments.json",
                JsonConvert.SerializeObject(items, Newtonsoft.Json.Formatting.Indented));
            WriteEntry(output, "data/h5_costume_index.json",
                new JObject { ["items"] = indexItems }.ToString(Newtonsoft.Json.Formatting.Indented));
            WriteEntry(output, "data/costume_names.json",
                nameMap.ToString(Newtonsoft.Json.Formatting.Indented));
            var bundle = new JObject
            {
                ["format"] = "YeGuo.DIY.Bundle", ["version"] = 2,
                ["description"] = "Official-style H5 asset.zip layout with separate YeGuo local render metadata.",
                ["items"] = manifestItems
            };
            WriteEntry(output, "yeguo_bundle.json", bundle.ToString(Newtonsoft.Json.Formatting.Indented));''')
# Individual asset.zip should contain official H5 payload only; YeGuo metadata stays beside it.
s=s.replace('''        WriteEntry(archive, "yeguo_resource.json", ResourceManifest(item, code).ToString(Newtonsoft.Json.Formatting.Indented));
    }

    private static bool TryRewriteOriginalPackage''','''        // Keep local identity and CostumeConfig outside the official-format asset.zip.
    }

    private static bool TryRewriteOriginalPackage''')
s=s.replace('''            WriteEntry(output, "yeguo_resource.json", ResourceManifest(item, code).ToString(Newtonsoft.Json.Formatting.Indented));
            return true;''','''            return true;''')
p.write_text(s,"utf8")
print("bundle now uses per-costume asset.zip layout and separate render metadata")
