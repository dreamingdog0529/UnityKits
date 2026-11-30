using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EaseChain.Internal;

namespace EaseChain.Internal
{
    internal static class ConflictRegistry
    {
        private struct ConflictKey : System.IEquatable<ConflictKey>
        {
            public object Target;
            public int Property;

            public bool Equals(ConflictKey other)
            {
                return ReferenceEquals(Target, other.Target) && Property == other.Property;
            }

            public override bool Equals(object obj)
            {
                return obj is ConflictKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return (RuntimeHelpers.GetHashCode(Target) * 397) ^ Property;
            }
        }

        private static readonly Dictionary<ConflictKey, TweenHandle> _claims =
            new Dictionary<ConflictKey, TweenHandle>();

        public static void Claim(TweenHandle handle, object target, int property)
        {
            var key = new ConflictKey { Target = target, Property = property };
            while (true)
            {
                if (
                    _claims.TryGetValue(key, out TweenHandle holder)
                    && holder != handle
                    && holder.IsAlive
                )
                {
                    IPoolOps ops = PoolRegistry.GetOps(holder.PoolId);
                    bool finishing =
                        ops != null && ops.HasPendingFinish(holder.SlotId, holder.Generation);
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

        public static void Release(TweenHandle handle, object target, int property)
        {
            var key = new ConflictKey { Target = target, Property = property };
            if (_claims.TryGetValue(key, out TweenHandle holder) && holder == handle)
            {
                _claims.Remove(key);
            }
        }
    }
}
