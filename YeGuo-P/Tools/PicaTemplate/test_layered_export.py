from pathlib import Path
p=Path("Tests/HistorySmoke.csproj");s=p.read_text("utf8")
needle='''  <Compile Include="../ActionPoseExpander.cs" Link="ActionPoseExpander.cs"/>'''
assert needle in s
s=s.replace(needle,needle+'''
  <Compile Include="../PicaLayerExporter.cs" Link="PicaLayerExporter.cs"/>
  <Compile Include="../ResourceLocator.cs" Link="ResourceLocator.cs"/>''')
p.write_text(s,"utf8")
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''    Console.WriteLine("PASS: H5 actor8 reference-guided limb pose expansion");'''
assert needle in s
s=s.replace(needle,needle+'''
    string fixtureRoot = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "PicaTemplate");
    string libExe = Path.Combine(Directory.GetCurrentDirectory(),
        "ThirdParty", "LibreSprite", "libresprite.exe");
    string templateManifest = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_compact.yeguo.json");
    string projectFixture = Path.Combine(fixtureRoot, "fixtures", "clot_pose_test.ase");
    if (File.Exists(libExe) && File.Exists(projectFixture) && File.Exists(templateManifest))
    {
        string finishedSheet = Path.Combine(processorRoot, "clot-with-poses.png");
        PicaLayerExporter.Export(projectFixture, templateManifest, finishedSheet, libExe);
        Check(DiyAtlasDraft.Inspect(finishedSheet, "clot").CanWearInSimulator,
            "Libresprite v20 clothing template exports a wearable transparent 700x840 H5 atlas");
        using var sheet = SKBitmap.Decode(finishedSheet);
        foreach (var strip in new[] { (row: 2, frames: 15), (row: 3, frames: 9),
            (row: 9, frames: 15), (row: 10, frames: 9) })
        {
            int occupied = 0;
            for (int frame = 0; frame < strip.frames; frame++)
            {
                bool painted = false;
                for (int y = 0; y < 60 && !painted; y++)
                for (int x = 0; x < 40; x++)
                    if (sheet.GetPixel(frame * 40 + x, strip.row * 60 + y).Alpha > 0)
                    { painted = true; break; }
                if (painted) occupied++;
            }
            Check(occupied == strip.frames,
                "LibreSprite to official atlas expands the complete native H5 arm pose strip row " + strip.row);
        }
        Console.WriteLine("PASS: actual LibreSprite ASE layers -> complete arm action strips");
    }''')
p.write_text(s,"utf8")
print("integration test ASE->libresprite CLI->H5 atlas")
