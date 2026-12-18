using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YeguoModules.Services.Catalog
{
    // Read-only reader for the bundled CEF blockfile HTTP cache (v2.1).
    // Only live entries reachable from the index and known static resource URLs are used.
    internal sealed class NativeGameAssetIndex
    {
        private sealed class Entry { public uint Address; public int Length; public long Created; public long Offset; public byte[] UrlBytes; }
        private readonly string root;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> invalid = new System.Collections.Concurrent.ConcurrentDictionary<string,byte>(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex HashPrefix = new Regex(@"^[0-9a-f]{32}_", RegexOptions.IgnoreCase);
        private const string VersionManifest = "@flash-versions";
        private readonly Dictionary<string,string> versions = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        private const int MaxAsset = 32 * 1024 * 1024;
        internal DateTime Stamp { get { return stamp; } }
        internal bool HasInvalidEntries { get { return !invalid.IsEmpty; } }
        private DateTime stamp;

        internal NativeGameAssetIndex(string root)
        {
            this.root = root;
            try { stamp = File.GetLastWriteTimeUtc(Path.Combine(root, "data_1")); Load(); LoadVersions(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        private void Load()
        {
            using (var index = Open(Path.Combine(root, "index")))
            using (var blocks = Open(Path.Combine(root, "data_1")))
            using (var reader = new BinaryReader(index))
            {
                if (reader.ReadUInt32() != 0xC103CAC3 || reader.ReadUInt32() != 0x20001) return;
                index.Position = 28;
                int buckets = reader.ReadInt32();
                if (buckets <= 0 || buckets > 1048576 || index.Length != 368L + buckets * 4L) return;
                index.Position = 368;
                var seen = new HashSet<uint>();
                for (int i = 0; i < buckets; i++)
                {
                    uint address = reader.ReadUInt32();
                    for (int chain = 0; chain < 1024 && (address & 0xF0FF0000u) == 0xA0010000u && seen.Add(address); chain++)
                    {
                        long offset = 8192L + (address & 65535) * 256;
                        if (offset + 256 > blocks.Length) break;
                        blocks.Position = offset;
                        byte[] entry = new byte[256];
                        if (!ReadExact(blocks, entry)) break;
                        address = BitConverter.ToUInt32(entry, 4);
                        int keyLength = BitConverter.ToInt32(entry, 32);
                        if (BitConverter.ToInt32(entry, 20) != 0 || keyLength < 12 || keyLength > 159 ||
                            BitConverter.ToUInt32(entry, 36) != 0 || entry[96 + keyLength] != 0) continue;
                        byte[] urlBytes=new byte[keyLength];Buffer.BlockCopy(entry,96,urlBytes,0,keyLength);
                        string key = ResourceKey(Encoding.UTF8.GetString(urlBytes));
                        int length = BitConverter.ToInt32(entry, 44);
                        if (key == null || length < 8 || length > MaxAsset) continue;
                        long created = BitConverter.ToInt64(entry, 24);
                        Entry old;
                        if (!entries.TryGetValue(key, out old) || created > old.Created)
                            entries[key] = new Entry { Created = created, Length = length, Address = BitConverter.ToUInt32(entry, 60), Offset=offset, UrlBytes=urlBytes };
                    }
                }
            }
        }

        private static string ResourceKey(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return null;
            string path = uri.AbsolutePath;
            const string flash = "/fpktgame20120715/res/";
            const string h5 = "/release/res/";
            if (uri.Host.Equals("cct.picatown.com", StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(path, @"^/fpktgame20120715/config/rv/[0-9_]+/resVersion\.xml$", RegexOptions.IgnoreCase))
                return VersionManifest;
            if (uri.Host.Equals("cct.picatown.com", StringComparison.OrdinalIgnoreCase) &&
                path.StartsWith(flash, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".swf", StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring(flash.Length);
                if (!Regex.IsMatch(path, @"^(?:(?:furni|npc|pet|animal|forest|scene|floor|wall|door|actorCostume|petCostume|item|flower|egg|crop|dish|equipment|faceLook|bmd|roombg|animation|effect)/(?:[A-Za-z0-9_-]+/)*)?[A-Za-z0-9_-]+\.swf$", RegexOptions.IgnoreCase)) return null;
                if (uri.Query.Length == 0) return path;
                return Regex.IsMatch(uri.Query, @"^\?v=[A-Za-z0-9_.-]+$") ? path + uri.Query : null;
            }
            if (!uri.Host.Equals("web.picatown.com", StringComparison.OrdinalIgnoreCase) ||
                !path.StartsWith(h5, StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null;
            path = path.Substring(h5.Length);
            int slash = path.LastIndexOf('/');
            if (slash < 0) return Regex.IsMatch(path, @"^(?:[0-9a-f]{32}_)?actor[2-8]\.zip$", RegexOptions.IgnoreCase) ? HashPrefix.Replace(path, "") : null;
            return path.Substring(0, slash + 1) + HashPrefix.Replace(path.Substring(slash + 1), "");
        }

        internal string ResolveKey(string key)
        {
            string version;
            return versions.TryGetValue(key, out version) ? key + "?v=" + version : key;
        }

        private void LoadVersions()
        {
            byte[] bytes = Read(VersionManifest);
            if (bytes == null || bytes.Length > 1024 * 1024) return;
            try
            {
                using (var input = new MemoryStream(bytes))
                using (Stream content = bytes[0] == 0x1f && bytes[1] == 0x8b
                    ? (Stream)new GZipStream(input, CompressionMode.Decompress) : input)
                using (var xml = XmlReader.Create(content, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024
                }))
                {
                    var root = XDocument.Load(xml).Root;
                    if (root == null) return;
                    foreach (var res in root.Elements("res"))
                    {
                        var code = (string)res.Attribute("code");
                        var version = (string)res.Attribute("v");
                        if (!Regex.IsMatch(code ?? "", @"^[A-Za-z0-9_-]+$") ||
                            !Regex.IsMatch(version ?? "", @"^[A-Za-z0-9_.-]+$")) continue;
                        string type = (string)res.Attribute("type");
                        // Verified Flash resVersion.xml namespaces: costume is stored under
                        // actorCostume/<sex>/, while animal/scene and the ordinary assets use type/code.
                        if (type == "costume")
                        {
                            string folder = code.StartsWith("u_",StringComparison.Ordinal)?"all":
                                code.StartsWith("m_",StringComparison.Ordinal)?"boy":
                                code.StartsWith("f_",StringComparison.Ordinal)?"girl":null;
                            if (folder != null) versions["actorCostume/"+folder+"/"+code+".swf"] = version;
                        }
                        else if (type == "furni" || type == "animal" || type == "scene" ||
                                 type == "flower" || type == "animation" || type == "item" || type == "bmd")
                            versions[type+"/"+code+".swf"] = version;
                    }
                }
            }
            catch (InvalidDataException) { }
            catch (XmlException) { }
        }

        internal string GetIdentity(string key)
        {
            Entry entry;
            return !invalid.ContainsKey(key)&&entries.TryGetValue(key,out entry)
                ? key+"|"+entry.Created+"|"+entry.Address+"|"+entry.Length : null;
        }

        private bool StillCurrent(Entry entry)
        {
            // CEF can recycle an indexed block while this process is using a snapshot.
            // Verify the original URL, creation stamp, size and address before/after reading.
            using(var blocks=Open(Path.Combine(root,"data_1")))
            {
                if(entry.Offset+256>blocks.Length)return false;
                blocks.Position=entry.Offset;
                byte[] bytes=new byte[256];
                if(!ReadExact(blocks,bytes))return false;
                if(BitConverter.ToInt32(bytes,20)!=0||
                   BitConverter.ToInt64(bytes,24)!=entry.Created||
                   BitConverter.ToInt32(bytes,32)!=entry.UrlBytes.Length||
                   BitConverter.ToInt32(bytes,44)!=entry.Length||
                   BitConverter.ToUInt32(bytes,60)!=entry.Address)return false;
                for(int i=0;i<entry.UrlBytes.Length;i++)
                    if(bytes[96+i]!=entry.UrlBytes[i])return false;
                return true;
            }
        }

        internal byte[] Read(string key)
        {
            if(invalid.ContainsKey(key))return null;
            var data=ReadCore(key);
            if(data==null&&entries.ContainsKey(key))invalid.TryAdd(key,0);
            return data;
        }

        private byte[] ReadCore(string key)
        {
            Entry entry;
            if (!entries.TryGetValue(key, out entry)) return null;
            uint address = entry.Address;
            if ((address & 0x80000000u) == 0) return null;
            int type = (int)((address >> 28) & 7);
            string file;
            long offset;
            if (type == 0) { file = "f_" + (address & 0xffffff).ToString("x6"); offset = 0; }
            else if (type >= 2 && type <= 4)
            {
                int size = type == 2 ? 256 : type == 3 ? 1024 : 4096;
                if (entry.Length > size * (1 + (int)((address >> 24) & 3))) return null;
                file = "data_" + ((address >> 16) & 255);
                offset = 8192L + (address & 65535) * size;
            }
            else return null;
            try
            {
                if(!StillCurrent(entry))return null;
                using (var stream = Open(Path.Combine(root, file)))
                {
                    if (offset + entry.Length > stream.Length) return null;
                    stream.Position = offset;
                    var data = new byte[entry.Length];
                    if (!ReadExact(stream, data)||!StillCurrent(entry)) return null;
                    if (key == VersionManifest) return data;
                    bool swf = key.IndexOf(".swf", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (swf ? (data[0] != 'F' && data[0] != 'C' && data[0] != 'Z') || data[1] != 'W' || data[2] != 'S'
                            : data[0] != 'P' || data[1] != 'K' || data[2] != 3 || data[3] != 4) return null;
                    return data;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static bool ReadExact(Stream stream, byte[] data)
        {
            int total = 0, n;
            while (total < data.Length && (n = stream.Read(data, total, data.Length - total)) > 0) total += n;
            return total == data.Length;
        }
    }
}
