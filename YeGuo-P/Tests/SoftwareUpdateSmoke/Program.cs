using YeGuo.UI.Prototype;
using Velopack;
using System.Text.Json;

VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
var root = UserDataLocation.InstallationRoot;
if (args.Contains("--policy"))
{
    var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    var current = Path.Combine(tmp,"current");
    Directory.CreateDirectory(current);
    try {
        if (UserDataLocation.ResolveInstallationRoot(current) != current) throw new Exception("Unmanaged root");
        File.WriteAllText(Path.Combine(tmp,"Update.exe"),"fixture");
        File.WriteAllText(Path.Combine(current,"sq.version"),"fixture");
        if (UserDataLocation.ResolveInstallationRoot(current) != tmp) throw new Exception("Managed root");
    } finally { Directory.Delete(tmp,true); }
    if (SoftwareUpdateService.Read().Stage != SoftwareUpdateService.Phase.Unmanaged) throw new Exception("Developer build is managed");
    Console.WriteLine("PASS unmanaged guard, data root detection");
    return;
}
Directory.CreateDirectory(PortableData.Settings);
var marker = Path.Combine(UserDataLocation.DefaultRoot,"keep.txt");
if (!File.Exists(marker)) File.WriteAllText(marker,"preserve-me");
var version = SoftwareUpdateService.Version;
File.WriteAllText(Path.Combine(root,"UserData","probe.txt"),version);
if (args.Contains("--update") || args.Contains("--update-restart"))
{
    var state = await SoftwareUpdateService.UpdateAsync(true);
    File.WriteAllText(Path.Combine(root,"UserData","update-result.json"),JsonSerializer.Serialize(state));
    if (!SoftwareUpdateService.IsPrepared(state))
        throw new Exception("Not prepared: " + state.Error + " / " + state.Stage);
    if (args.Contains("--update-restart")) SoftwareUpdateService.RequestRestart();
    SoftwareUpdateService.ApplyAfterExit();
}

namespace YeGuo.UI.Prototype
{
    internal static class PortableData { internal static string Settings => Path.Combine(UserDataLocation.ActiveRoot,"Settings"); }
    internal static class CrashLog { internal static void Write(string name, object? e) => Console.Error.WriteLine(name + ": " + e); }
    internal sealed record StoragePreferences(string? ResourceRoot=null, string? ResourceSource=null,
        string? RuntimeRoot=null, string? SessionSource=null)
    {
        internal static string Resolve(string? value,string fallback) => value ?? fallback;
    }
}
