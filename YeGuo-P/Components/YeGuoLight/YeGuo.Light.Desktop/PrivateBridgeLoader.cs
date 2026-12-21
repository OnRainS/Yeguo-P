using System;
using System.IO;
using System.Reflection;
using YeGuo.Light.Protocol.Abstractions;
namespace YeGuo.Light.Desktop {
 internal static class PrivateBridgeLoader {
  internal static IGameBridgeFactory LoadFactory(){
   var path=Path.Combine(LightPaths.ComponentDirectory,"YeGuo.Light.Bridge.dll");
   if(!File.Exists(path)) throw new FileNotFoundException("YeGuo Light private bridge is missing.",path);
   var asm=Assembly.LoadFrom(path);
   Type[] types; try { types=asm.GetTypes(); } catch(ReflectionTypeLoadException ex) { throw new InvalidDataException("Bridge dependencies: "+string.Join(" | ", Array.ConvertAll(ex.LoaderExceptions, e=>e.ToString())),ex); } foreach(var t in types) if(typeof(IGameBridgeFactory).IsAssignableFrom(t)&&!t.IsAbstract)
    return (IGameBridgeFactory)Activator.CreateInstance(t);
   throw new InvalidDataException("Private bridge factory was not found.");
  }
 }
}
