using System;
using System.IO;
using System.Reflection;
using YeGuo.Light.Protocol.Abstractions;
namespace YeGuo.Light.Desktop {
 internal static class PrivateBridgeLoader {
  internal static IGameBridgeFactory LoadFactory(){
   var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"YeGuo.Light.Bridge.dll");
   if(!File.Exists(path)) throw new FileNotFoundException("YeGuo Light private bridge is missing.",path);
   var asm=Assembly.LoadFrom(path);
   foreach(var t in asm.GetTypes()) if(typeof(IGameBridgeFactory).IsAssignableFrom(t)&&!t.IsAbstract)
    return (IGameBridgeFactory)Activator.CreateInstance(t);
   throw new InvalidDataException("Private bridge factory was not found.");
  }
 }
}
