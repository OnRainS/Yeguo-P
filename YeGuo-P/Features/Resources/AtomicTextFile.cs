using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

internal static class AtomicTextFile
{
    private static readonly object ConfigGate = new();
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    // Write beside the destination, then rename atomically. Never fall back to
    // truncating the live file, even when antivirus or another reader locks it.
    public static void Write(string path, string value, bool backup = false)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] data = Encoding.UTF8.GetBytes(value);
                stream.Write(data);
                stream.Flush(flushToDisk: backup);
            }
            if (backup && File.Exists(path))
                File.Replace(temp, path, path + ".bak", ignoreMetadataErrors: true);
            else
                File.Move(temp, path, overwrite: !backup);
        }
        finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public static void SaveConfig<T>(string path, T value)
    {
        lock (ConfigGate) Write(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), backup: true);
    }

    private static T ReadConfig<T>(string path) where T : class
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(stream, ReadOptions) ?? throw new JsonException("Empty configuration");
    }

    public static T LoadConfig<T>(string path, Func<T> defaults, bool allowDefaultOnCorrupt = false) where T : class
    {
        lock (ConfigGate)
        {
            bool corrupt = false;
            try { return ReadConfig<T>(path); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { return defaults(); }
            catch (JsonException)
            {
                corrupt = true;
                // Preserve the malformed file before recovery; never destroy the last good backup.
                File.Copy(path, path + ".corrupt-" + Guid.NewGuid().ToString("N"));
            }

            T? restored = null;
            try { restored = ReadConfig<T>(path + ".bak"); }
            catch (FileNotFoundException) { }
            catch (JsonException) { corrupt = true; }
            if (restored != null)
            {
                Write(path, JsonSerializer.Serialize(restored), backup: false);
                return restored;
            }
            if (corrupt && !allowDefaultOnCorrupt)
                throw new InvalidDataException("Configuration is damaged and no valid backup is available.");
            if (corrupt)
            {

                var fallback = defaults();
                Write(path, JsonSerializer.Serialize(fallback), backup: false);
                return fallback;
            }
            // Transient IO and permission errors are deliberately not replaced by defaults.
            return defaults();
        }
    }

    // The native protocol has no safe partial-write fallback; retry off the UI thread.
    public static Task WriteProtocolAsync(string path, string value) => Task.Run(async () =>
    {
        for (int attempt = 0; ; attempt++)
        {
            try { Write(path, value); return; }
            catch (Exception ex) when (attempt < 7 && ex is IOException or UnauthorizedAccessException) { await Task.Delay(20 * (attempt + 1)).ConfigureAwait(false); }
        }
    });
}
