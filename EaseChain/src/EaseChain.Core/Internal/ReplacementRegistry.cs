using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityKits.EaseChain.Internal;

namespace UnityKits.EaseChain.Internal
{
    internal static class ReplacementRegistry
    {
        private struct ReplacementKey : System.IEquatable<ReplacementKey>
        {
            public object? Target;
            public int Property;

            public bool Equals(ReplacementKey other)
            {
                return ReferenceEquals(Target, other.Target) && Property == other.Property;
            }

            public override bool Equals(object obj)
            {
                return obj is ReplacementKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return (RuntimeHelpers.GetHashCode(Target) * 397) ^ Property;
            }
        }

        private static readonly Dictionary<ReplacementKey, TweenHandle> _claims = new Dictionary<ReplacementKey, TweenHandle>();

        public static void Claim(TweenHandle handle, object? target, int property)
        {
            var key = new ReplacementKey { Target = target, Property = property };
            while (true)
            {
                if (_claims.TryGetValue(key, out TweenHandle holder) && holder != handle && holder.IsAlive)
                {
                    bool finishing = holder.Ops.HasPendingFinish(holder);
                    if (!finishing)
                    {
                        holder.Cancel();
                        continue;
                    }
                }
                _claims[key] = handle;
                return;
            }
        }

        public static void Release(TweenHandle handle, object? target, int property)
        {
            var key = new ReplacementKey { Target = target, Property = property };
            if (_claims.TryGetValue(key, out TweenHandle holder) && holder == handle)
            {
                _claims.Remove(key);
            }
        }
    }
}
