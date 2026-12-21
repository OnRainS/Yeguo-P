using System;
using System.Threading.Tasks;
namespace YeGuo.Light.Protocol.Abstractions {
 public interface IGameBridge : IDisposable {
  event Action<string> StatusChanged; event Action<string> Error; event Action SessionReset; event Action<string> Disconnected; event Action<long> ActorChanged;
  bool IsRunning {get;} bool CanApplyLocalOutfit {get;} long? ActorId {get;}
  Task StartAsync(); void Stop(); int RegisterGameEndpoint(string host,int port);
  Task ApplyLocalOutfitAsync(long actorId,int[] slots,string source);
  bool TryGetOriginalOutfit(long actorId,out int[] slots); bool TryGetEffectiveOutfit(long actorId,out int[] slots);
 }
 public interface IRoomBlueprintSource { string GetRoomBlueprint(out int roomType,out int count,out string status); }
 public interface IGameBridgeFactory { IGameBridge Create(); object CreateRequestHandler(IGameBridge bridge,Action<string> diagnostic,Func<object> presentationHandlerFactory); }
}
