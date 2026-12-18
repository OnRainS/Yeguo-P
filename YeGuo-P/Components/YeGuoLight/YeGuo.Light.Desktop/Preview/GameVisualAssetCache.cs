using System;
using System.IO;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace YeguoModules.Services.Catalog
{
    public static class GameVisualAssetCache
    {
        private static readonly object Gate = new object();
        private static NativeGameAssetIndex native;
        private static string nativeRoot;
        private static DateTime refresh;
        private static string nativeFingerprint;
        private static readonly SemaphoreSlim Downloads = new SemaphoreSlim(3, 3);
        private static readonly Dictionary<string,Task<bool>> Pending = new Dictionary<string,Task<bool>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string,DateTime> RetryAfter = new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
        private const string FlashResourceRoot = "https://cct.picatown.com/fpktgame20120715/res/";
        private const int MaximumSwfBytes = 32 * 1024 * 1024;

        public static string Root(string baseDirectory)
        {
            return Path.Combine(baseDirectory, "Caches", "GameAssets");
        }

        public static string Resolve(string baseDirectory, string resource, string nativeKey)
        {
            string root = Root(baseDirectory);
            string path = SafePath(root, resource);
            if (string.IsNullOrEmpty(nativeKey)) return path;
            if (path == null || SafePath(root, nativeKey) == null) return null;
            var snapshot = GetNativeIndex(baseDirectory);
            string exact = snapshot.ResolveKey(nativeKey);
            bool versioned = exact != nativeKey;
            string cacheKey = versioned ? exact.Replace("?v=", ".v_") : exact;
            string fromGame = SafePath(Path.Combine(root, "Native"), cacheKey);
            if (File.Exists(fromGame) && File.GetLastWriteTimeUtc(fromGame) >= snapshot.Stamp) return fromGame;
            byte[] bytes = snapshot.Read(exact);
            if (bytes != null)
            {
                try { Publish(fromGame, bytes); return fromGame; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return File.Exists(fromGame) ? fromGame : versioned ? null : path;
        }

        // Stream consumers never need to materialize CEF blockfile entries.
        // Keep Resolve() as the compatibility API for callers requiring an actual path.
        public static GameVisualAssetSource OpenSource(string baseDirectory, string resource, string nativeKey)
        {
            string root=Root(baseDirectory);
            string local=SafePath(root,resource);
            if(local==null)return null;
            if(string.IsNullOrEmpty(nativeKey))return new GameVisualAssetSource(null,null,null,local);
            if(SafePath(root,nativeKey)==null)return null;
            var snapshot=GetNativeIndex(baseDirectory);
            string exact=snapshot.ResolveKey(nativeKey);
            bool versioned=exact!=nativeKey;
            string extracted=SafePath(Path.Combine(root,"Native"),versioned?exact.Replace("?v=",".v_"):exact);
            string fallback=File.Exists(extracted)||versioned?extracted:local;
            return new GameVisualAssetSource(snapshot,exact,snapshot.GetIdentity(exact),fallback);
        }

        // Only a known original Flash SWF is considered here; never substitute an
        // unversioned file for a versioned manifest request.
        public static GameVisualAssetSource OpenFlashSource(string baseDirectory, string zipKey)
        {
            if (string.IsNullOrEmpty(zipKey) || !zipKey.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)) return null;
            string swf = zipKey.Substring(0,zipKey.Length-4)+".swf";
            return OpenSource(baseDirectory,"Flash/"+swf,swf);
        }

        private static string CacheFingerprint(string folder)
        {
            try
            {
                var index = new FileInfo(Path.Combine(folder,"index"));
                var blocks = new FileInfo(Path.Combine(folder,"data_1"));
                if (!index.Exists || !blocks.Exists) return null;
                return index.Length+"|"+index.LastWriteTimeUtc.Ticks+"|"+blocks.Length+"|"+blocks.LastWriteTimeUtc.Ticks;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static NativeGameAssetIndex GetNativeIndex(string baseDirectory)
        {
            lock (Gate)
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeGuo-Light", "CefCache", "Cache");
                bool newRoot = native == null || !string.Equals(nativeRoot,folder,StringComparison.OrdinalIgnoreCase);
                if (newRoot || DateTime.UtcNow >= refresh)
                {
                    string fingerprint = CacheFingerprint(folder);
                    if (newRoot || fingerprint != nativeFingerprint || native.HasInvalidEntries)
                    {
                        native = new NativeGameAssetIndex(folder);
                        nativeRoot = folder;
                        nativeFingerprint = fingerprint;
                    }
                    refresh = DateTime.UtcNow.AddSeconds(30);
                }
                return native;
            }
        }

        public static Task<bool> EnsureVersionedFurnitureAsync(string baseDirectory, string code)
        {
            if (string.IsNullOrEmpty(code) || !Regex.IsMatch(code, @"\A[A-Za-z0-9_-]+\z"))
                return Task.FromResult(false);
            string key = "furni/" + code + ".swf";
            string exact = GetNativeIndex(baseDirectory).ResolveKey(key);
            if (exact == key) return Task.FromResult(false);
            string target = SafePath(Path.Combine(Root(baseDirectory), "Native"), exact.Replace("?v=", ".v_"));
            if (target == null || File.Exists(target) || GetNativeIndex(baseDirectory).GetIdentity(exact)!=null) return Task.FromResult(false);
            lock (Gate)
            {
                Task<bool> task;
                if (Pending.TryGetValue(target, out task)) return task;
                DateTime retry;
                if (RetryAfter.TryGetValue(target, out retry) && retry > DateTime.UtcNow) return Task.FromResult(false);
                RetryAfter.Remove(target);
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Pending[target] = completion.Task;
                Task.Run(async () =>
                {
                    bool success = false;
                    try { success = await DownloadExactFurnitureAsync(baseDirectory, key, exact, target).ConfigureAwait(false); }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning("Flash furniture {0}: {1}", exact, ex.Message);
                    }
                    finally
                    {
                        lock (Gate)
                        {
                            Pending.Remove(target);
                            if (!success) RetryAfter[target] = DateTime.UtcNow.AddMinutes(2);
                        }
                        completion.TrySetResult(success);
                    }
                });
                return completion.Task;
            }
        }

        private static async Task<bool> DownloadExactFurnitureAsync(string baseDirectory, string key, string exact, string target)
        {
            await Downloads.WaitAsync().ConfigureAwait(false);
            try
            {
                if (File.Exists(target)) return true;
                if (GetNativeIndex(baseDirectory).ResolveKey(key) != exact) return false;
                var uri = new Uri(FlashResourceRoot + exact);
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect = false;
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (deadline.Token.Register(request.Abort))
                using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                using (var stream = response.GetResponseStream())
                using (var result = new MemoryStream())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > MaximumSwfBytes || stream == null)
                        return false;
                    var buffer = new byte[32768];
                    int count;
                    while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, deadline.Token).ConfigureAwait(false)) > 0)
                    {
                        if (result.Length + count > MaximumSwfBytes) return false;
                        result.Write(buffer, 0, count);
                    }
                    byte[] data = result.ToArray();
                    if (data.Length < 8 || (data[0] != 'F' && data[0] != 'C' && data[0] != 'Z') ||
                        data[1] != 'W' || data[2] != 'S' || BitConverter.ToUInt32(data, 4) < 8 ||
                        BitConverter.ToUInt32(data, 4) > MaximumSwfBytes) return false;
                    if (GetNativeIndex(baseDirectory).ResolveKey(key) != exact) return false;
                    Publish(target, data);
                    return true;
                }
            }
            finally { Downloads.Release(); }
        }

        private static void Publish(string target, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, data);
                if (File.Exists(target)) File.Replace(temporary, target, null);
                else File.Move(temporary, target);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static string SafePath(string root, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative)) return null;
            string[] parts = relative.Replace('\\','/').Split('/');
            foreach (string part in parts)
            {
                if (part.Length == 0 || part == "." || part == "..") return null;
                foreach (char c in part)
                    if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-' || c == '.'))
                        return null;
            }
            return Path.Combine(root, Path.Combine(parts));
        }
    }
}
