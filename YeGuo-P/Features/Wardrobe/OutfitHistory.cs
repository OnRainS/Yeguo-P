using System;
using System.Collections.Generic;
using System.Linq;
namespace YeGuo.UI.Prototype;
internal sealed class OutfitState
{
 public int[] Slots {get;set;} = new int[10];
 public int Sex {get;set;} = 2;
 public int FaceType {get;set;} = 1;
 public int[] CostumeSexes {get;set;} = new int[10];
 public OutfitState Clone() => new() { Slots=(int[])Slots.Clone(),Sex=Sex,FaceType=FaceType,CostumeSexes=(int[])CostumeSexes.Clone() };
 public bool SameAs(OutfitState x) => Sex==x.Sex && FaceType==x.FaceType && Slots.SequenceEqual(x.Slots) && CostumeSexes.SequenceEqual(x.CostumeSexes);
 public void Validate() { if (Slots.Length!=10 || Slots.Any(v=>v<0) || (Sex!=1 && Sex!=2) || FaceType<1 || (FaceType>22 && FaceType<100000) || CostumeSexes.Length!=10 || CostumeSexes.Any(v=>v<0||v>2)) throw new ArgumentException("Invalid outfit state"); }
}
internal sealed class OutfitHistory
{
 private readonly List<OutfitState> undo=new(),redo=new();
 public OutfitState Current {get;private set;} = new();
 public bool CanUndo=>undo.Count>0;
 public bool CanRedo=>redo.Count>0;
 private static void Push(List<OutfitState> a,OutfitState v){if(a.Count>=100)a.RemoveAt(0);a.Add(v.Clone());}
 public bool Apply(OutfitState next){next.Validate();if(Current.SameAs(next))return false;Push(undo,Current);redo.Clear();Current=next.Clone();return true;}
 public bool Undo(){if(!CanUndo)return false;Push(redo,Current);Current=undo[^1].Clone();undo.RemoveAt(undo.Count-1);return true;}
 public bool Redo(){if(!CanRedo)return false;Push(undo,Current);Current=redo[^1].Clone();redo.RemoveAt(redo.Count-1);return true;}
}
