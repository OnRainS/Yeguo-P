using System;
using System.IO;

namespace YeGuo.UI.Prototype;

// Logging is best-effort and never hides fatal exceptions or resumes a broken UI.
internal static class CrashLog
{
    private static readonly object Gate = new();
    internal static string LogDirectory => ResourcePaths.Logs;

    internal static void Write(string source, object? error)
    {
        try
        {
            lock (Gate)
            {
                string dir = LogDirectory;
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "errors.log");
                if (File.Exists(file) && new FileInfo(file).Length > 2 * 1024 * 1024)
                    File.Move(file, file + ".old", true);
                File.AppendAllText(file, $"[{DateTimeOffset.Now:O}] {source} | {Environment.Version}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception) { /* Do not mask the original exception. */ }
    }
}
