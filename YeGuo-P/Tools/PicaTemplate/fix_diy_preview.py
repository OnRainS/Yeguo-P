from pathlib import Path
p=Path("MainWindow.axaml.cs")
s=p.read_text("utf8")
old='''        if (!suit && (RenderState.Slots[2] == 0 || (Meta("clot")?.displaytemplate ?? false)))
            Draw(Path.Combine(root, "model_" + sex + "body.png"));'''
new='''        // DIY tops are transparent overlays. They do not replace the actor's torso.
        // Official costumes continue to honor the H5 displaytemplate flag.
        bool diyTop = RenderEquipped.TryGetValue("clot", out var selectedTop)
            && selectedTop != null
            && RenderState.Slots[2] > 0
            && FindCostumeFile(2, "body.png") != null
            && !CostumePrefixes(2).Any(prefix => _meta.ContainsKey(
                prefix + "_clot" + RenderState.Slots[2].ToString("000")));
        if (!suit && (RenderState.Slots[2] == 0 || diyTop || (Meta("clot")?.displaytemplate ?? false)))
            Draw(Path.Combine(root, "model_" + sex + "body.png"));'''
assert old in s
s=s.replace(old,new)
p.write_text(s,"utf8")
print("DIY tops preserve large actor torso while official metadata remains respected")
