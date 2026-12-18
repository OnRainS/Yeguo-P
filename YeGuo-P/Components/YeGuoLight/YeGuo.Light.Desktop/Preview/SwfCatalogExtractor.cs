using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace YeguoModules.Services.Catalog
{
    /// <summary>
    /// Lightweight, dependency-free extractor for the official Picatown config SWFs.
    /// It never executes ActionScript. It only decompresses the SWF container and reads
    /// text from DefineBinaryData tags / AVM2 ABC string pools / raw text fragments.
    /// </summary>
    public static class SwfCatalogExtractor
    {
        internal sealed class ExtractionResult
        {
            public int PropRows;
            public int ItemRows;
            public int CategoryRows;
            public int FishTextCandidates;
            public int FishRows;
            public int VehicleRows;
            public int FurnitureObjectCandidates;
            public int FurnitureRows;
            public string ReportPath;
            public bool Success { get { return PropRows > 0 && ItemRows > 0; } }
        }

        internal static ExtractionResult Extract(string remoteDirectory, string importDirectory)
        {
            Directory.CreateDirectory(importDirectory);
            var result = new ExtractionResult();
            var report = new StringBuilder();
            report.AppendLine("Yeguo SWF catalog extraction report");
            report.AppendLine("Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

            string propPath = Path.Combine(remoteDirectory, "propConfig.swf");
            string itemPath = Path.Combine(remoteDirectory, "itemConfig.swf");
            string goodsPath = Path.Combine(remoteDirectory, "goodsConfig.swf");
            string fishPath = Path.Combine(remoteDirectory, "fishConfig9.swf");
            string vehiclePath = Path.Combine(remoteDirectory, "vehicleConfig39.swf");
            string furniPath = Path.Combine(remoteDirectory, "furniConfig.swf");

            var propObjects = ReadSwfObjects(propPath, report);
            var itemObjects = ReadSwfObjects(itemPath, report);
            var goodsObjects = ReadSwfObjects(goodsPath, report);
            WriteRawObjectDump(Path.Combine(importDirectory, "picatown_prop_objects.json"), propObjects, "propConfig", report);
            WriteRawObjectDump(Path.Combine(importDirectory, "picatown_item_objects.json"), itemObjects, "itemConfig", report);
            WriteRawObjectDump(Path.Combine(importDirectory, "picatown_goods_objects.json"), goodsObjects, "goodsConfig", report);
            // fishConfig9 is intentionally included in the unified catalog extraction pass.
            // We persist its text sidecar now; a format-specific fish table decoder can consume
            // the same downloaded file without creating a second updater.
            var fishObjects = ReadSwfObjects(fishPath, report);
            WriteRawObjectDump(Path.Combine(importDirectory, "picatown_fish_objects.json"), fishObjects, "fishConfig9", report);
            var vehicleObjects = ReadSwfObjects(vehiclePath, report);
            WriteRawObjectDump(Path.Combine(importDirectory, "picatown_vehicle_objects.json"), vehicleObjects, "vehicleConfig39", report);
            var furniObjects = ReadSwfObjects(furniPath, report);
            result.FurnitureObjectCandidates = furniObjects.Count;
            WriteRawObjectDump(Path.Combine(importDirectory, "picatown_furniture_objects.json"), furniObjects, "furniConfig", report);

            // All inventory-domain config SWFs use the same local SWF/AVM2 reader. Decode every
            // downloaded family in one pass; format-specific import can then consume the staged CSV.
            var domainFiles = new[] {
                new[] { "decoConfig.swf", "decoration", "decoConfig" },
                new[] { "foodConfig8.swf", "food", "foodConfig8" },
                new[] { "ingredientConfig3.swf", "ingredient", "ingredientConfig3" },
                new[] { "dishConfig12.swf", "dish", "dishConfig12" },
                new[] { "petConfig.swf", "pet", "petConfig" },
                new[] { "animalConfig5.swf", "animal", "animalConfig5" },
                new[] { "flowerConfig4.swf", "flower", "flowerConfig4" },
                new[] { "cropConfig.swf", "crop", "cropConfig" }
            };
            foreach (var spec in domainFiles)
            {
                string path = Path.Combine(remoteDirectory, spec[0]);
                var objects = ReadSwfObjects(path, report);
                ReadSwfTexts(path, report);
                WriteRawObjectDump(Path.Combine(importDirectory, "picatown_" + spec[1] + "_objects.json"),
                    objects, spec[2], report);
                WriteDomainObjectCsv(Path.Combine(importDirectory, "picatown_" + spec[1] + "_config.csv"),
                    objects, spec[1], spec[2], report);
            }

            var propTexts = ReadSwfTexts(propPath, report);
            var itemTexts = ReadSwfTexts(itemPath, report);
            var goodsTexts = ReadSwfTexts(goodsPath, report);
            var fishTexts = ReadSwfTexts(fishPath, report);
            var vehicleTexts = ReadSwfTexts(vehiclePath, report);
            var furniTexts = ReadSwfTexts(furniPath, report);
            result.FishTextCandidates = fishTexts.Count;

            var props = ParsePropRows(propObjects, propTexts, report);
            var items = ParseItemRows(itemObjects, itemTexts, report);
            var cats = ParseCategoryRows(goodsObjects, goodsTexts, report);
            var fish = ParseFishRows(fishObjects, fishTexts, report);
            var vehicles = ParseVehicleRows(vehicleObjects, vehicleTexts, report);

            string propCsv = Path.Combine(importDirectory, "picatown_prop_records.csv");
            string itemCsv = Path.Combine(importDirectory, "picatown_item_config.csv");
            string goodsCsv = Path.Combine(importDirectory, "picatown_goods_categories.csv");
            string fishCsv = Path.Combine(importDirectory, "picatown_fish_config.csv");
            string vehicleCsv = Path.Combine(importDirectory, "picatown_vehicle_config.csv");
            string furniCsv = Path.Combine(importDirectory, "picatown_furni_config.csv");
            string furniCandidateReport = Path.Combine(importDirectory, "flash-furniture-config-candidates.txt");

            // The current Flash cache proves itemConfig/propConfig are AVM2 table SWFs, but
            // no furniture SWF name has been verified yet. Persist the known sibling assets and
            // search tokens instead of guessing a remote filename; this report is the hand-off
            // point for Flash loader/source evidence.
            File.WriteAllLines(furniCandidateReport, new[]
            {
                "status=verified-endpoint-awaiting-decoder",
                "h5=furniConfig.json",
                "known-flash=itemConfig.swf",
                "known-flash=propConfig.swf",
                "known-flash=goodsConfig.swf",
                "known-flash=furniConfig.swf",
                "search=furniConfig",
                "search=gridW",
                "search=baseLoc",
                "search=surfaceLoc",
                "flash-loader-evidence=PicaTown-Decompiled/clients/common/Swfloader.swf",
                "flash-entry-capture=PicaTown-Decompiled/captures/进入游戏.har",
                "flash-resource-index=PicaTown-Decompiled/notes/FLASH_SWF_RESOURCE_INDEX.md",
                "flash-har-extractor=PicaTown-Decompiled/tools/flash/extract_entry_har_urls.py",
                "flash-har-output=flash-entry-requests.md",
                "flash-furni-config=https://cct.picatown.com/fpktgame20120715/config/furniConfig.swf?v=20260910",
                "flash-furni-motion=https://cct.picatown.com/fpktgame20120715/config/furniMotion.swf?v=20260908",
                "flash-furni-res-base=https://cct.picatown.com/fpktgame20120715/res/furni/",
                "evidence=Flash entry HAR HTTP 200",
                "next=decode furniConfig.swf and correlate records with H5 furniConfig.json"
            }, new UTF8Encoding(false));

            // Flash furniConfig.swf is verified by the archived Flash entry HAR. Decode it in
            // the same extraction pass now, preserving text/object sidecars for the furniture
            // table decoder and H5/Flash field correlation. IMPORTANT: merely downloading a SWF
            // does not add rows to items.json; only decoded rows imported below can do that.
            // Preserve every decoded scalar furniConfig field in the CSV/facet.  Resource
            // identifiers (for example the code that selects res/furni/*.swf) are evidence owned
            // by furniConfig and must not be discarded merely because Map did not need them yet.
            // This also keeps future consumers from reopening the generated raw-object dump.
            int furnitureRows = WriteFurnitureRowsPreservingSchema(furniCsv, furniObjects, report);
            result.FurnitureRows = furnitureRows;

            if (props.Count > 0)
            {
                WriteCsv(propCsv, new[] { "type", "name", "bagClassID", "coin", "description" },
                    props.OrderBy(x => x.Id).Select(x => new[] { x.Id.ToString(CultureInfo.InvariantCulture), x.Name, x.BagClassId.ToString(CultureInfo.InvariantCulture), x.Coin.ToString(CultureInfo.InvariantCulture), x.Description }));
                result.PropRows = props.Count;
            }
            if (items.Count > 0)
            {
                WriteCsv(itemCsv, new[] { "type", "subType", "functionType", "code", "className", "vehicleType" },
                    items.OrderBy(x => x.Id).Select(x => new[] {
                        x.Id.ToString(CultureInfo.InvariantCulture), x.SubType, x.FunctionType, x.Code, x.ClassName,
                        x.VehicleType > 0 ? x.VehicleType.ToString(CultureInfo.InvariantCulture) : string.Empty }));
                result.ItemRows = items.Count;
            }
            if (cats.Count > 0)
            {
                WriteCsv(goodsCsv, new[] { "type", "name" },
                    cats.OrderBy(x => x.Key).Select(x => new[] { x.Key.ToString(CultureInfo.InvariantCulture), x.Value }));
                result.CategoryRows = cats.Count;
            }
            if (fishObjects.Count > 0)
            {
                // Preserve every decoded fishConfig field. The previous type/name projection threw
                // away gameplay data such as fishing-area/bait constraints before we had decoded
                // their semantics.
                WriteDomainObjectCsv(fishCsv, fishObjects, "fish", "fishConfig9", report);
                result.FishRows = fishObjects.Count;
            }
            else if (fish.Count > 0)
            {
                WriteCsv(fishCsv, new[] { "type", "name", "catalogKind", "source" },
                    fish.OrderBy(x => x.Key).Select(x => new[] { x.Key.ToString(CultureInfo.InvariantCulture), x.Value, "fish", "fishConfig9" }));
                result.FishRows = fish.Count;
            }
            if (vehicles.Count > 0)
            {
                WriteCsv(vehicleCsv, new[] { "type", "name", "life", "speed", "memberType", "fitPlace", "codeType", "rideMotion", "source" },
                    vehicles.OrderBy(x => x.CodeType).Select(x => new[] {
                        x.Type.ToString(CultureInfo.InvariantCulture), x.Name, x.Life.ToString(CultureInfo.InvariantCulture),
                        x.Speed.ToString(CultureInfo.InvariantCulture), x.MemberType.ToString(CultureInfo.InvariantCulture),
                        x.FitPlace.ToString(CultureInfo.InvariantCulture), x.CodeType.ToString(CultureInfo.InvariantCulture),
                        x.RideMotion, "vehicleConfig39" }));
                result.VehicleRows = vehicles.Count;
            }

            report.AppendLine();
            report.AppendLine("Parsed rows:");
            report.AppendLine("  propConfig: " + result.PropRows);
            report.AppendLine("  itemConfig: " + result.ItemRows);
            report.AppendLine("  goodsConfig categories: " + result.CategoryRows);
            report.AppendLine("  fishConfig9 records: " + result.FishRows);
            report.AppendLine("  fishConfig9 text candidates: " + result.FishTextCandidates);
            report.AppendLine("  vehicleConfig39 records: " + result.VehicleRows);
            report.AppendLine("  furniConfig AVM2 object candidates: " + result.FurnitureObjectCandidates);
            report.AppendLine("  furniConfig text candidates: " + furniTexts.Count);
            if (!result.Success)
            {
                report.AppendLine();
                report.AppendLine("Result: incomplete. No existing CSV was overwritten for a table that parsed zero rows.");
                report.AppendLine("The .strings.txt sidecars can be used to add a format-specific decoder without packet capture.");
            }
            else report.AppendLine("Result: usable import files generated.");

            result.ReportPath = Path.Combine(importDirectory, "swf-extraction-report.txt");
            File.WriteAllText(result.ReportPath, report.ToString(), new UTF8Encoding(false));
            return result;
        }

        private static void WriteRawObjectDump(string path, List<Dictionary<string, object>> objects, string source, StringBuilder report)
        {
            // Raw-first archive: do not require type/id/name and do not impose a schema. Every
            // object recovered from every DoABC method body is persisted exactly as interpreted.
            // This is the diagnostic/source dataset from which later typed tables are derived.
            var all = objects ?? new List<Dictionary<string, object>>();
            File.WriteAllText(path,
                Newtonsoft.Json.JsonConvert.SerializeObject(all, Newtonsoft.Json.Formatting.Indented),
                new UTF8Encoding(false));
            report.AppendLine(source + " raw AVM2 object dump: " + all.Count + " objects -> " + Path.GetFileName(path));
        }

        private static void WriteDomainObjectCsv(string path, List<Dictionary<string, object>> objects, string kind, string source, StringBuilder report)
        {
            var valid = (objects ?? new List<Dictionary<string, object>>()).Where(o =>
            {
                object v; int id;
                return (o.TryGetValue("type", out v) || o.TryGetValue("id", out v)) &&
                    v != null && int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out id) && id > 0;
            }).ToList();
            if (valid.Count == 0) { report.AppendLine(source + " decoded domain rows: 0"); return; }

            // Preserve the real schema of each SWF instead of forcing unrelated configs into the
            // generic item columns. Stable metadata is appended after all discovered AVM2 fields.
            var keys = valid.SelectMany(o => o.Keys).Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            if (!keys.Any(k => string.Equals(k, "type", StringComparison.OrdinalIgnoreCase)) &&
                keys.Any(k => string.Equals(k, "id", StringComparison.OrdinalIgnoreCase)))
                keys.RemoveAll(k => string.Equals(k, "id", StringComparison.OrdinalIgnoreCase));

            var header = new List<string> { "type" };
            header.AddRange(keys.Where(k => !string.Equals(k, "type", StringComparison.OrdinalIgnoreCase) &&
                                            !string.Equals(k, "id", StringComparison.OrdinalIgnoreCase)));
            header.Add("catalogKind"); header.Add("source");

            var rows = new List<string[]>();
            foreach (var o in valid)
            {
                object idv; if (!o.TryGetValue("type", out idv)) o.TryGetValue("id", out idv);
                var row = new List<string> { Convert.ToString(idv, CultureInfo.InvariantCulture) };
                foreach (var key in header.Skip(1).Take(header.Count - 3))
                {
                    object v; row.Add(o.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : string.Empty);
                }
                row.Add(kind); row.Add(source); rows.Add(row.ToArray());
            }
            WriteCsv(path, header.ToArray(), rows);
            report.AppendLine(source + " decoded domain rows with preserved fields: " + rows.Count + ", columns: " + header.Count);
        }

        private static List<string[]> ParseDomainRows(List<Dictionary<string, object>> objects, string kind, string source, StringBuilder report)
        {
            var rows = new List<string[]>();
            foreach (var o in objects ?? new List<Dictionary<string, object>>())
            {
                object idv;
                if (!o.TryGetValue("type", out idv)) o.TryGetValue("id", out idv);
                int id;
                if (idv == null || !int.TryParse(Convert.ToString(idv, CultureInfo.InvariantCulture), out id) || id <= 0) continue;
                object nv;
                string name = o.TryGetValue("name", out nv) && nv != null ? Convert.ToString(nv, CultureInfo.InvariantCulture) : string.Empty;
                rows.Add(new[] { id.ToString(CultureInfo.InvariantCulture), name, kind, source });
            }
            rows = rows.GroupBy(x => x[0]).Select(g => g.First()).OrderBy(x => int.Parse(x[0], CultureInfo.InvariantCulture)).ToList();
            report.AppendLine(source + " decoded domain rows: " + rows.Count);
            return rows;
        }

        private static int WriteFurnitureRowsPreservingSchema(string path, List<Dictionary<string, object>> objects, StringBuilder report)
        {
            var valid=(objects??new List<Dictionary<string,object>>()).Where(o=>{
                object idv; int id;
                return (o.TryGetValue("type",out idv)||o.TryGetValue("id",out idv))&&idv!=null&&
                    int.TryParse(Convert.ToString(idv,CultureInfo.InvariantCulture),out id)&&id>0&&
                    o.ContainsKey("gridW")&&o.ContainsKey("gridH");
            }).GroupBy(o=>{
                object idv;if(!o.TryGetValue("type",out idv))o.TryGetValue("id",out idv);
                return Convert.ToString(idv,CultureInfo.InvariantCulture);
            }).Select(g=>g.First()).ToList();
            if(valid.Count==0)
            {
                report.AppendLine("furniConfig decoded furniture rows: 0");
                return 0;
            }
            var keys=valid.SelectMany(o=>o.Keys).Where(k=>!string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k=>k,StringComparer.OrdinalIgnoreCase).ToList();
            var header=new List<string>{"type"};
            header.AddRange(keys.Where(k=>!string.Equals(k,"type",StringComparison.OrdinalIgnoreCase)&&
                                          !string.Equals(k,"id",StringComparison.OrdinalIgnoreCase)));
            header.Add("source");
            var rows=new List<string[]>();
            foreach(var o in valid)
            {
                object idv;if(!o.TryGetValue("type",out idv))o.TryGetValue("id",out idv);
                var row=new List<string>{Convert.ToString(idv,CultureInfo.InvariantCulture)};
                foreach(var key in header.Skip(1).Take(header.Count-2))
                {
                    object v;row.Add(o.TryGetValue(key,out v)&&v!=null?Convert.ToString(v,CultureInfo.InvariantCulture):string.Empty);
                }
                row.Add("furniConfig");rows.Add(row.ToArray());
            }
            WriteCsv(path,header,rows.OrderBy(x=>x[0],StringComparer.Ordinal));
            report.AppendLine("furniConfig decoded furniture rows with preserved fields: "+rows.Count+", columns: "+header.Count);
            return rows.Count;
        }

        private static List<string[]> ParseFurnitureRows(List<Dictionary<string, object>> objects, StringBuilder report)
        {
            var rows = new List<string[]>();
            foreach (var o in objects ?? new List<Dictionary<string, object>>())
            {
                object idv;
                if (!o.TryGetValue("type", out idv)) o.TryGetValue("id", out idv);
                int id;
                if (idv == null || !int.TryParse(Convert.ToString(idv, CultureInfo.InvariantCulture), out id) || id <= 0) continue;
                object gw, gh;
                if (!o.TryGetValue("gridW", out gw) || !o.TryGetValue("gridH", out gh)) continue;
                Func<string,string> val = key => { object v; return o.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : string.Empty; };
                rows.Add(new[] { id.ToString(CultureInfo.InvariantCulture), val("name"), val("gridW"), val("gridH"), val("position"), val("baseLoc"), val("surfaceLoc"), val("functionType"), val("map"), "furniConfig" });
            }
            report.AppendLine("furniConfig decoded furniture rows: " + rows.Count);
            return rows;
        }

        private static List<string> ReadSwfTexts(string path, StringBuilder report)
        {
            var texts = new List<string>();
            if (!File.Exists(path))
            {
                report.AppendLine(Path.GetFileName(path) + ": missing");
                return texts;
            }
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                byte[] swf = DecompressSwf(raw);
                int abcCount = 0, binaryCount = 0;
                foreach (var tag in EnumerateTags(swf))
                {
                    if (tag.Code == 87 && tag.Data.Length > 6)
                    {
                        binaryCount++;
                        byte[] payload = new byte[tag.Data.Length - 6];
                        Buffer.BlockCopy(tag.Data, 6, payload, 0, payload.Length);
                        AddTextCandidates(payload, texts);
                    }
                    else if (tag.Code == 82 && tag.Data.Length > 5)
                    {
                        abcCount++;
                        int p = 4;
                        while (p < tag.Data.Length && tag.Data[p] != 0) p++;
                        if (p < tag.Data.Length) p++;
                        if (p < tag.Data.Length)
                        {
                            byte[] abc = new byte[tag.Data.Length - p];
                            Buffer.BlockCopy(tag.Data, p, abc, 0, abc.Length);
                            try { texts.AddRange(ReadAbcStrings(abc)); } catch { }
                            AddTextCandidates(abc, texts);
                        }
                    }
                }
                AddTextCandidates(swf, texts);
                texts = texts.Where(x => !string.IsNullOrWhiteSpace(x)).Select(NormalizeText).Where(x => x.Length > 0).Distinct().ToList();

                string sidecar = path + ".strings.txt";
                File.WriteAllLines(sidecar, texts.OrderByDescending(x => x.Length), new UTF8Encoding(false));
                report.AppendLine(Path.GetFileName(path) + ": " + raw.Length + " bytes, " + abcCount + " DoABC, " + binaryCount + " DefineBinaryData, " + texts.Count + " text candidates");
            }
            catch (Exception ex)
            {
                report.AppendLine(Path.GetFileName(path) + ": ERROR " + ex.Message);
            }
            return texts;
        }

        private static string NormalizeText(string text)
        {
            if (text == null) return string.Empty;
            text = text.Replace("\0", string.Empty).Trim();
            return text;
        }

        private static byte[] DecompressSwf(byte[] raw)
        {
            if (raw == null || raw.Length < 8) throw new InvalidDataException("SWF too short");
            string sig = Encoding.ASCII.GetString(raw, 0, 3);
            if (sig == "FWS") return raw;
            if (sig == "ZWS") throw new NotSupportedException("LZMA-compressed ZWS is not supported by the built-in extractor");
            if (sig != "CWS") throw new InvalidDataException("Unknown SWF signature: " + sig);

            // CWS stores an RFC1950 zlib stream after the 8-byte SWF header.
            // The target .NET Framework DeflateStream consumes the raw RFC1951 payload,
            // so strip the 2-byte zlib header and the 4-byte Adler32 trailer.
            int start = 8;
            int count = raw.Length - 8;
            if (count < 6 || (raw[start] & 0x0F) != 8 || (((raw[start] << 8) + raw[start + 1]) % 31) != 0)
                throw new InvalidDataException("Invalid CWS zlib stream");
            start += 2;
            count -= 6;
            using (var input = new MemoryStream(raw, start, count, false))
            using (var z = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                output.WriteByte((byte)'F'); output.WriteByte((byte)'W'); output.WriteByte((byte)'S');
                output.Write(raw, 3, 5);
                z.CopyTo(output);
                byte[] result = output.ToArray();
                // SWF FileLength is the uncompressed length, including the 8-byte header.
                uint declared = (uint)(raw[4] | (raw[5] << 8) | (raw[6] << 16) | (raw[7] << 24));
                if (declared >= 8 && result.Length != declared)
                    throw new InvalidDataException("CWS length mismatch: declared=" + declared + ", actual=" + result.Length);
                return result;
            }
        }

        private sealed class SwfTag { public int Code; public byte[] Data; }

        internal static bool TryReadFurnitureBitmapMaxSize(string path, out int width, out int height, out string diagnostic)
        {
            return TryReadFurnitureBitmapMaxSizeCore(()=>string.IsNullOrWhiteSpace(path)||!File.Exists(path)?null:File.ReadAllBytes(path),out width,out height,out diagnostic);
        }
        internal static bool TryReadFurnitureSourceMaxSize(GameVisualAssetSource source,out int width,out int height,out string diagnostic)
        {
            return TryReadFurnitureBitmapMaxSizeCore(()=>source==null?null:source.ReadAllBytes(),out width,out height,out diagnostic);
        }
        private static bool TryReadFurnitureBitmapMaxSizeCore(Func<byte[]> read,out int width,out int height,out string diagnostic)
        {
            width = height = 0;
            diagnostic = null;

            try
            {
                byte[] raw=read();if(raw==null){diagnostic="resource missing";return false;}byte[] swf=DecompressSwf(raw);
                var bitmapSizes = new Dictionary<int, Tuple<int, int>>();
                var furnitureSymbols = new HashSet<int>();
                foreach (var tag in EnumerateTags(swf))
                {
                    // DefineBitsLossless / DefineBitsLossless2: UI16 id, UI8 format, UI16 width, UI16 height.
                    if ((tag.Code == 20 || tag.Code == 36) && tag.Data != null && tag.Data.Length >= 7)
                    {
                        int p = 0; int id = ReadU16(tag.Data, ref p); p++; // bitmap format
                        int w = ReadU16(tag.Data, ref p); int h = ReadU16(tag.Data, ref p);
                        if (id > 0 && w > 0 && h > 0) bitmapSizes[id] = Tuple.Create(w, h);
                    }
                    // SymbolClass maps the generated BitmapData subclasses (code_3_01 etc.) to bitmap ids.
                    else if (tag.Code == 76 && tag.Data != null && tag.Data.Length >= 2)
                    {
                        int p = 0; int count = ReadU16(tag.Data, ref p);
                        for (int i = 0; i < count && p + 2 <= tag.Data.Length; i++)
                        {
                            int id = ReadU16(tag.Data, ref p); int start = p;
                            while (p < tag.Data.Length && tag.Data[p] != 0) p++;
                            string name = Encoding.UTF8.GetString(tag.Data, start, p - start); if (p < tag.Data.Length) p++;
                            if (id > 0 && Regex.IsMatch(name ?? string.Empty, @"_[1357]_[0-9]+$", RegexOptions.IgnoreCase)) furnitureSymbols.Add(id);
                        }
                    }
                }
                IEnumerable<KeyValuePair<int, Tuple<int, int>>> selected = furnitureSymbols.Count > 0
                    ? bitmapSizes.Where(x => furnitureSymbols.Contains(x.Key)) : bitmapSizes;
                var selectedList = selected.ToList();

                // Older functional furniture SWFs can expose generated symbol ids that do not
                // match the single embedded bitmap id. For metadata-only geometry, a SWF with
                // exactly one bitmap is unambiguous even when SymbolClass ids do not line up.
                if (selectedList.Count == 0 && bitmapSizes.Count == 1)
                    selectedList = bitmapSizes.ToList();

                int countSelected = 0;
                foreach (var pair in selectedList) { countSelected++; width = Math.Max(width, pair.Value.Item1); height = Math.Max(height, pair.Value.Item2); }
                diagnostic = "bitmap tags=" + bitmapSizes.Count + ", furniture symbols=" + furnitureSymbols.Count + ", selected=" + countSelected + ", max=" + width + "x" + height;
                return countSelected > 0 && width > 0 && height > 0;
            }
            catch (Exception ex) { diagnostic = ex.Message; return false; }
        }


        public sealed class SwfBitmapFrame
        {
            public int Width;
            public int Height;
            public byte[] Bgra32;
            public string SymbolName;
        }

        public static bool TryReadFurnitureBitmapFrame(string path,string code,int direction,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadFurnitureBitmapFrameCore(()=>File.ReadAllBytes(path),code,direction,null,false,1,out frame,out diagnostic);
        }

        public static bool TryReadFlashFurnitureFrame(string path,string code,int direction,int directionMode,bool symmetric,int step,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadFurnitureBitmapFrameCore(()=>File.ReadAllBytes(path),code,direction,directionMode,symmetric,step,out frame,out diagnostic);
        }

        public static bool TryReadFurnitureSourceFrame(GameVisualAssetSource source,string code,int direction,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadFurnitureBitmapFrameCore(()=>source==null?null:source.ReadAllBytes(),code,direction,null,false,1,out frame,out diagnostic);
        }
        public static bool TryReadFlashFurnitureSourceFrame(GameVisualAssetSource source,string code,int direction,int directionMode,bool symmetric,int step,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadFurnitureBitmapFrameCore(()=>source==null?null:source.ReadAllBytes(),code,direction,directionMode,symmetric,step,out frame,out diagnostic);
        }

        private static void ReadBitmapSymbols(byte[] swf,out Dictionary<int,SwfTag> bitmapTags,out Dictionary<int,string> symbols)
        {
                bitmapTags=new Dictionary<int,SwfTag>();
                symbols=new Dictionary<int,string>();
                foreach(var tag in EnumerateTags(swf))
                {
                    if((tag.Code==20||tag.Code==36)&&tag.Data!=null&&tag.Data.Length>=7)
                    {
                        int p=0;int id=ReadU16(tag.Data,ref p);
                        if(id>0)bitmapTags[id]=tag;
                    }
                    else if(tag.Code==76&&tag.Data!=null&&tag.Data.Length>=2)
                    {
                        int p=0;int count=ReadU16(tag.Data,ref p);
                        for(int i=0;i<count&&p+2<=tag.Data.Length;i++)
                        {
                            int id=ReadU16(tag.Data,ref p);int start=p;
                            while(p<tag.Data.Length&&tag.Data[p]!=0)p++;
                            string name=Encoding.UTF8.GetString(tag.Data,start,p-start);if(p<tag.Data.Length)p++;
                            if(id>0)symbols[id]=name;
                        }
                    }
                }
        }

        // BitmapData exports in the original Flash SWF use the same exact class
        // names as the H5 ZIP. No first-bitmap or approximate-name fallback.
        public static bool TryReadFlashSymbolSourceFrame(GameVisualAssetSource source,string symbolName,bool flipX,out SwfBitmapFrame frame,out string diagnostic)
        {
            frame=null;diagnostic=null;
            if(source==null||string.IsNullOrWhiteSpace(symbolName))return false;
            try
            {
                byte[] raw=source.ReadAllBytes();
                if(raw==null){diagnostic="resource missing";return false;}
                Dictionary<int,SwfTag> tags;Dictionary<int,string> symbols;
                ReadBitmapSymbols(DecompressSwf(raw),out tags,out symbols);
                foreach(var symbol in symbols)
                {
                    SwfTag tag;
                    if(!string.Equals(symbol.Value,symbolName,StringComparison.Ordinal)||!tags.TryGetValue(symbol.Key,out tag))continue;
                    if(!TryDecodeLosslessBitmap(tag,out frame))continue;
                    frame.SymbolName=symbol.Value;
                    if(flipX)FlipBgraHorizontal(frame.Bgra32,frame.Width,frame.Height);
                    diagnostic="Flash symbol="+symbol.Value;
                    return true;
                }
                diagnostic="Flash symbol missing: "+symbolName;
                return false;
            }
            catch(Exception ex){diagnostic=ex.Message;return false;}
        }

        private static bool TryReadFurnitureBitmapFrameCore(Func<byte[]> read,string code,int direction,int? directionMode,bool symmetric,int step,out SwfBitmapFrame frame,out string diagnostic)
        {
            frame=null;diagnostic=null;

            try
            {
                byte[] raw=read();if(raw==null){diagnostic="resource missing";return false;}byte[] swf=DecompressSwf(raw);
                Dictionary<int,SwfTag> bitmapTags;Dictionary<int,string> symbols;
                ReadBitmapSymbols(swf,out bitmapTags,out symbols);
                int sourceDir=(direction==1||direction==7)?7:3;
                bool flip=direction==1||direction==5;
                string prefix=(code??string.Empty)+"_"+sourceDir+"_";
                var candidates=symbols.Where(x=>x.Value!=null&&x.Value.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)
                    &&Regex.IsMatch(x.Value,@"_[0-9]+$",RegexOptions.IgnoreCase))
                    .OrderBy(x=>x.Value,StringComparer.OrdinalIgnoreCase).ToList();
                if(candidates.Count==0)
                {
                    candidates=symbols.Where(x=>x.Value!=null&&Regex.IsMatch(x.Value,@"_[1357]_[0-9]+$",RegexOptions.IgnoreCase))
                        .OrderBy(x=>x.Value,StringComparer.OrdinalIgnoreCase).ToList();
                }
                if(directionMode.HasValue)
                {
                    int dir=direction==1||direction==3||direction==5||direction==7?direction:3;
                    int mode=directionMode.Value;
                    if(dir!=3&&mode!=4&&!(dir==5&&(mode==1||mode==2)))
                    {diagnostic="direction not supported by Flash furniConfig";return false;}
                    flip=(dir==5&&(mode==1||symmetric))||(dir==1&&symmetric);
                    int requested=flip?(dir==1?7:3):dir;
                    string symbol=code+"_"+requested+"_";
                    string exact=symbol+Math.Max(1,step).ToString("00",System.Globalization.CultureInfo.InvariantCulture);
                    candidates=symbols.Where(x=>string.Equals(x.Value,exact,StringComparison.Ordinal)).ToList();
                    // Flash reuses the first frame only when a requested _3_ or _7_ frame is absent.
                    if(candidates.Count==0&&step>1&&(requested==3||requested==7))
                        candidates=symbols.Where(x=>string.Equals(x.Value,symbol+"01",StringComparison.Ordinal)).ToList();
                    if(candidates.Count==0){diagnostic="Flash symbol missing: "+exact;return false;}
                }
                foreach(var candidate in candidates)
                {
                    SwfTag tag;if(!bitmapTags.TryGetValue(candidate.Key,out tag))continue;
                    SwfBitmapFrame decoded;
                    if(TryDecodeLosslessBitmap(tag,out decoded))
                    {
                        decoded.SymbolName=candidate.Value;
                        if(flip)FlipBgraHorizontal(decoded.Bgra32,decoded.Width,decoded.Height);
                        frame=decoded;
                        diagnostic="symbol="+candidate.Value+", "+decoded.Width+"x"+decoded.Height+(flip?", flipX":"");
                        return true;
                    }
                }
                diagnostic="no decodable furniture bitmap";
                return false;
            }
            catch(Exception ex){diagnostic=ex.Message;return false;}
        }


        public static bool TryReadH5ZipSymbolFrame(string zipPath,string symbolName,bool flipX,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadH5ZipSymbolFrameCore(()=>string.IsNullOrWhiteSpace(zipPath)||!File.Exists(zipPath)?null:File.OpenRead(zipPath),symbolName,flipX,out frame,out diagnostic);
        }
        public static bool TryReadH5ZipSymbolSourceFrame(GameVisualAssetSource source,string symbolName,bool flipX,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadH5ZipSymbolFrameCore(()=>source==null?null:source.OpenRead(),symbolName,flipX,out frame,out diagnostic);
        }
        private static bool TryReadH5ZipSymbolFrameCore(Func<Stream> open,string symbolName,bool flipX,out SwfBitmapFrame frame,out string diagnostic)
        {
            frame=null;diagnostic=null;

            if(string.IsNullOrWhiteSpace(symbolName)){diagnostic="symbol missing";return false;}
            try
            {
                using(var input=open())
                using(var archive=input==null?null:new ZipArchive(input,ZipArchiveMode.Read))
                {
                    if(archive==null){diagnostic="resource missing";return false;}
                    var dataEntry=archive.GetEntry("data.json");
                    if(dataEntry==null){diagnostic="data.json missing";return false;}
                    string dataText;
                    using(var sr=new StreamReader(dataEntry.Open(),Encoding.UTF8,true))dataText=sr.ReadToEnd();
                    var data=Newtonsoft.Json.Linq.JObject.Parse(dataText);
                    var symbols=data["symbols"] as Newtonsoft.Json.Linq.JArray;
                    if(symbols==null){diagnostic="symbols missing";return false;}
                    var symbol=symbols.OfType<Newtonsoft.Json.Linq.JObject>()
                        .FirstOrDefault(candidate=>string.Equals((string)candidate["className"],symbolName,StringComparison.OrdinalIgnoreCase)
                            &&!string.IsNullOrWhiteSpace((string)candidate["path"]));
                    if(symbol==null){diagnostic="symbol not found: "+symbolName;return false;}

                    Newtonsoft.Json.Linq.JObject atlas=null;
                    var atlasMapEntry=archive.GetEntry("atlas_map.json");
                    if(atlasMapEntry!=null)
                    {
                        string atlasText;
                        using(var sr=new StreamReader(atlasMapEntry.Open(),Encoding.UTF8,true))atlasText=sr.ReadToEnd();
                        atlas=Newtonsoft.Json.Linq.JObject.Parse(atlasText);
                    }

                    string symbolPath=(string)symbol["path"];
                    int x=0,y=0,w=0,h=0;ZipArchiveEntry imageEntry=null;
                    if(atlas!=null)
                    {
                        var info=atlas[symbolPath] as Newtonsoft.Json.Linq.JObject;
                        if(info==null){diagnostic="atlas entry missing: "+symbolPath;return false;}
                        x=(int?)info["x"]??0;y=(int?)info["y"]??0;w=(int?)info["w"]??0;h=(int?)info["h"]??0;
                        imageEntry=archive.GetEntry((string)info["atlas"]??"atlas_0.png");
                    }
                    else imageEntry=archive.GetEntry(symbolPath);
                    if(imageEntry==null){diagnostic="image missing: "+symbolPath;return false;}

                    byte[] bgra;
                    using(var stream=imageEntry.Open())
                    using(var bitmap=new System.Drawing.Bitmap(stream))
                    {
                        if(atlas==null){w=bitmap.Width;h=bitmap.Height;}
                        if(w<=0||h<=0||x<0||y<0||x+w>bitmap.Width||y+h>bitmap.Height)
                        {diagnostic="invalid symbol bounds";return false;}
                        bgra=new byte[w*h*4];
                        for(int yy=0;yy<h;yy++)for(int xx=0;xx<w;xx++)
                        {
                            var c=bitmap.GetPixel(x+xx,y+yy);int d=(yy*w+xx)*4;
                            bgra[d]=c.B;bgra[d+1]=c.G;bgra[d+2]=c.R;bgra[d+3]=c.A;
                        }
                    }
                    if(flipX)FlipBgraHorizontal(bgra,w,h);
                    frame=new SwfBitmapFrame{Width=w,Height=h,Bgra32=bgra,SymbolName=(string)symbol["className"]};
                    diagnostic=(atlas==null?"direct ":"atlas ")+"symbol="+symbolName+", "+w+"x"+h+(flipX?", flipX":"");
                    return true;
                }
            }
            catch(Exception ex){diagnostic=ex.Message;return false;}
        }

        public static bool TryReadH5ZipBitmapFrame(string zipPath,string code,int direction,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadH5ZipBitmapFrameCore(()=>string.IsNullOrWhiteSpace(zipPath)||!File.Exists(zipPath)?null:File.OpenRead(zipPath),code,direction,out frame,out diagnostic);
        }
        public static bool TryReadH5ZipBitmapSourceFrame(GameVisualAssetSource source,string code,int direction,out SwfBitmapFrame frame,out string diagnostic)
        {
            return TryReadH5ZipBitmapFrameCore(()=>source==null?null:source.OpenRead(),code,direction,out frame,out diagnostic);
        }
        private static bool TryReadH5ZipBitmapFrameCore(Func<Stream> open,string code,int direction,out SwfBitmapFrame frame,out string diagnostic)
        {
            frame=null;diagnostic=null;

            try
            {
                using(var input=open())
                using(var archive=input==null?null:new ZipArchive(input,ZipArchiveMode.Read))
                {
                    if(archive==null){diagnostic="resource missing";return false;}
                    var dataEntry=archive.GetEntry("data.json");
                    if(dataEntry==null){diagnostic="data.json missing";return false;}
                    string dataText;
                    using(var sr=new StreamReader(dataEntry.Open(),Encoding.UTF8,true))dataText=sr.ReadToEnd();
                    var data=Newtonsoft.Json.Linq.JObject.Parse(dataText);
                    var symbols=data["symbols"] as Newtonsoft.Json.Linq.JArray;
                    if(symbols==null){diagnostic="symbols missing";return false;}
                    int sourceDir=(direction==1||direction==7)?7:3;
                    bool flip=direction==1||direction==5;
                    string prefix=(code??string.Empty)+"_"+sourceDir+"_";
                    var candidates=symbols.OfType<Newtonsoft.Json.Linq.JObject>()
                        .Where(x=>!string.IsNullOrWhiteSpace((string)x["className"])&&!string.IsNullOrWhiteSpace((string)x["path"]))
                        .Where(x=>((string)x["className"]).StartsWith(prefix,StringComparison.OrdinalIgnoreCase)
                            &&Regex.IsMatch((string)x["className"],@"_[0-9]+$",RegexOptions.IgnoreCase))
                        .OrderBy(x=>(string)x["className"],StringComparer.OrdinalIgnoreCase).ToList();
                    if(candidates.Count==0)candidates=symbols.OfType<Newtonsoft.Json.Linq.JObject>()
                        .Where(x=>!string.IsNullOrWhiteSpace((string)x["className"])&&!string.IsNullOrWhiteSpace((string)x["path"]))
                        .Where(x=>string.IsNullOrWhiteSpace(code)||((string)x["className"]).StartsWith(code,StringComparison.OrdinalIgnoreCase))
                        .OrderBy(x=>(string)x["className"],StringComparer.OrdinalIgnoreCase).ToList();

                    Newtonsoft.Json.Linq.JObject atlas=null;
                    var atlasMapEntry=archive.GetEntry("atlas_map.json");
                    if(atlasMapEntry!=null)
                    {
                        string atlasText;using(var sr=new StreamReader(atlasMapEntry.Open(),Encoding.UTF8,true))atlasText=sr.ReadToEnd();
                        atlas=Newtonsoft.Json.Linq.JObject.Parse(atlasText);
                    }
                    foreach(var symbol in candidates)
                    {
                        string symbolPath=(string)symbol["path"],symbolName=(string)symbol["className"];
                        int x=0,y=0,w=0,h=0;ZipArchiveEntry imageEntry=null;
                        if(atlas!=null)
                        {
                            var info=atlas[symbolPath] as Newtonsoft.Json.Linq.JObject;if(info==null)continue;
                            x=(int?)info["x"]??0;y=(int?)info["y"]??0;w=(int?)info["w"]??0;h=(int?)info["h"]??0;
                            imageEntry=archive.GetEntry((string)info["atlas"]??"atlas_0.png");
                        }
                        else imageEntry=archive.GetEntry(symbolPath);
                        if(imageEntry==null)continue;
                        byte[] bgra;
                        using(var stream=imageEntry.Open())
                        using(var bitmap=new System.Drawing.Bitmap(stream))
                        {
                            if(atlas==null){w=bitmap.Width;h=bitmap.Height;}
                            if(w<=0||h<=0||x<0||y<0||x+w>bitmap.Width||y+h>bitmap.Height)continue;
                            bgra=new byte[w*h*4];
                            for(int yy=0;yy<h;yy++)for(int xx=0;xx<w;xx++)
                            {
                                var c=bitmap.GetPixel(x+xx,y+yy);int d=(yy*w+xx)*4;
                                bgra[d]=c.B;bgra[d+1]=c.G;bgra[d+2]=c.R;bgra[d+3]=c.A;
                            }
                        }
                        if(flip)FlipBgraHorizontal(bgra,w,h);
                        frame=new SwfBitmapFrame{Width=w,Height=h,Bgra32=bgra,SymbolName=symbolName};
                        diagnostic=(atlas==null?"direct ":"atlas ")+"symbol="+symbolName+", "+w+"x"+h+(flip?", flipX":"");
                        return true;
                    }
                }
                diagnostic="no decodable zip symbol";return false;
            }
            catch(Exception ex){diagnostic=ex.Message;return false;}
        }

        private static bool TryDecodeLosslessBitmap(SwfTag tag,out SwfBitmapFrame frame)
        {
            frame=null;
            if(tag==null||tag.Data==null||tag.Data.Length<7||(tag.Code!=20&&tag.Code!=36))return false;
            int p=0;ReadU16(tag.Data,ref p);int format=tag.Data[p++];
            int width=ReadU16(tag.Data,ref p),height=ReadU16(tag.Data,ref p);
            if(format!=5||width<=0||height<=0||p>=tag.Data.Length)return false;
            byte[] raw=InflateZlib(tag.Data,p,tag.Data.Length-p);
            int need=checked(width*height*4);
            if(raw.Length<need)return false;
            byte[] bgra=new byte[need];
            bool hasAlpha=tag.Code==36;
            for(int i=0;i<width*height;i++)
            {
                int s=i*4,d=s;
                byte a=hasAlpha?raw[s]:(byte)255;
                byte r=raw[s+1],g=raw[s+2],b=raw[s+3];
                bgra[d]=b;bgra[d+1]=g;bgra[d+2]=r;bgra[d+3]=a;
            }
            frame=new SwfBitmapFrame{Width=width,Height=height,Bgra32=bgra};
            return true;
        }

        private static byte[] InflateZlib(byte[] data,int offset,int count)
        {
            if(data==null||offset<0||count<6||offset+count>data.Length)throw new InvalidDataException("Invalid zlib payload");
            int start=offset;
            if((data[start]&0x0F)!=8||(((data[start]<<8)+data[start+1])%31)!=0)throw new InvalidDataException("Invalid zlib header");
            start+=2;count-=6;
            using(var input=new MemoryStream(data,start,count,false))
            using(var z=new DeflateStream(input,CompressionMode.Decompress))
            using(var output=new MemoryStream())
            {z.CopyTo(output);return output.ToArray();}
        }

        private static void FlipBgraHorizontal(byte[] pixels,int width,int height)
        {
            if(pixels==null||width<=1||height<=0)return;
            for(int y=0;y<height;y++)
            {
                int row=y*width*4;
                for(int x=0;x<width/2;x++)
                {
                    int a=row+x*4,b=row+(width-1-x)*4;
                    for(int k=0;k<4;k++){byte t=pixels[a+k];pixels[a+k]=pixels[b+k];pixels[b+k]=t;}
                }
            }
        }

        private static IEnumerable<SwfTag> EnumerateTags(byte[] swf)
        {
            if (swf == null || swf.Length < 12) yield break;
            int p = 8;
            int nbits = (swf[p] >> 3) & 0x1F;
            // RECT starts at swf[p] itself. Its total encoded length is ceil((5 + 4*Nbits)/8)
            // bytes; do not count the first byte twice.
            int rectBits = 5 + nbits * 4;
            p += (rectBits + 7) / 8;
            p += 4; // frame rate + frame count
            while (p + 2 <= swf.Length)
            {
                ushort h = ReadU16(swf, ref p);
                int code = h >> 6;
                int len = h & 0x3F;
                if (len == 0x3F)
                {
                    if (p + 4 > swf.Length) yield break;
                    uint longLen = ReadU32(swf, ref p);
                    if (longLen > int.MaxValue) yield break;
                    len = (int)longLen;
                }
                if (len < 0 || p + len > swf.Length) yield break;
                byte[] data = new byte[len];
                Buffer.BlockCopy(swf, p, data, 0, len);
                p += len;
                yield return new SwfTag { Code = code, Data = data };
                if (code == 0) yield break;
            }
        }

        private static List<string> ReadAbcStrings(byte[] abc)
        {
            var result = new List<string>();
            int p = 0;
            if (abc.Length < 4) return result;
            p += 4; // minor + major
            SkipU30Pool(abc, ref p); // int
            SkipU30Pool(abc, ref p); // uint
            uint doubles = ReadU30(abc, ref p);
            if (doubles > 0) p += checked((int)(doubles - 1) * 8);
            uint strings = ReadU30(abc, ref p);
            for (uint i = 1; i < strings; i++)
            {
                uint len = ReadU30(abc, ref p);
                if (len > int.MaxValue || p + (int)len > abc.Length) throw new InvalidDataException("ABC string out of range");
                string s = Encoding.UTF8.GetString(abc, p, (int)len);
                p += (int)len;
                if (!string.IsNullOrWhiteSpace(s)) result.Add(s);
            }
            return result;
        }

        private static void SkipU30Pool(byte[] data, ref int p)
        {
            uint n = ReadU30(data, ref p);
            for (uint i = 1; i < n; i++) ReadU30(data, ref p);
        }

        private static uint ReadU30(byte[] data, ref int p)
        {
            uint v = 0;
            for (int i = 0; i < 5; i++)
            {
                if (p >= data.Length) throw new EndOfStreamException();
                byte b = data[p++];
                v |= (uint)(b & 0x7F) << (7 * i);
                if ((b & 0x80) == 0) return v;
            }
            return v;
        }


        private sealed class AbcPools
        {
            public readonly List<int> Ints = new List<int> { 0 };
            public readonly List<uint> UInts = new List<uint> { 0 };
            public readonly List<double> Doubles = new List<double> { 0.0 };
            public readonly List<string> Strings = new List<string> { string.Empty };
            public readonly List<byte[]> Bodies = new List<byte[]>();
        }

        public static List<Dictionary<string, object>> ReadSwfObjects(string path, StringBuilder report)
        {
            var result = new List<Dictionary<string, object>>();
            if (!File.Exists(path)) return result;
            try
            {
                byte[] swf = DecompressSwf(File.ReadAllBytes(path));
                foreach (var tag in EnumerateTags(swf))
                {
                    if (tag.Code != 82 || tag.Data.Length <= 5) continue;
                    int p = 4;
                    while (p < tag.Data.Length && tag.Data[p] != 0) p++;
                    if (p >= tag.Data.Length) continue;
                    p++;
                    byte[] abc = new byte[tag.Data.Length - p];
                    Buffer.BlockCopy(tag.Data, p, abc, 0, abc.Length);
                    foreach (var o in ReadAbcObjects(abc)) result.Add(o);
                }
                report.AppendLine(Path.GetFileName(path) + " AVM2 objects: " + result.Count);
            }
            catch (Exception ex)
            {
                report.AppendLine(Path.GetFileName(path) + " AVM2 parser ERROR: " + ex.Message);
            }
            return result;
        }

        private static List<Dictionary<string, object>> ReadAbcObjects(byte[] abc)
        {
            var pools = ParseAbc(abc);
            var result = new List<Dictionary<string, object>>();
            foreach (var code in pools.Bodies)
            {
                foreach (var o in InterpretObjectLiterals(code, pools)) result.Add(o);
            }
            return result;
        }

        private static AbcPools ParseAbc(byte[] abc)
        {
            var x = new AbcPools();
            int p = 0;
            if (abc == null || abc.Length < 4) return x;
            p += 4; // minor + major

            uint n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++) x.Ints.Add(ReadS32(abc, ref p));

            n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++) x.UInts.Add(ReadU30(abc, ref p));

            n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++)
            {
                if (p + 8 > abc.Length) throw new EndOfStreamException();
                x.Doubles.Add(BitConverter.ToDouble(abc, p));
                p += 8;
            }

            n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++)
            {
                uint len = ReadU30(abc, ref p);
                if (len > int.MaxValue || p + (int)len > abc.Length) throw new InvalidDataException("ABC string out of range");
                x.Strings.Add(Encoding.UTF8.GetString(abc, p, (int)len));
                p += (int)len;
            }

            // namespaces
            n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++) { p++; ReadU30(abc, ref p); }

            // namespace sets
            n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++)
            {
                uint c = ReadU30(abc, ref p);
                for (uint j = 0; j < c; j++) ReadU30(abc, ref p);
            }

            // multinames
            n = ReadU30(abc, ref p);
            for (uint i = 1; i < n; i++)
            {
                if (p >= abc.Length) throw new EndOfStreamException();
                byte kind = abc[p++];
                switch (kind)
                {
                    case 0x07: case 0x0D: ReadU30(abc, ref p); ReadU30(abc, ref p); break;
                    case 0x0F: case 0x10: ReadU30(abc, ref p); break;
                    case 0x11: case 0x12: break;
                    case 0x09: case 0x0E: ReadU30(abc, ref p); ReadU30(abc, ref p); break;
                    case 0x1B: case 0x1C: ReadU30(abc, ref p); break;
                    case 0x1D:
                        ReadU30(abc, ref p);
                        uint pc = ReadU30(abc, ref p);
                        for (uint j = 0; j < pc; j++) ReadU30(abc, ref p);
                        break;
                    default: throw new InvalidDataException("Unsupported ABC multiname kind 0x" + kind.ToString("X2"));
                }
            }

            // methods
            uint methodCount = ReadU30(abc, ref p);
            for (uint i = 0; i < methodCount; i++)
            {
                uint paramCount = ReadU30(abc, ref p);
                ReadU30(abc, ref p); // return type
                for (uint j = 0; j < paramCount; j++) ReadU30(abc, ref p);
                ReadU30(abc, ref p); // name
                byte flags = abc[p++];
                if ((flags & 0x08) != 0)
                {
                    uint oc = ReadU30(abc, ref p);
                    for (uint j = 0; j < oc; j++) { ReadU30(abc, ref p); p++; }
                }
                if ((flags & 0x80) != 0)
                    for (uint j = 0; j < paramCount; j++) ReadU30(abc, ref p);
            }

            // metadata
            uint metadataCount = ReadU30(abc, ref p);
            for (uint i = 0; i < metadataCount; i++)
            {
                ReadU30(abc, ref p);
                uint c = ReadU30(abc, ref p);
                for (uint j = 0; j < c; j++) ReadU30(abc, ref p);
                for (uint j = 0; j < c; j++) ReadU30(abc, ref p);
            }

            uint classCount = ReadU30(abc, ref p);
            for (uint i = 0; i < classCount; i++)
            {
                ReadU30(abc, ref p); ReadU30(abc, ref p);
                byte flags = abc[p++];
                if ((flags & 0x08) != 0) ReadU30(abc, ref p);
                uint ic = ReadU30(abc, ref p);
                for (uint j = 0; j < ic; j++) ReadU30(abc, ref p);
                ReadU30(abc, ref p);
                SkipTraits(abc, ref p);
            }
            for (uint i = 0; i < classCount; i++)
            {
                ReadU30(abc, ref p);
                SkipTraits(abc, ref p);
            }

            uint scriptCount = ReadU30(abc, ref p);
            for (uint i = 0; i < scriptCount; i++)
            {
                ReadU30(abc, ref p);
                SkipTraits(abc, ref p);
            }

            uint bodyCount = ReadU30(abc, ref p);
            for (uint i = 0; i < bodyCount; i++)
            {
                ReadU30(abc, ref p); // method
                ReadU30(abc, ref p); // max stack
                ReadU30(abc, ref p); // local count
                ReadU30(abc, ref p); // init scope depth
                ReadU30(abc, ref p); // max scope depth
                uint codeLength = ReadU30(abc, ref p);
                if (codeLength > int.MaxValue || p + (int)codeLength > abc.Length) throw new InvalidDataException("ABC code out of range");
                byte[] code = new byte[(int)codeLength];
                Buffer.BlockCopy(abc, p, code, 0, (int)codeLength);
                p += (int)codeLength;
                x.Bodies.Add(code);

                uint exc = ReadU30(abc, ref p);
                for (uint j = 0; j < exc; j++)
                    for (int k = 0; k < 5; k++) ReadU30(abc, ref p);
                SkipTraits(abc, ref p);
            }
            return x;
        }

        private static void SkipTraits(byte[] abc, ref int p)
        {
            uint count = ReadU30(abc, ref p);
            for (uint i = 0; i < count; i++)
            {
                ReadU30(abc, ref p);
                byte ka = abc[p++];
                int kind = ka & 0x0F;
                switch (kind)
                {
                    case 0: case 6:
                        ReadU30(abc, ref p); ReadU30(abc, ref p);
                        uint vi = ReadU30(abc, ref p);
                        if (vi != 0) p++;
                        break;
                    case 1: case 2: case 3:
                        ReadU30(abc, ref p); ReadU30(abc, ref p); break;
                    case 4: case 5:
                        ReadU30(abc, ref p); ReadU30(abc, ref p); break;
                    default: throw new InvalidDataException("Unsupported ABC trait kind " + kind);
                }
                if ((ka & 0x40) != 0)
                {
                    uint mc = ReadU30(abc, ref p);
                    for (uint j = 0; j < mc; j++) ReadU30(abc, ref p);
                }
            }
        }

        private static IEnumerable<Dictionary<string, object>> InterpretObjectLiterals(byte[] code, AbcPools pools)
        {
            var found = new List<Dictionary<string, object>>();
            var stack = new List<object>();
            int p = 0;
            while (p < code.Length)
            {
                byte op = code[p++];
                switch (op)
                {
                    case 0x2C:
                    {
                        uint idx = ReadU30(code, ref p);
                        stack.Add(idx < pools.Strings.Count ? pools.Strings[(int)idx] : string.Empty);
                        break;
                    }
                    case 0x24:
                    {
                        if (p >= code.Length) return found;
                        stack.Add((int)(sbyte)code[p++]);
                        break;
                    }
                    case 0x25:
                        stack.Add((int)ReadU30(code, ref p));
                        break;
                    case 0x2D:
                    {
                        uint idx = ReadU30(code, ref p);
                        stack.Add(idx < pools.Ints.Count ? pools.Ints[(int)idx] : 0);
                        break;
                    }
                    case 0x2E:
                    {
                        uint idx = ReadU30(code, ref p);
                        stack.Add(idx < pools.UInts.Count ? pools.UInts[(int)idx] : 0U);
                        break;
                    }
                    case 0x2F:
                    {
                        uint idx = ReadU30(code, ref p);
                        stack.Add(idx < pools.Doubles.Count ? pools.Doubles[(int)idx] : 0.0);
                        break;
                    }
                    case 0x20: stack.Add(null); break;
                    case 0x21: stack.Add(null); break;
                    case 0x26: stack.Add(true); break;
                    case 0x27: stack.Add(false); break;
                    case 0x28: stack.Add(double.NaN); break;
                    case 0x55:
                    {
                        int count = checked((int)ReadU30(code, ref p));
                        int need = count * 2;
                        if (need > stack.Count) return found;
                        var o = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                        int start = stack.Count - need;
                        for (int i = 0; i < count; i++)
                        {
                            string key = Convert.ToString(stack[start + i * 2], CultureInfo.InvariantCulture) ?? string.Empty;
                            o[key] = stack[start + i * 2 + 1];
                        }
                        stack.RemoveRange(start, need);
                        stack.Add(o);
                        if (o.Count > 0) found.Add(o);
                        break;
                    }
                    case 0x56:
                    {
                        int count = checked((int)ReadU30(code, ref p));
                        if (count > stack.Count) return found;
                        int start = stack.Count - count;
                        var a = stack.GetRange(start, count);
                        stack.RemoveRange(start, count);
                        stack.Add(a);
                        break;
                    }
                    case 0x68: // initproperty
                    case 0x61: // setproperty
                        // Many newer config SWFs build a record incrementally:
                        //   object, value, initproperty name
                        // instead of using one newobject literal. Preserve that object and field.
                        uint propertyIndex = ReadU30(code, ref p);
                        if (stack.Count >= 2)
                        {
                            object value = stack[stack.Count - 1];
                            var target = stack[stack.Count - 2] as Dictionary<string, object>;
                            string propertyName = propertyIndex < pools.Strings.Count ? pools.Strings[(int)propertyIndex] : string.Empty;
                            if (target != null && !string.IsNullOrWhiteSpace(propertyName))
                            {
                                target[propertyName] = value;
                                if (!found.Contains(target)) found.Add(target);
                                stack.RemoveAt(stack.Count - 1);
                            }
                            else stack.RemoveRange(stack.Count - 2, 2);
                        }
                        break;
                    case 0x49: // constructsuper
                    {
                        int argc = checked((int)ReadU30(code, ref p));
                        int remove = Math.Min(stack.Count, argc + 1);
                        if (remove > 0) stack.RemoveRange(stack.Count - remove, remove);
                        break;
                    }
                    case 0x30: // pushscope
                        if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                        break;
                    case 0xD0: case 0xD1: case 0xD2: case 0xD3:
                        stack.Add(null);
                        break;
                    case 0x47: // returnvoid
                        break;
                    default:
                        // Unknown opcodes are still a hard boundary because blindly skipping AVM2
                        // operands desynchronizes the byte stream. The extraction report/object
                        // count identifies which config families need the next opcode extension.
                        return found;
                }
            }
            return found;
        }

        private static int ReadS32(byte[] data, ref int p)
        {
            int result = 0;
            int shift = 0;
            byte b = 0;
            for (int i = 0; i < 5; i++)
            {
                if (p >= data.Length) throw new EndOfStreamException();
                b = data[p++];
                result |= (b & 0x7F) << shift;
                shift += 7;
                if ((b & 0x80) == 0) break;
            }
            if (shift < 32 && (b & 0x40) != 0) result |= -1 << shift;
            return result;
        }

        private static int ObjInt(Dictionary<string, object> o, string key)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        private static string ObjString(Dictionary<string, object> o, string key)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return string.Empty;
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static void AddTextCandidates(byte[] data, List<string> output)
        {
            if (data == null || data.Length == 0) return;
            foreach (Match m in Regex.Matches(Encoding.UTF8.GetString(data), @"[^\x00-\x08\x0B\x0C\x0E-\x1F]{12,}"))
            {
                string s = m.Value.Trim();
                if (LooksUseful(s)) output.Add(s);
            }
            // UTF-16LE blobs occur in a few old Flash generators.
            if (data.Length >= 24)
            {
                string u = Encoding.Unicode.GetString(data);
                foreach (Match m in Regex.Matches(u, @"[^\x00-\x08\x0B\x0C\x0E-\x1F]{8,}"))
                {
                    string s = m.Value.Trim();
                    if (LooksUseful(s)) output.Add(s);
                }
            }
        }

        private static bool LooksUseful(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            string x = s.ToLowerInvariant();
            return x.Contains("name") || x.Contains("type") || x.Contains("coin") || x.Contains("bagclass") || x.Contains("subtype") ||
                   x.Contains("description") || x.Contains("functiontype") || x.Contains("code") || x.Contains("<") || x.Contains(",") ||
                   s.Any(c => c >= 0x4e00 && c <= 0x9fff);
        }

        private sealed class PropRow { public int Id; public string Name; public int BagClassId; public int Coin; public string Description; }
        private sealed class ItemRow { public int Id; public string SubType; public string FunctionType; public string Code; public string ClassName; public int VehicleType; }

        private static List<PropRow> ParsePropRows(List<Dictionary<string, object>> objects, List<string> texts, StringBuilder report)
        {
            var rows = new Dictionary<int, PropRow>();
            foreach (var o in objects)
            {
                int id = ObjInt(o, "type");
                string name = ObjString(o, "name");
                if (id <= 0 || string.IsNullOrWhiteSpace(name) || string.Equals(name, "name", StringComparison.OrdinalIgnoreCase)) continue;
                rows[id] = new PropRow
                {
                    Id = id,
                    Name = name,
                    BagClassId = ObjInt(o, "bagClassID"),
                    Coin = ObjInt(o, "coin"),
                    Description = ObjString(o, "description")
                };
            }
            foreach (string text in ExpandDocuments(texts))
            {
                ParseXmlElements(text, delegate(XElement e)
                {
                    int id = IntAttr(e, "type", "id", "propId", "propID");
                    string name = Attr(e, "name", "propName");
                    if (id <= 0 || string.IsNullOrWhiteSpace(name)) return;
                    rows[id] = new PropRow { Id = id, Name = name, BagClassId = IntAttr(e, "bagClassID", "bagClassId", "bagClass"), Coin = IntAttr(e, "coin", "price"), Description = Attr(e, "description", "desc") };
                });
                ParseCsvLike(text, new[] { "type", "name" }, delegate(Dictionary<string, string> v)
                {
                    int id; if (!TryInt(v, out id, "type", "id") || id <= 0) return;
                    string name = Get(v, "name"); if (string.IsNullOrWhiteSpace(name)) return;
                    int bag = GetInt(v, "bagClassID", "bagClassId", "bagClass");
                    int coin = GetInt(v, "coin", "price");
                    rows[id] = new PropRow { Id = id, Name = name, BagClassId = bag, Coin = coin, Description = Get(v, "description", "desc") };
                });
            }
            report.AppendLine("prop parser: " + rows.Count + " unique records");
            return rows.Values.ToList();
        }

        private static List<ItemRow> ParseItemRows(List<Dictionary<string, object>> objects, List<string> texts, StringBuilder report)
        {
            var rows = new Dictionary<int, ItemRow>();
            foreach (var o in objects)
            {
                int id = ObjInt(o, "type");
                if (id <= 0) continue;
                string sub = ObjString(o, "subType");
                string fun = ObjString(o, "functionType");
                string code = ObjString(o, "code");
                string cls = ObjString(o, "className");
                int vehicleType = ObjInt(o, "vehicleType");
                if (string.IsNullOrWhiteSpace(sub) && string.IsNullOrWhiteSpace(fun) && string.IsNullOrWhiteSpace(code) &&
                    string.IsNullOrWhiteSpace(cls) && vehicleType <= 0) continue;
                rows[id] = new ItemRow { Id = id, SubType = sub, FunctionType = fun, Code = code, ClassName = cls, VehicleType = vehicleType };
            }
            foreach (string text in ExpandDocuments(texts))
            {
                ParseXmlElements(text, delegate(XElement e)
                {
                    int id = IntAttr(e, "type", "id", "itemId", "itemID");
                    if (id <= 0) return;
                    string sub = Attr(e, "subType", "subtype");
                    string fun = Attr(e, "functionType", "functiontype");
                    string code = Attr(e, "code");
                    string cls = Attr(e, "className", "classname", "class");
                    int vehicleType = IntAttr(e, "vehicleType", "vehicletype");
                    if (string.IsNullOrWhiteSpace(sub) && string.IsNullOrWhiteSpace(fun) && string.IsNullOrWhiteSpace(code) &&
                        string.IsNullOrWhiteSpace(cls) && vehicleType <= 0) return;
                    rows[id] = new ItemRow { Id = id, SubType = sub, FunctionType = fun, Code = code, ClassName = cls, VehicleType = vehicleType };
                });
                ParseCsvLike(text, new[] { "type" }, delegate(Dictionary<string, string> v)
                {
                    int id; if (!TryInt(v, out id, "type", "id") || id <= 0) return;
                    string sub = Get(v, "subType", "subtype"), fun = Get(v, "functionType", "functiontype"), code = Get(v, "code");
                    string cls = Get(v, "className", "classname", "class");
                    int vehicleType = GetInt(v, "vehicleType", "vehicletype");
                    if (string.IsNullOrWhiteSpace(sub) && string.IsNullOrWhiteSpace(fun) && string.IsNullOrWhiteSpace(code) &&
                        string.IsNullOrWhiteSpace(cls) && vehicleType <= 0) return;
                    rows[id] = new ItemRow { Id = id, SubType = sub, FunctionType = fun, Code = code, ClassName = cls, VehicleType = vehicleType };
                });
            }
            report.AppendLine("item parser: " + rows.Count + " unique records");
            return rows.Values.ToList();
        }

        private static Dictionary<int, string> ParseFishRows(List<Dictionary<string, object>> objects, List<string> texts, StringBuilder report)
        {
            var rows = new Dictionary<int, string>();

            // fishConfig9 has changed representation across releases.  Do not classify fish from
            // itemConfig names/BagClassID.  Only accept IDs that are physically present in fishConfig9.
            foreach (var o in objects)
            {
                int id = FirstPositiveObjInt(o, "type", "fishType", "fishId", "fishID", "itemId", "itemID", "id");
                if (!LooksLikePropId(id)) continue;
                string name = FirstObjString(o, "name", "fishName", "title", "label");
                rows[id] = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
            }

            foreach (string text in ExpandDocuments(texts))
            {
                ParseXmlElements(text, delegate(XElement e)
                {
                    int id = IntAttr(e, "type", "fishType", "fishId", "fishID", "itemId", "itemID", "id");
                    if (!LooksLikePropId(id)) return;
                    string name = Attr(e, "name", "fishName", "title", "label");
                    rows[id] = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
                });

                ParseCsvLikeFlexible(text, delegate(Dictionary<string, string> v)
                {
                    int id = GetFirstPositiveInt(v, "type", "fishType", "fishId", "fishID", "itemId", "itemID", "id");
                    if (!LooksLikePropId(id)) return;
                    string name = Get(v, "name", "fishName", "title", "label");
                    rows[id] = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
                });

                // Some fishConfig builds keep a whole row as a delimited ActionScript string.
                // Only use 5-digit prop IDs in the game's prop range and require fish-related
                // context in the same text fragment, preventing arbitrary ABC constants from leaking in.
                if (text.IndexOf("fish", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("鱼", StringComparison.Ordinal) >= 0 || text.IndexOf("钓", StringComparison.Ordinal) >= 0)
                {
                    foreach (Match m in Regex.Matches(text, @"(?<!\d)(7\d{4})(?!\d)"))
                    {
                        int id;
                        if (int.TryParse(m.Groups[1].Value, out id) && LooksLikePropId(id) && !rows.ContainsKey(id))
                            rows[id] = string.Empty;
                    }
                }
            }

            report.AppendLine("fishConfig9 parser: " + rows.Count + " unique fish IDs");
            return rows;
        }

        private static bool LooksLikePropId(int id) { return id >= 70000 && id <= 79999; }

        private static int FirstPositiveObjInt(Dictionary<string, object> o, params string[] names)
        {
            foreach (string name in names)
            {
                int v = ObjInt(o, name);
                if (v > 0) return v;
            }
            return 0;
        }

        private static string FirstObjString(Dictionary<string, object> o, params string[] names)
        {
            foreach (string name in names)
            {
                string v = ObjString(o, name);
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return string.Empty;
        }

        private static int GetFirstPositiveInt(Dictionary<string, string> v, params string[] names)
        {
            foreach (string name in names)
            {
                int x;
                if (int.TryParse(Get(v, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out x) && x > 0) return x;
            }
            return 0;
        }

        private static void ParseCsvLikeFlexible(string text, Action<Dictionary<string, string>> callback)
        {
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf(',') < 0 || text.IndexOf('\n') < 0) return;
            using (var reader = new StringReader(text))
            {
                string headerLine = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(headerLine)) return;
                var headers = SplitCsvLine(headerLine);
                bool hasIdHeader = headers.Any(h => new[] { "type", "fishType", "fishId", "fishID", "itemId", "itemID", "id" }.Any(n => string.Equals(h.Trim(), n, StringComparison.OrdinalIgnoreCase)));
                if (!hasIdHeader) return;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var values = SplitCsvLine(line);
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < headers.Count && i < values.Count; i++) map[headers[i].Trim()] = values[i];
                    callback(map);
                }
            }
        }

        private sealed class VehicleRow
        {
            public int Type;
            public string Name;
            public int Life;
            public int Speed;
            public int MemberType;
            public int FitPlace;
            public int CodeType;
            public string RideMotion;
        }

        private static List<VehicleRow> ParseVehicleRows(List<Dictionary<string, object>> objects, List<string> texts, StringBuilder report)
        {
            var rows = new Dictionary<int, VehicleRow>();
            foreach (var o in objects ?? new List<Dictionary<string, object>>())
            {
                int codeType = FirstPositiveObjInt(o, "codeType", "codetype", "vehicleCodeType", "vehiclecodetype");
                string name = FirstObjString(o, "name", "vehicleName", "title");
                if (codeType <= 0 || string.IsNullOrWhiteSpace(name)) continue;
                rows[codeType] = new VehicleRow
                {
                    Type = FirstPositiveObjInt(o, "type", "vehicleType"),
                    Name = name.Trim(),
                    Life = ObjInt(o, "life"),
                    Speed = ObjInt(o, "speed"),
                    MemberType = ObjInt(o, "memberType"),
                    FitPlace = ObjInt(o, "fitPlace"),
                    CodeType = codeType,
                    RideMotion = FirstObjString(o, "rideMotion", "motion", "moveStyle")
                };
            }

            // Some config builds embed XML/JSON-like records in text rather than AVM2 object
            // construction. The generic text decoder already exposes those fragments, so use a
            // conservative keyed-field fallback without guessing positional columns.
            foreach (string text in texts ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(text) || text.IndexOf("codeType", StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (Match m in Regex.Matches(text,
                    @"(?is)(?:<[^>]+>|\{[^\}]+\})"))
                {
                    string block = m.Value;
                    int codeType = KeyedInt(block, "codeType");
                    string name = KeyedString(block, "name");
                    if (codeType <= 0 || string.IsNullOrWhiteSpace(name) || rows.ContainsKey(codeType)) continue;
                    rows[codeType] = new VehicleRow
                    {
                        Type = KeyedInt(block, "type"),
                        Name = name.Trim(),
                        Life = KeyedInt(block, "life"),
                        Speed = KeyedInt(block, "speed"),
                        MemberType = KeyedInt(block, "memberType"),
                        FitPlace = KeyedInt(block, "fitPlace"),
                        CodeType = codeType,
                        RideMotion = KeyedString(block, "rideMotion")
                    };
                }
            }

            report.AppendLine("vehicleConfig39 parsed records: " + rows.Count);
            return rows.Values.ToList();
        }

        private static int KeyedInt(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            var m = Regex.Match(text, "(?is)(?:\"" + Regex.Escape(key) + "\"|'" + Regex.Escape(key) + "'|" + Regex.Escape(key) + ")\\s*(?:=|:)\\s*(?:\"|')?(-?\\d+)");
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static string KeyedString(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var m = Regex.Match(text, "(?is)(?:\"" + Regex.Escape(key) + "\"|'" + Regex.Escape(key) + "'|" + Regex.Escape(key) + ")\\s*(?:=|:)\\s*[\"']([^\"']+)[\"']");
            return m.Success ? m.Groups[1].Value.Trim() : string.Empty;
        }

        private static Dictionary<int, string> ParseCategoryRows(List<Dictionary<string, object>> objects, List<string> texts, StringBuilder report)
        {
            var rows = new Dictionary<int, string>();
            foreach (var o in objects)
            {
                int id = ObjInt(o, "type");
                string name = ObjString(o, "name");
                if (id > 0 && !string.IsNullOrWhiteSpace(name) && name.Length < 100) rows[id] = name;
            }
            foreach (string text in ExpandDocuments(texts))
            {
                ParseXmlElements(text, delegate(XElement e)
                {
                    int id = IntAttr(e, "id", "type", "bagClassID", "bagClassId");
                    string name = Attr(e, "name", "title", "label");
                    if (id > 0 && !string.IsNullOrWhiteSpace(name) && name.Length < 100) rows[id] = name;
                });
                ParseCsvLike(text, new[] { "name" }, delegate(Dictionary<string, string> v)
                {
                    int id; if (!TryInt(v, out id, "id", "type", "bagClassID", "bagClassId") || id <= 0) return;
                    string name = Get(v, "name", "title", "label"); if (!string.IsNullOrWhiteSpace(name)) rows[id] = name;
                });
            }
            report.AppendLine("category parser: " + rows.Count + " unique records");
            return rows;
        }

        private static IEnumerable<string> ExpandDocuments(IEnumerable<string> texts)
        {
            foreach (var t0 in texts)
            {
                string t = t0 == null ? string.Empty : t0.Trim();
                if (t.Length == 0) continue;
                yield return t;
                string decoded = DecodeEscapedText(t);
                if (!string.Equals(decoded, t, StringComparison.Ordinal)) yield return decoded;
            }
        }

        private static string DecodeEscapedText(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\"", "\"").Replace("&quot;", "\"").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
        }

        private static void ParseXmlElements(string text, Action<XElement> callback)
        {
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf('<') < 0 || text.IndexOf('>') < 0) return;
            // First try full XML, then fall back to individual start/self-closing tags.
            try
            {
                string xml = text.Trim();
                XDocument doc;
                try { doc = XDocument.Parse(xml, LoadOptions.None); }
                catch { doc = XDocument.Parse("<root>" + StripXmlDeclaration(xml) + "</root>", LoadOptions.None); }
                foreach (var e in doc.Descendants()) callback(e);
                return;
            }
            catch { }

            foreach (Match m in Regex.Matches(text, @"<[A-Za-z_][A-Za-z0-9_:\-\.]*\s+[^<>]{3,}?/?>", RegexOptions.Singleline))
            {
                try
                {
                    string x = m.Value;
                    if (!x.EndsWith("/>", StringComparison.Ordinal)) x = x.Substring(0, x.Length - 1) + "/>";
                    callback(XElement.Parse(x));
                }
                catch { }
            }
        }

        private static string StripXmlDeclaration(string s)
        {
            return Regex.Replace(s, @"<\?xml[^?]*\?>", string.Empty, RegexOptions.IgnoreCase);
        }

        private static string Attr(XElement e, params string[] names)
        {
            foreach (string n in names)
            {
                var a = e.Attributes().FirstOrDefault(x => string.Equals(x.Name.LocalName, n, StringComparison.OrdinalIgnoreCase));
                if (a != null) return a.Value == null ? string.Empty : a.Value.Trim();
                var child = e.Elements().FirstOrDefault(x => string.Equals(x.Name.LocalName, n, StringComparison.OrdinalIgnoreCase));
                if (child != null) return (child.Value ?? string.Empty).Trim();
            }
            return string.Empty;
        }

        private static int IntAttr(XElement e, params string[] names)
        {
            int v; return int.TryParse(Attr(e, names), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static void ParseCsvLike(string text, string[] requiredHeaders, Action<Dictionary<string, string>> callback)
        {
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf(',') < 0 || text.IndexOf('\n') < 0) return;
            using (var reader = new StringReader(text))
            {
                string headerLine = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(headerLine)) return;
                var headers = SplitCsvLine(headerLine);
                if (requiredHeaders.Any(h => !headers.Any(x => string.Equals(x.Trim(), h, StringComparison.OrdinalIgnoreCase)))) return;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var values = SplitCsvLine(line);
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < headers.Count && i < values.Count; i++) map[headers[i].Trim()] = values[i];
                    callback(map);
                }
            }
        }

        private static List<string> SplitCsvLine(string line)
        {
            var r = new List<string>(); var b = new StringBuilder(); bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') { if (q && i + 1 < line.Length && line[i + 1] == '"') { b.Append('"'); i++; } else q = !q; }
                else if (c == ',' && !q) { r.Add(b.ToString()); b.Clear(); }
                else b.Append(c);
            }
            r.Add(b.ToString()); return r;
        }

        private static string Get(Dictionary<string, string> v, params string[] names)
        {
            foreach (var n in names) { string x; if (v.TryGetValue(n, out x)) return (x ?? string.Empty).Trim(); }
            return string.Empty;
        }
        private static int GetInt(Dictionary<string, string> v, params string[] names) { int x; return int.TryParse(Get(v, names), out x) ? x : 0; }
        private static bool TryInt(Dictionary<string, string> v, out int value, params string[] names) { return int.TryParse(Get(v, names), NumberStyles.Integer, CultureInfo.InvariantCulture, out value); }

        private static void WriteCsv(string path, IEnumerable<string> headers, IEnumerable<string[]> rows)
        {
            string tmp = path + ".tmp";
            using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
            {
                w.WriteLine(string.Join(",", headers.Select(Csv)));
                foreach (var row in rows) w.WriteLine(string.Join(",", row.Select(Csv)));
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static string Csv(string s)
        {
            s = s ?? string.Empty;
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static ushort ReadU16(byte[] d, ref int p) { ushort v = (ushort)(d[p] | (d[p + 1] << 8)); p += 2; return v; }
        private static uint ReadU32(byte[] d, ref int p) { uint v = (uint)(d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24)); p += 4; return v; }
    }
}
