from pathlib import Path
p=Path("LibreSpriteExchange.cs");s=p.read_text("utf8")
s=s.replace('Path.GetFileName(_lastTemplate).Contains("_compact_", StringComparison.OrdinalIgnoreCase)',
'''(Path.GetFileName(_lastTemplate).Contains("_compact_", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(_lastTemplate).Contains("_tutorial_", StringComparison.OrdinalIgnoreCase))''')
s=s.replace('string stem = $"yeguo_{part}_{sex}_compact";','string stem = $"yeguo_{part}_{sex}_tutorial";')
s=s.replace('string target = Path.Combine(WorkshopDirectory, stem + "_v20.ase");','string target = Path.Combine(WorkshopDirectory, stem + "_v21.ase");')
old='''                LibreSpriteStatus.Text = $"已打开{(sex == "m" ? "男性" : "女性")}{(part == "hair" ? "发型" : "上衣")}多图层模板";'''
new='''                string partName = part switch
                {
                    "hair" => "发型", "cset" => "套装", "clot" => "上衣",
                    "pant" => "裤装", "coat" => "外套", "hats" => "帽子",
                    "bear" => "胡须", "glas" => "眼镜", "mask" => "面饰",
                    "wing" => "翅膀", _ => part
                };
                LibreSpriteStatus.Text = $"已打开{(sex == "m" ? "男性" : "女性")}{partName}实例教程模板；教程提示层不参与导出。";'''
assert old in s
s=s.replace(old,new)
p.write_text(s,"utf8")
p=Path("MainWindow.axaml");s=p.read_text("utf8")
s=s.replace('''<TextBlock Text="普通套装只需 7 个绘制层；上衣、裤装、套装的动作姿态会自动补齐。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>''',
'''<TextBlock Text="每个部件均带彩色教程提示层；普通套装只需 7 个绘制层。提示层不会导出。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>''')
p.write_text(s,"utf8")
# Add tutorial layer export isolation test.
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''        Console.WriteLine("PASS: actual LibreSprite ASE layers -> complete arm action strips");'''
assert needle in s
test='''        string baseTemplate = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_compact.ase");
        string baseManifest = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_compact.yeguo.json");
        string tutorialTemplate = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.ase");
        string tutorialManifest = Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.yeguo.json");
        string basePng = Path.Combine(processorRoot, "base-without-guide.png");
        string tutorialPng = Path.Combine(processorRoot, "tutorial-guide-not-exported.png");
        PicaLayerExporter.Export(baseTemplate, baseManifest, basePng, libExe);
        PicaLayerExporter.Export(tutorialTemplate, tutorialManifest, tutorialPng, libExe);
        using var baseAtlas = SKBitmap.Decode(basePng);
        using var tutorialAtlas = SKBitmap.Decode(tutorialPng);
        bool samePixels = baseAtlas.Width == tutorialAtlas.Width && baseAtlas.Height == tutorialAtlas.Height;
        for (int py = 0; py < baseAtlas.Height && samePixels; py++)
        for (int px = 0; px < baseAtlas.Width; px++)
            if (baseAtlas.GetPixel(px, py) != tutorialAtlas.GetPixel(px, py))
            { samePixels = false; break; }
        Check(samePixels, "tutorial guide layer is excluded from final H5 PNG");
        Console.WriteLine("PASS: actual LibreSprite ASE layers -> complete arm action strips");
        Console.WriteLine("PASS: tutorial template layer never leaks into exported atlas");'''
s=s.replace(needle,test)
p.write_text(s,"utf8")
# Ship tutorial manuals and map images beside the app as well as in the source tree.
p=Path("YeGuo.UI.Prototype.csproj");s=p.read_text("utf8")
needle='''    <Content Include="Tools\\\\PicaTemplate\\\\output\\\\*.yeguo.json" Link="PicaTemplate\\\\%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />'''
assert needle in s
s=s.replace(needle,needle+'''
    <Content Include="Tools\\\\PicaTemplate\\\\tutorials\\\\**\\\\*" Link="PicaTemplate\\\\tutorials\\\\%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />''')
p.write_text(s,"utf8")
print("tutorial ASE templates integrated into app workflow; export isolation test added")
