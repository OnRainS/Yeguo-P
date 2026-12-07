using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using YeGuo.UI.Prototype;

void Check(bool ok, string label) {
    if (!ok) throw new Exception(label);
    Console.WriteLine("PASS: " + label);
}
var directory = args[0];
string one=Path.Combine(directory,"one.ase"), two=Path.Combine(directory,"two.aseprite"), other=Path.Combine(directory,"other.png");
File.WriteAllText(one,"synthetic"); File.WriteAllText(two,"synthetic"); File.WriteAllText(other,"synthetic");
using var state=JsonDocument.Parse("""
{"documentId":20,"documents":[{"id":20},{"id":10},{"id":30}],
"views":[{"documentId":10},{"documentId":0},{"documentId":20},{"documentId":10}]}
""");
Check(StudioSessionState.DocumentOrder(state.RootElement).SequenceEqual(new[]{10,20,30}),"tab order, duplicate views and non-document views");
using var withoutViews=JsonDocument.Parse("""{"documents":[{"id":20},{"id":10}]}""");
Check(StudioSessionState.DocumentOrder(withoutViews.RootElement).SequenceEqual(new[]{20,10}),"legacy document list");
var raw=new StudioSessionState(new[]{"one.ase","two.aseprite","missing.ase","one.ase","other.png"},"one.ase");
var json=JsonSerializer.Serialize(raw);
var resolved=JsonSerializer.Deserialize<StudioSessionState>(json)!.Resolve(p=>Path.GetFullPath(p,directory));
Check(resolved.Projects.SequenceEqual(new[]{one,two}) && resolved.ActiveProject==one,"serialize, resolve portable paths, preserve order and active document");
var fallback=(raw with {ActiveProject="missing.ase"}).Resolve(p=>Path.GetFullPath(p,directory));
Check(fallback.ActiveProject==two,"missing active document falls back to remaining tab");
File.Delete(one);
resolved=raw.Resolve(p=>Path.GetFullPath(p,directory));
Check(resolved.Projects.SequenceEqual(new[]{two}) && resolved.ActiveProject==two,"deleted file is skipped without preventing restore");
Check(new StudioSessionState(Array.Empty<string>(),null).Resolve(p=>p).Projects.Length==0,"empty session");
