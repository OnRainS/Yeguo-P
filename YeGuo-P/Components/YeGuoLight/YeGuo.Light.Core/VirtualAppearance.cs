using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace YeGuo.Light.Core
{
    // Purely local appearance intent. Slot names and codes are resolved from original game config later.
    public sealed class VirtualAppearance
    {
        public string PlayerKey { get; private set; }
        public IReadOnlyDictionary<string, string> Slots { get; private set; }

        public VirtualAppearance(string playerKey, IDictionary<string, string> slots)
        {
            if (string.IsNullOrWhiteSpace(playerKey)) throw new ArgumentException("Player key is required.", nameof(playerKey));
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in slots)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
                    throw new ArgumentException("Slot names and resource codes must be nonempty.", nameof(slots));
                copy.Add(pair.Key, pair.Value);
            }
            PlayerKey = playerKey;
            Slots = new ReadOnlyDictionary<string, string>(copy);
        }
    }
}
