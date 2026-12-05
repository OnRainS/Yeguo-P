using System;
using System.IO;
using YeGuo.UI.Prototype;
var file = args[0];
HairDraftSplitter.CopySketchToFrontAndBack(file);
if (!File.Exists(file + ".split.tmp") && Directory.GetFiles(Path.GetDirectoryName(file)!, Path.GetFileName(file) + ".before-split-*.bak").Length == 1)
    Console.WriteLine("PASS: split with backup");
else throw new Exception("Missing backup or temporary file not cleaned");
