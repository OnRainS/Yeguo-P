from pathlib import Path
p=Path("MainWindow.axaml.cs");s=p.read_text("utf8")
needle='''    private readonly HashSet<int> _diyGarmentIds = new();'''
assert needle in s;s=s.replace(needle,needle+'''
    // In-memory render metadata avoids reading DIY JSON repeatedly for every preview frame.
    private readonly Dictionary<int, CostumeMeta> _diyRenderMetadata = new();''')
needle='''            _diyGarmentIds.Add(item.Id);'''
assert needle in s;s=s.replace(needle,'''            _diyGarmentIds.Add(item.Id);
            _diyRenderMetadata[item.Id] = new CostumeMeta
            {
                coverHead = item.CoverHead,
                displaytemplate = item.DisplayTemplate,
                useMask = item.UseMask,
                motionName = item.MotionName
            };''',1)
old='''        if (RenderEquipped.TryGetValue(part, out var equipped) && _diyGarmentIds.Contains(equipped.Id))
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
        }'''
new='''        if (RenderEquipped.TryGetValue(part, out var equipped) &&
            _diyRenderMetadata.TryGetValue(equipped.Id, out var localMeta))
            return localMeta;'''
assert old in s;s=s.replace(old,new)
needle='''        _diyGarmentIds.Clear();
        LoadGarments();'''
assert needle in s;s=s.replace(needle,'''        _diyGarmentIds.Clear();
        _diyRenderMetadata.Clear();
        LoadGarments();''')
p.write_text(s,"utf8")
print("cached DIY metadata for render loop")
