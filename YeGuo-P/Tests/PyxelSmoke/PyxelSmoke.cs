using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YeGuo.UI.Prototype;

string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
Environment.SetEnvironmentVariable("YEGUO_ASSET_ROOT", root);
Environment.SetEnvironmentVariable("YEGUO_PYTHON", Path.Combine(root,"Tools/PyxelLab/.venv/Scripts/python.exe"));
using var worker = new StudioPyxelService();
void Need(bool condition, string label) { if (!condition) throw new Exception(label); Console.WriteLine("PASS: " + label); }
string script = "SIZE=(2,1)\nFRAME_COUNT=2\nDURATION_MS=120\nPALETTE=[0,0x1234ab]\nprint('脚本日志')\ndef render(i,image):\n image.cls(0)\n image.pset(i,0,1)\n";
var result = await worker.RenderAsync("中文颜色测试.py", script, CancellationToken.None);
Need(result.Width==2 && result.Height==1 && result.Frames==2 && result.Duration==120, "headless dimensions, count and duration");
Need(result.Pixels.SequenceEqual(new byte[]{0x12,0x34,0xab,255,0,0,0,0,0,0,0,0,0x12,0x34,0xab,255}), "RGBA byte order, transparent index and frame order");
Need(result.Log.Contains("脚本日志"), "stdout logs cannot corrupt protocol");
var second = await worker.RenderAsync("reuse.py", script, CancellationToken.None);
Need(second.Pixels.SequenceEqual(result.Pixels), "persistent worker repeat generation");
try { await worker.RenderAsync("bad.py", "raise ValueError('expected failure')", CancellationToken.None); throw new Exception("exception swallowed"); }
catch (InvalidOperationException ex) { Need(ex.Message.Contains("expected failure"), "script error surfaced without pixel result"); }
try { await worker.RenderAsync("palette.py", script.Replace("image.pset(i,0,1)","image.pset(i,0,5)"), CancellationToken.None); throw new Exception("bad index accepted"); }
catch (InvalidOperationException ex) { Need(ex.Message.Contains("色号"), "invalid palette index rejected"); }
using (var cancel = new CancellationTokenSource(300)) {
    try { await worker.RenderAsync("loop.py", "while True: pass", cancel.Token); throw new Exception("cancel ignored"); }
    catch (OperationCanceledException) { Need(true,"infinite script cancelled and owned process stopped"); }
}
Need((await worker.RenderAsync("recover.py",script,CancellationToken.None)).Pixels.SequenceEqual(result.Pixels), "worker recovers after error and cancellation");
try { await worker.RenderAsync("timeout.py", "while True: pass", CancellationToken.None); throw new Exception("timeout ignored"); }
catch (TimeoutException) { Need(true, "20-second script timeout leaves worker restartable"); }
Need((await worker.RenderAsync("after-timeout.py",script,CancellationToken.None)).Pixels.SequenceEqual(result.Pixels), "worker recovery after timeout");
try { await worker.RenderAsync("crash.py", "import os\nos._exit(3)", CancellationToken.None); throw new Exception("crash ignored"); }
catch (EndOfStreamException) { Need(true, "worker crash cannot return partial pixels"); }
Need((await worker.RenderAsync("after-crash.py",script,CancellationToken.None)).Pixels.SequenceEqual(result.Pixels), "worker recovery after crash");
string sample=Path.Combine(root,"Tools/PyxelLab/scene.py");
var demo=await worker.RenderAsync(sample,File.ReadAllText(sample),CancellationToken.None);
Need(demo.Width==64 && demo.Height==64 && demo.Frames==8 && demo.Pixels.Length==131072,"actual eight-frame hoodie example");
