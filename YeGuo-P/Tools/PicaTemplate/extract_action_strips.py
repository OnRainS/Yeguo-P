from pathlib import Path
p=Path("CostumePackageProcessor.cs");s=p.read_text("utf8")
needle='''        foreach (int direction in new[] { 1, 3, 5, 7 })
        {'''
# first occurrence inside CreateStandardOutputs? inspect earlier had first in CreateStandardOutputs likely.
assert needle in s
new='''        // Preserve all native H5 action poses. The traditional dir1/3/5/7
        // preview files below are only neutral poses and cannot represent
        // the complete arm/leg action atlas.
        if (part is "clot" or "coat" or "cset")
        {
            SavePoseStrip(source, folder, "pose_front_arm_primary.png", 120, 15);
            SavePoseStrip(source, folder, "pose_front_arm_secondary.png", 180, 9);
            SavePoseStrip(source, folder, "pose_back_arm_primary.png", 540, 15);
            SavePoseStrip(source, folder, "pose_back_arm_secondary.png", 600, 9);
        }
        if (part is "pant" or "cset")
        {
            SavePoseStrip(source, folder, "pose_front_leg.png", 300, 12);
            SavePoseStrip(source, folder, "pose_back_leg.png", 720, 12);
        }
        foreach (int direction in new[] { 1, 3, 5, 7 })
        {'''
s=s.replace(needle,new,1)
needle='''    private static void CreateSmallHeadOutputs(SKBitmap source, string folder, bool useMask)
    {'''
new='''    private static void SavePoseStrip(SKBitmap atlas, string folder, string file, int rowY, int frames)
    {
        using var pixels = Crop(atlas, 0, rowY, frames * 40, 60);
        SavePng(pixels, Path.Combine(folder, file));
    }

    private static void CreateSmallHeadOutputs(SKBitmap source, string folder, bool useMask)
    {'''
assert needle in s;s=s.replace(needle,new)
p.write_text(s,"utf8")
print("preserve exact native H5 action pose strips for arm/leg")
