from pathlib import Path
p=Path("MainWindow.axaml.cs")
s=p.read_text("utf8")
a=s.index('        // DIY tops are transparent overlays.')
b=s.index('        if (!suit && (RenderState.Slots[3]',a)
s=s[:a]+'''        if (!suit && (RenderState.Slots[2] == 0 || (Meta("clot")?.displaytemplate ?? false)))
            Draw(Path.Combine(root, "model_" + sex + "body.png"));
'''+s[b:]
old='''        foreach (string prefix in CostumePrefixes(slot))
        {
            if (_meta.TryGetValue(prefix + "_" + part + serial.ToString("000"), out var result))
                return result;
        }
        return null;
    }'''
new='''        // Local DIY entries have the same render metadata contract as official costumes.
        // Resolve them from their own namespace before consulting official H5 metadata.
        if (RenderEquipped.TryGetValue(part, out var equipped) && _diyGarmentIds.Contains(equipped.Id))
        {
            var diy = DiyGarmentLibrary.Load(ResourcePaths.Data)
                .FirstOrDefault(x => x.Id == equipped.Id);
            if (diy != null)
                return new CostumeMeta
                {
                    coverHead = diy.CoverHead,
                    displaytemplate = diy.DisplayTemplate,
                    useMask = diy.UseMask,
                    motionName = diy.MotionName
                };
        }
        foreach (string prefix in CostumePrefixes(slot))
        {
            if (_meta.TryGetValue(prefix + "_" + part + serial.ToString("000"), out var result))
                return result;
        }
        return null;
    }'''
assert old in s
s=s.replace(old,new)
p.write_text(s,"utf8")
q=Path("DiyGarmentLibrary.cs")
t=q.read_text("utf8")
needle='''    public string YgCode { get; set; } = "";'''
assert needle in t
t=t.replace(needle,'''    public string YgCode { get; set; } = "";
    // H5 CostumeConfig-compatible local rendering fields; never stored in official metadata.
    public bool CoverHead { get; set; }
    public bool DisplayTemplate { get; set; } = true;
    public bool UseMask { get; set; }
    public string? MotionName { get; set; }''')
q.write_text(t,"utf8")
print("restored official render branch; local DIY config fields introduced")
