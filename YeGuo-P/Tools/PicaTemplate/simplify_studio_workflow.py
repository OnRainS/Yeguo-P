from pathlib import Path
p=Path("LibreSpriteExchange.cs");s=p.read_text("utf8")
needle='''            var reserved = _all.Select(x => (x.Id, x.Serial, x.Part, x.Sex)).ToArray();
            var candidate = new DiyBatchCandidate(destination, name, part, sex, destination);'''
replacement='''            var oldDiyIds = DiyGarmentLibrary.Load(ResourcePaths.Data)
                .Select(x => x.Id).ToHashSet();
            var reserved = _all.Select(x => (x.Id, x.Serial, x.Part, x.Sex)).ToArray();
            var candidate = new DiyBatchCandidate(destination, name, part, sex, destination);'''
assert needle in s;s=s.replace(needle,replacement)
needle='''            ReloadResourcesAfterChange();
            Render();
            LibreSpriteStatus.Text = "已导入自制服装，请在左侧「自制服装」中选择试穿。";'''
replacement='''            // Keep the official-format individual asset.zip next to the completed PNG:
            // one action produces both previewable sheet and an H5-compatible package.
            string? exportedPackage = null;
            var created = DiyGarmentLibrary.Load(ResourcePaths.Data)
                .FirstOrDefault(x => !oldDiyIds.Contains(x.Id));
            if (created != null)
            {
                string sourcePackage = Path.Combine(ResourcePaths.CostumeCache,
                    DiyGarmentLibrary.Code(created), "asset.zip");
                if (File.Exists(sourcePackage))
                {
                    string targetPackage = Path.Combine(WorkshopDirectory,
                        WorkshopResourceIndex.YgCode(created) + "_asset.zip");
                    try
                    {
                        File.Copy(sourcePackage, targetPackage, true);
                        exportedPackage = targetPackage;
                    }
                    catch (IOException) { /* The registered source package remains intact. */ }
                    catch (UnauthorizedAccessException) { /* The registered source package remains intact. */ }
                }
            }
            ReloadResourcesAfterChange();
            Render();
            LibreSpriteStatus.Text = exportedPackage == null
                ? "已加入自制服装，官方结构 ZIP 保存在本地素材库中。"
                : "已生成成品 PNG 与独立 H5 素材包，可在自制服装中试穿：" +
                  Environment.NewLine + Path.GetFileName(exportedPackage);'''
assert needle in s;s=s.replace(needle,replacement)
p.write_text(s,"utf8")
p=Path("MainWindow.axaml");s=p.read_text("utf8")
s=s.replace('Content="导出并试穿" Click="ExportAndTryOnLibreSprite_Click"','Content="一键完成并试穿" Click="ExportAndTryOnLibreSprite_Click"')
s=s.replace('Text="绘制 → 转换 → 试穿"','Text="选择模板 → 绘制服装 → 一键完成"')
s=s.replace('Text="模板可随时重新打开，原有绘制工程不会被覆盖。"','Text="自动生成 PNG 与 H5 素材包，原有绘制工程不会被覆盖。"')
s=s.replace('Text="目前发型支持专用图集转换；其他部位的专用图集映射仍在完善。"','Text="使用官方 ZIP 文件结构导出；特殊部位、动画及四方向效果仍需逐项核对。"')
p.write_text(s,"utf8")
print("one-click PNG+ZIP and try-on workflow")
