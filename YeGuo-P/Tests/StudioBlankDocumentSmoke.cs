using System;
using System.IO;
using System.IO.Compression;
using YeGuo.UI.Prototype;
for(int mode=0;mode<3;mode++)
for(int bg=0;bg<3;bg++){
    var file=StudioBlankDocument.Create(args[0],7,5,mode,bg);
    File.Move(file,Path.Combine(args[0],$"blank-{mode}-{bg}.ase"));
    file=Path.Combine(args[0],$"blank-{mode}-{bg}.ase");
    using var r=new BinaryReader(File.OpenRead(file));
    int depth=mode==0?32:mode==1?16:8;
    void Check(bool ok){if(!ok)throw new Exception($"Malformed blank mode={mode}, bg={bg}");}
    Check(r.ReadInt32()==r.BaseStream.Length && r.ReadUInt16()==0xA5E0 && r.ReadUInt16()==1);
    Check(r.ReadUInt16()==7 && r.ReadUInt16()==5 && r.ReadUInt16()==depth);
    r.BaseStream.Position=128;
    Check(r.ReadInt32()==r.BaseStream.Length-128 && r.ReadUInt16()==0xF1FA);
    Check(r.ReadUInt16()==(bg==0?2:3)); r.BaseStream.Position=144;
    int cels=0;
    while(r.BaseStream.Position<r.BaseStream.Length){
        long start=r.BaseStream.Position;int len=r.ReadInt32();ushort type=r.ReadUInt16();
        Check(len>=6 && start+len<=r.BaseStream.Length);
        if(type==0x2005){
            cels++;r.BaseStream.Position=start+6+16;
            Check(r.ReadUInt16()==7 && r.ReadUInt16()==5);
            using var z=new ZLibStream(r.BaseStream,CompressionMode.Decompress,true);
            using var data=new MemoryStream();z.CopyTo(data);var pixels=data.ToArray();
            Check(pixels.Length==7*5*depth/8);
            int bpp=depth/8;
            for(int p=0;p<pixels.Length;p+=bpp){
                if(depth==8)Check(pixels[p]==(bg==1?255:1));
                else {for(int j=0;j<bpp-1;j++)Check(pixels[p+j]==(bg==1?255:0));Check(pixels[p+bpp-1]==255);}
            }
        }
        r.BaseStream.Position=start+len;
    }
    Check(cels==(bg==0?0:1));
    Check(!File.Exists(Path.ChangeExtension(file,".yeguo.json")));
}
try { StudioBlankDocument.Create(args[0],65535,65535,0,0); throw new Exception("Missing size guard"); }
catch(ArgumentOutOfRangeException){}
Console.WriteLine("PASS: 9 blank documents, dimensions, colors, transparency and size guard");
