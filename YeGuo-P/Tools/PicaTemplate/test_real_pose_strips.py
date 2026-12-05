from pathlib import Path
p=Path("Tests/HistorySmoke.cs");s=p.read_text("utf8")
needle='''            if (realCase.Code == "f_glas231")
            {'''
test='''            if (realCase.Code == "f_cset3589")
            {
                using var originalZip = ZipFile.OpenRead(Path.Combine(realRoot, realCase.Code, "asset.zip"));
                using var stream = originalZip.GetEntry("symbols/1.png")!.Open();
                using var originalSheet = SKBitmap.Decode(stream);
                foreach (var pose in new[]
                {
                    (File: "pose_front_arm_primary.png", Y: 120, Frames: 15),
                    (File: "pose_front_arm_secondary.png", Y: 180, Frames: 9),
                    (File: "pose_back_arm_primary.png", Y: 540, Frames: 15),
                    (File: "pose_back_arm_secondary.png", Y: 600, Frames: 9),
                    (File: "pose_front_leg.png", Y: 300, Frames: 12),
                    (File: "pose_back_leg.png", Y: 720, Frames: 12)
                })
                {
                    using var strip = SKBitmap.Decode(Path.Combine(folder, pose.File));
                    Check(strip is { Height: 60 } && strip.Width == pose.Frames * 40,
                        "native H5 pose strip keeps its exact frame dimensions: " + pose.File);
                    bool identical = true;
                    for (int py = 0; py < 60 && identical; py++)
                    for (int px = 0; px < pose.Frames * 40; px++)
                        if (strip.GetPixel(px, py) != originalSheet.GetPixel(px, pose.Y + py))
                        {
                            identical = false;
                            break;
                        }
                    Check(identical, "native H5 pose strip is pixel-identical to official ZIP: " + pose.File);
                }
            }
            if (realCase.Code == "f_glas231")
            {'''
assert needle in s;s=s.replace(needle,test,1)
p.write_text(s,"utf8")
p=Path("MainWindow.axaml");s=p.read_text("utf8")
old='''                  <TextBlock Text="模板参考层不会导出。发型只绘制前发、后发及小人物两个方向。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>'''
new='''                  <TextBlock Text="普通套装只需 7 个绘制层；上衣、裤装、套装的动作姿态会自动补齐。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>'''
assert old in s;s=s.replace(old,new)
old='''                  <TextBlock Text="使用官方 ZIP 文件结构导出；特殊部位、动画及四方向效果仍需逐项核对。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>'''
new='''                  <TextBlock Text="自动动作姿态为参考底模几何推算，并非官方逐帧绘制的完全复制；特殊造型需要校正。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>'''
assert old in s;s=s.replace(old,new)
p.write_text(s,"utf8")
print("added pixel identity tests for six real H5 strips and clarified UI")
