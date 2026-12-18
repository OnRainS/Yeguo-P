using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace YeGuo.Light.Core
{
    /// <summary>Portable text blueprint. Contains appearance IDs only, never session data.</summary>
    public static class DressBlueprint
    {
        public static bool TryParse(string text, out int[] slots)
        {
            slots = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var line = text.Trim().Trim('\uFEFF');
            if (line.StartsWith(BlueprintCodec.SharePrefix, StringComparison.Ordinal) || line.StartsWith("妞版灉:", StringComparison.Ordinal))
                return BlueprintCodec.TryParse(line, out slots);
            var parts=line.Replace("\\b",",").Split(new[]{',',' ','\t','\r','\n','\b'},StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length!=10)return false; var values=new int[10];
            for(int i=0;i<10;i++) if(!int.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out values[i])||values[i]<0)return false;
            slots=values; return true;
        }
        public static string Serialize(int[] slots)
        {
            if (slots == null || slots.Length != 10 ||
                slots.Any(id => id < 0))
                throw new ArgumentException("Blueprint must have exactly 10 nonnegative slots.");
            return string.Join(",", slots.Select(x => x.ToString(CultureInfo.InvariantCulture)));
        }

        public static string GetFile(string root, long actorId, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Blueprint name required.");
            var trimmed = name.Trim();
            if (trimmed.Length > 60 || trimmed == "." || trimmed == ".." ||
                trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0)
                throw new ArgumentException("Invalid blueprint name.");
            return Path.Combine(ScopedStateStorage.GetDirectory(root, actorId),
                "dress", trimmed + ".txt");
        }

        public static void Save(string root, long actorId, string name, int[] slots)
        {
            var file = GetFile(root, actorId, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Serialize(slots), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // New saved blueprints retain the exact YeGuo P v2/v3 share text.
        // Existing ten-slot .txt blueprints remain valid and load unchanged.
        public static void SaveShare(string root, long actorId, string name, string shareCode)
        {
            int[] slots;
            if (string.IsNullOrWhiteSpace(shareCode) ||
                !(shareCode.Trim().StartsWith(BlueprintCodec.SharePrefix, StringComparison.Ordinal) ||
                  shareCode.Trim().StartsWith("椰果:", StringComparison.Ordinal)) ||
                !BlueprintCodec.TryParse(shareCode, out slots))
                throw new InvalidDataException("Invalid YeGuo share code.");
            var file = GetFile(root, actorId, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, shareCode.Trim(), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static string LoadShare(string root, long actorId, string name)
        {
            var content = File.ReadAllText(GetFile(root, actorId, name), Encoding.UTF8).Trim();
            int[] slots;
            if (!TryParse(content, out slots))
                throw new InvalidDataException("Invalid saved outfit blueprint.");
            if (content.StartsWith(BlueprintCodec.SharePrefix, StringComparison.Ordinal) ||
                content.StartsWith("椰果:", StringComparison.Ordinal))
                return content;
            // Original ten-slot files never carried per-slot variant metadata.
            return BlueprintCodec.FormatShare(new OutfitState { Slots = slots }, false);
        }

        public static string[] List(string root, long actorId)
        {
            var folder = Path.Combine(ScopedStateStorage.GetDirectory(root, actorId), "dress");
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.txt").Select(Path.GetFileNameWithoutExtension)
                    .OrderBy(x => x, StringComparer.Ordinal).ToArray()
                : new string[0];
        }

        public static int[] Load(string root, long actorId, string name)
        {
            int[] slots;
            if (!TryParse(File.ReadAllText(GetFile(root, actorId, name), Encoding.UTF8), out slots))
                throw new InvalidDataException("Blueprint is not a valid 10-slot Dress.");
            return slots;
        }
    }
}
