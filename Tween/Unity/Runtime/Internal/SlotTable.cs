using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween.Internal
{
    internal readonly struct TargetKey : IEquatable<TargetKey>
    {
        private readonly object? _managedTarget;
#if UNITY_5_3_OR_NEWER
        private readonly EntityId _entityId;
        private readonly bool _isUnityObject;
#endif

        public bool IsValid
        {
            get
            {
#if UNITY_5_3_OR_NEWER
                if (_isUnityObject)
                {
                    return _entityId != EntityId.None;
                }
#endif
                return _managedTarget is not null;
            }
        }

        private TargetKey(object managedTarget)
        {
            _managedTarget = managedTarget;
#if UNITY_5_3_OR_NEWER
            _entityId = EntityId.None;
            _isUnityObject = false;
#endif
        }

#if UNITY_5_3_OR_NEWER
        private TargetKey(EntityId entityId)
        {
            _managedTarget = null;
            _entityId = entityId;
            _isUnityObject = true;
        }
#endif

        public static TargetKey FromObject(object? target)
        {
            if (target is null)
            {
                return default;
            }

#if UNITY_5_3_OR_NEWER
            if (target is UnityEngine.Object unityObj)
            {
                return new TargetKey(unityObj.GetEntityId());
            }
#endif
            return new TargetKey(target);
        }

#if UNITY_5_3_OR_NEWER
        public static TargetKey FromUnityObject(UnityEngine.Object? target)
        {
            if (target == null)
            {
                return default;
            }

            return new TargetKey(target.GetEntityId());
        }
#endif

        public bool Equals(TargetKey other)
        {
#if UNITY_5_3_OR_NEWER
            if (_isUnityObject != other._isUnityObject)
            {
                return false;
            }

            if (_isUnityObject)
            {
                return _entityId == other._entityId;
            }
#endif
            return ReferenceEquals(_managedTarget, other._managedTarget);
        }

        public override bool Equals(object? obj) => obj is TargetKey other && Equals(other);

        public override int GetHashCode()
        {
#if UNITY_5_3_OR_NEWER
            if (_isUnityObject)
            {
                return _entityId.GetHashCode();
            }
#endif
            return _managedTarget is not null ? RuntimeHelpers.GetHashCode(_managedTarget) : 0;
        }

        public static bool operator ==(TargetKey left, TargetKey right) => left.Equals(right);

        public static bool operator !=(TargetKey left, TargetKey right) => !left.Equals(right);
    }

    internal readonly struct SlotKey : IEquatable<SlotKey>
    {
        public readonly TargetKey Target;
        public readonly TweenProperty Property;
        public readonly int AuxInt;

        public SlotKey(TargetKey target, TweenProperty property, int auxInt = 0)
        {
            Target = target;
            Property = property;
            AuxInt = auxInt;
        }

        public bool Equals(SlotKey other) =>
            Target.Equals(other.Target) && Property.Equals(other.Property) && AuxInt == other.AuxInt;

        public override bool Equals(object? obj) => obj is SlotKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (Target.GetHashCode() * 397) ^ Property.GetHashCode();
                return (hash * 397) ^ AuxInt;
            }
        }
    }

    internal sealed class SlotTable
    {
        private readonly Dictionary<SlotKey, TweenHandle> _slots = new Dictionary<SlotKey, TweenHandle>(64);

        public bool TryGet(TargetKey target, TweenProperty property, int auxInt, out TweenHandle handle)
        {
            if (!target.IsValid || !property.IsValid)
            {
                handle = default;
                return false;
            }

            return _slots.TryGetValue(new SlotKey(target, property, auxInt), out handle);
        }

        public void Set(TargetKey target, TweenProperty property, int auxInt, TweenHandle handle)
        {
            if (!target.IsValid || !property.IsValid)
            {
                return;
            }

            _slots[new SlotKey(target, property, auxInt)] = handle;
        }

        public void RemoveIfMatches(TargetKey target, TweenProperty property, int auxInt, TweenHandle handle)
        {
            if (!target.IsValid || !property.IsValid)
            {
                return;
            }

            var key = new SlotKey(target, property, auxInt);
            if (_slots.TryGetValue(key, out var existing) && existing == handle)
            {
                _slots.Remove(key);
            }
        }

        public void Clear()
        {
            _slots.Clear();
        }
    }
}
