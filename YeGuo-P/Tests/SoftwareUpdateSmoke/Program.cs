using YeGuo.UI.Prototype;
using Velopack;
using System.Text.Json;

VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
var root = UserDataLocation.InstallationRoot;
if (args.Contains("--policy"))
{
    if (!SoftwareUpdateService.IsNewer("0.3.0-rc.10", "0.3.0-rc.2") ||
        !SoftwareUpdateService.IsNewer("0.3.0", "0.3.0-rc.10") ||
        SoftwareUpdateService.IsNewer("0.3.0-rc.2", "0.3.0") ||
        SoftwareUpdateService.IsNewer("0.3.0", "0.3.0") ||
        SoftwareUpdateService.IsNewer("bad", "0.3.0")) throw new Exception("Version precedence");
    var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    var current = Path.Combine(tmp,"current");
    Directory.CreateDirectory(current);
    try {
        if (UserDataLocation.ResolveInstallationRoot(current) != current) throw new Exception("Unmanaged root");
        File.WriteAllText(Path.Combine(tmp,"Update.exe"),"fixture");
        File.WriteAllText(Path.Combine(current,"sq.version"),"fixture");
        if (UserDataLocation.ResolveInstallationRoot(current) != tmp) throw new Exception("Managed root");
        var home = Path.Combine(tmp, "YeGuo");
        var app = Path.Combine(home, "App");
        var active = Path.Combine(app, "current");
        Directory.CreateDirectory(active);
        File.WriteAllText(Path.Combine(home, ".yeguo-install"), "YeGuoP/1");
        File.WriteAllText(Path.Combine(app, "Update.exe"), "fixture");
        File.WriteAllText(Path.Combine(active, "sq.version"), "fixture");
        if (UserDataLocation.ResolveInstallationRoot(active) != home) throw new Exception("Selectable root");
        var user = Path.Combine(home, "UserData");
        Directory.CreateDirectory(user);
        var keep = Path.Combine(user, "wardrobe.txt");
        File.WriteAllText(keep, "preserve");
        Directory.Delete(app, true);
        if (File.ReadAllText(keep) != "preserve") throw new Exception("Uninstall removed user data");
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
if (args.Contains("--prepare-only") || args.Contains("--update") || args.Contains("--update-restart"))
{
    var state = await SoftwareUpdateService.UpdateAsync(true);
    File.WriteAllText(Path.Combine(root,"UserData","update-result.json"),JsonSerializer.Serialize(state));
    if (!SoftwareUpdateService.IsPrepared(state))
        throw new Exception("Not prepared: " + state.Error + " / " + state.Stage);
    if (args.Contains("--prepare-only")) { Console.WriteLine("PASS verified update " + state.Latest); return; }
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
