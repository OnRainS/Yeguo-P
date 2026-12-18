using System;
using System.Collections.Generic;
using System.Linq;
namespace YeGuo.Light.Core
{
public sealed class OutfitState
{
 public int[] Slots {get;set;} = new int[10];
 public int Sex {get;set;} = 2;
 public int FaceType {get;set;} = 1;
 public int[] CostumeSexes {get;set;} = new int[10];
 public OutfitState Clone() => new OutfitState() { Slots=(int[])Slots.Clone(),Sex=Sex,FaceType=FaceType,CostumeSexes=(int[])CostumeSexes.Clone() };
 public bool SameAs(OutfitState x) => Sex==x.Sex && FaceType==x.FaceType && Slots.SequenceEqual(x.Slots) && CostumeSexes.SequenceEqual(x.CostumeSexes);
 public void Validate() { if (Slots.Length!=10 || Slots.Any(v=>v<0) || (Sex!=1 && Sex!=2) || FaceType<1 || (FaceType>22 && FaceType<100000) || CostumeSexes.Length!=10 || CostumeSexes.Any(v=>v<0||v>2)) throw new ArgumentException("Invalid outfit state"); }
}
}
