from pathlib import Path
p=Path("ActionPoseExpander.cs");s=p.read_text("utf8")
s=s.replace('''if (part is "cset" or "pant" ||
            (part is "clot" or "coat" && HasPaint(atlas, 0, 5 * CellHeight)))''',
'''if ((part is "cset" or "pant") ||
            ((part is "clot" or "coat") && HasPaint(atlas, 0, 5 * CellHeight)))''')
s=s.replace('''if (part is "cset" or "pant" ||
            (part is "clot" or "coat" && HasPaint(atlas, 0, 12 * CellHeight)))''',
'''if ((part is "cset" or "pant") ||
            ((part is "clot" or "coat") && HasPaint(atlas, 0, 12 * CellHeight)))''')
p.write_text(s,"utf8")
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''        foreach (var strip in new[] { (row: 2, frames: 15), (row: 3, frames: 9),
            (row: 9, frames: 15), (row: 10, frames: 9) })'''
replace='''        foreach (var strip in new[] { (row: 2, frames: 15), (row: 3, frames: 9),
            (row: 9, frames: 15), (row: 10, frames: 9),
            (row: 5, frames: 12), (row: 12, frames: 12) })'''
assert needle in s;s=s.replace(needle,replace)
needle='''        Console.WriteLine("PASS: tutorial template layer never leaks into exported atlas");'''
replace='''        Check(File.Exists(Path.Combine(fixtureRoot, "output", "yeguo_clot_f_tutorial.ase")) &&
            File.Exists(Path.Combine(fixtureRoot, "output", "yeguo_coat_f_tutorial.ase")),
            "upper garment and coat templates include optional long-hem layers");
        Console.WriteLine("PASS: tutorial template layer never leaks into exported atlas");'''
assert needle in s;s=s.replace(needle,replace)
p.write_text(s,"utf8")
print("fixed optional hem pose conditions and expanded integration assertions")
