from pathlib import Path
p=Path("PicaLayerExporter.cs");s=p.read_text("utf8")
old='''            using var snapshot = surface.Snapshot();
            using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);'''
new='''            using var snapshot = surface.Snapshot();
            using var finalAtlas = SKBitmap.FromImage(snapshot)
                ?? throw new InvalidOperationException("无法创建动作展开图集。");
            // Only explicit compact authoring templates use geometric pose expansion.
            // Original H5 ZIPs and imported atlas images are not modified.
            if (compact && data.TryGetProperty("motionExpansion", out var expansion) &&
                expansion.GetString() == "auto-reference-poses-v1")
                ActionPoseExpander.Expand(finalAtlas, data.GetProperty("part").GetString() ?? "");
            using var finished = SKImage.FromBitmap(finalAtlas);
            using var encoded = finished.Encode(SKEncodedImageFormat.Png, 100);'''
assert old in s;s=s.replace(old,new);p.write_text(s,"utf8")
p=Path("Tools/PicaTemplate/make_compact.py");s=p.read_text("utf8")
old='''       "regions":mappings}'''
new='''       "regions":mappings,
       "motionExpansion":"auto-reference-poses-v1" if part in ("clot","coat","pant","cset") else "none"}'''
assert old in s;s=s.replace(old,new)
p.write_text(s,"utf8")
p=Path("LibreSpriteExchange.cs");s=p.read_text("utf8").replace('stem + "_v18.ase"','stem + "_v19.ase"');p.write_text(s,"utf8")
print("wired motion expansion manifest and v19 templates")
