using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace YeGuo.Light.Core
{
    // Real protocol observations and client-only presentation overrides MUST remain separate.
    public enum GameStateSource { Server, ClientIntent, LocalPresentation }

    public sealed class GameStateObservation
    {
        public string Domain { get; private set; }
        public string Key { get; private set; }
        public string Value { get; private set; }
        public GameStateSource Source { get; private set; }
        public long Revision { get; private set; }
        public GameStateObservation(string domain, string key, string value, GameStateSource source, long revision)
        {
            Domain = domain; Key = key; Value = value; Source = source; Revision = revision;
        }
    }

    public enum GameStateChangeKind { Updated, Removed, DomainCleared, LocalCleared, SessionReset }

    public sealed class GameStateChange
    {
        public GameStateChangeKind Kind { get; private set; }
        public GameStateObservation Observation { get; private set; }
        public long Revision { get; private set; }
        public string Domain { get; private set; }
        public GameStateChange(GameStateChangeKind kind, GameStateObservation observation,
            string domain, long revision)
        {
            Kind = kind; Observation = observation; Domain = domain; Revision = revision;
        }
    }

    /// <summary>
    /// Thread-safe, typed-by-domain observation ledger. This is infrastructure, NOT a
    /// declaration that arbitrary game commands have been decoded correctly.
    /// </summary>
    public sealed class GameStateStore
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, GameStateObservation> _real =
            new Dictionary<string, GameStateObservation>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameStateObservation> _local =
            new Dictionary<string, GameStateObservation>(StringComparer.Ordinal);
        private long _revision;
        // Events are delivered after releasing the store lock. Consumers should marshal UI work.
        public event Action<GameStateChange> Changed;
        private void Notify(GameStateChange change)
        {
            var handler = Changed;
            if (handler != null) handler(change);
        }
        public long Revision { get { lock (_sync) return _revision; } }

        private static string Identifier(string domain, string key)
        {
            if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Domain and key are required.");
            return domain + "\u001f" + key;
        }

        public GameStateObservation Observe(string domain, string key, string value, GameStateSource source)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var id = Identifier(domain, key);
            GameStateObservation observed;
            lock (_sync)
            {
                var map = source == GameStateSource.LocalPresentation ? _local : _real;
                GameStateObservation previous;
                if (map.TryGetValue(id, out previous) && previous.Value == value && previous.Source == source)
                    return previous;
                observed = new GameStateObservation(domain, key, value, source, ++_revision);
                map[id] = observed;
            }
            Notify(new GameStateChange(GameStateChangeKind.Updated, observed, domain, observed.Revision));
            return observed;
        }

        public bool TryGet(string domain, string key, GameStateSource layer, out GameStateObservation observation)
        {
            var id = Identifier(domain, key);
            lock (_sync)
                return (layer == GameStateSource.LocalPresentation ? _local : _real).TryGetValue(id, out observation);
        }

        public IReadOnlyList<GameStateObservation> Snapshot(GameStateSource layer)
        {
            lock (_sync)
                return new ReadOnlyCollection<GameStateObservation>(
                    new List<GameStateObservation>((layer == GameStateSource.LocalPresentation ? _local : _real).Values));
        }

        public void Remove(string domain, string key, GameStateSource layer)
        {
            var id = Identifier(domain, key);
            GameStateObservation removed;
            long revision;
            lock (_sync)
            {
                var map = layer == GameStateSource.LocalPresentation ? _local : _real;
                if (!map.TryGetValue(id, out removed)) return;
                map.Remove(id);
                revision = ++_revision;
            }
            Notify(new GameStateChange(GameStateChangeKind.Removed, removed, domain, revision));
        }

        public void ClearDomain(string domain)
        {
            if (string.IsNullOrWhiteSpace(domain)) throw new ArgumentException("Domain required.", nameof(domain));
            long revision;
            lock (_sync)
            {
                foreach (var map in new[] { _real, _local })
                {
                    var keys = new List<string>();
                    foreach (var pair in map)
                        if (pair.Value.Domain == domain) keys.Add(pair.Key);
                    foreach (var key in keys) map.Remove(key);
                }
                revision = ++_revision;
            }
            Notify(new GameStateChange(GameStateChangeKind.DomainCleared, null, domain, revision));
        }

        public void ClearLocal()
        {
            long revision;
            lock (_sync) { _local.Clear(); revision = ++_revision; }
            Notify(new GameStateChange(GameStateChangeKind.LocalCleared, null, null, revision));
        }

        public void ResetSession()
        {
            long revision;
            lock (_sync) { _real.Clear(); _local.Clear(); revision = ++_revision; }
            Notify(new GameStateChange(GameStateChangeKind.SessionReset, null, null, revision));
        }
    }
}
