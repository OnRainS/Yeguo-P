from pathlib import Path
r=Path(__file__).resolve().parents[2]
p=r/"CostumePackageProcessor.cs";s=p.read_text("utf-8")
needle='''                                    using var firstFrame = Crop(animSource, 0, 0, 100, 150);'''
assert needle in s
s=s.replace(needle,'''                                    int eyeFrameCount = Math.Min(4, animSource.Width / 100);
                                    for (int eyeFrame = 0; eyeFrame < eyeFrameCount; eyeFrame++)
                                    {
                                        using var frameImage = Crop(animSource, eyeFrame * 100, 0, 100, 150);
                                        SavePng(frameImage, Path.Combine(outputFolder,
                                            $"head_front_eye_{eyeFrame}.png"));
                                    }
'''+needle,1)
p.write_text(s,"utf-8")
p=r/"MainWindow.axaml.cs";s=p.read_text("utf-8")
needle='''            var signature = GetDynamicFrameSignature();'''
assert needle in s
s=s.replace(needle,'''            var signature = GetDynamicFrameSignature();
            string? eyeAnimation = FindCostumeFile(7, "head_front_eye_0.png");
            if (eyeAnimation != null)
                signature += "|eye:" + (_animationClockMs / 250 % 4).ToString(System.Globalization.CultureInfo.InvariantCulture);''',1)
needle='''        Draw(Costume("glas", "head_front"));'''
assert needle in s
s=s.replace(needle,'''        Draw(FindCostumeFile(7, "head_front_eye_0.png") != null
            ? FindCostumeFile(7, "head_front_eye_" + (_animationClockMs / 250 % 4).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png")
                ?? Costume("glas", "head_front")
            : Costume("glas", "head_front"));''',1)
p.write_text(s,"utf-8")
print("Four-frame eye animation wired")
