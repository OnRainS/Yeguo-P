using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
namespace YeGuo.Light.OuterLauncher {
 static class Program {
  [STAThread] static void Main(string[] args) {
   try {
    string root=AppDomain.CurrentDomain.BaseDirectory;
    string target=Path.Combine(root,"current","YeGuo.Light.exe");
    if(!File.Exists(target)) throw new FileNotFoundException("YeGuo Light 当前版本不存在。",target);
    var p=new ProcessStartInfo(target){WorkingDirectory=Path.GetDirectoryName(target),UseShellExecute=true,Arguments=string.Join(" ",args.Select(Quote))};
    Process.Start(p);
   } catch(Exception ex) { MessageBox.Show(ex.Message,"YeGuo Light",MessageBoxButtons.OK,MessageBoxIcon.Error); }
  }
  static string Quote(string s) { if(string.IsNullOrEmpty(s))return "\"\""; return "\""+s.Replace("\\","\\\\").Replace("\"","\\\"")+"\""; }
 }
}
