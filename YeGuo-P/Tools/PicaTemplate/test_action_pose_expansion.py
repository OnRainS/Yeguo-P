from pathlib import Path
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''    var inferred = DiyBatchImport.Infer("漂亮_f_hair123.png");'''
assert needle in s
test='''    // Native actor8 motion atlas supplies actual target pose bounding silhouettes.
    string poseReference = Path.Combine(Directory.GetCurrentDirectory(),
        "Assets", "ActionPoseReference", "actor8_atlas.png");
    using (var neutral = new SKBitmap(700, 840, SKColorType.Bgra8888, SKAlphaType.Premul))
    {
        neutral.Erase(SKColors.Transparent);
        foreach (int row in new[] { 2, 5, 9, 12 })
        for (int py = 0; py < 60; py++)
        for (int px = 0; px < 40; px++)
            neutral.SetPixel(px, row * 60 + py, SKColors.Magenta);
        // User-authored poses always win over an auto-generated frame.
        neutral.SetPixel(41, 120 + 30, SKColors.Green);
        int expanded = ActionPoseExpander.Expand(neutral, "cset", poseReference);
        Check(expanded == 67 && neutral.GetPixel(41, 150) == SKColors.Green &&
            neutral.GetPixel(41, 300 + 30).Alpha > 0 &&
            neutral.GetPixel(41, 540 + 30).Alpha > 0,
            "auto pose generator fills arm/leg action strips and preserves manually drawn frames");
        Check(ActionPoseExpander.Expand(neutral, "hair", poseReference) == 0,
            "hair templates never get synthetic limb action strips");
        Check(ActionPoseExpander.Expand(neutral, "cset", poseReference) == 0,
            "repeating pose expansion never overwrites generated artwork");
    }
    Console.WriteLine("PASS: H5 actor8 reference-guided limb pose expansion");
'''
s=s.replace(needle,test+needle)
p.write_text(s,"utf8")
print("added H5 motion strip tests")
