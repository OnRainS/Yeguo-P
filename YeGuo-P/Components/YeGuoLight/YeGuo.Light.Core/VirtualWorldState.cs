using System;
using System.Collections.Generic;

namespace YeGuo.Light.Core
{
    // Only virtual display state. Never treat this as authoritative server inventory or equipment.
    public sealed class VirtualWorldState
    {
        private readonly Dictionary<string, VirtualAppearance> _appearances =
            new Dictionary<string, VirtualAppearance>(StringComparer.Ordinal);

        public void SetAppearance(VirtualAppearance appearance)
        {
            if (appearance == null) throw new ArgumentNullException(nameof(appearance));
            _appearances[appearance.PlayerKey] = appearance;
        }

        public bool TryGetAppearance(string playerKey, out VirtualAppearance appearance)
        {
            return _appearances.TryGetValue(playerKey, out appearance);
        }

        public void Clear() { _appearances.Clear(); }
    }
}
