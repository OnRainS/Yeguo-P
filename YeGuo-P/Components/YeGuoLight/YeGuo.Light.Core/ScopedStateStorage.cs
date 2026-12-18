using System;
using System.Globalization;
using System.IO;

namespace YeGuo.Light.Core
{
    /// <summary>Each character ID is globally unique across accounts and servers.</summary>
    public static class ScopedStateStorage
    {
        public static string GetDirectory(string baseDirectory, long actorId)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory))
                throw new ArgumentException("Base directory required.", nameof(baseDirectory));
            if (actorId <= 0) throw new ArgumentOutOfRangeException(nameof(actorId));
            return Path.Combine(Path.GetFullPath(baseDirectory), "characters",
                actorId.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>One live connection owns an isolated state store and optional character identity.</summary>
    public sealed class ScopedGameStateSession
    {
        public GameStateStore State { get; private set; }
        public long? ActorId { get; private set; }

        public ScopedGameStateSession()
        {
            State = new GameStateStore();
        }

        public void BeginNewConnection()
        {
            ActorId = null;
            State.ResetSession();
        }

        public void BindActorId(long actorId)
        {
            if (actorId <= 0) throw new ArgumentOutOfRangeException(nameof(actorId));
            if (ActorId.HasValue && ActorId.Value != actorId)
                throw new InvalidOperationException("Another character is already bound to this connection.");
            ActorId = actorId;
        }

        public string RequireDirectory(string baseDirectory)
        {
            if (!ActorId.HasValue)
                throw new InvalidOperationException("Character ID not yet identified; storage unavailable.");
            return ScopedStateStorage.GetDirectory(baseDirectory, ActorId.Value);
        }
    }
}
