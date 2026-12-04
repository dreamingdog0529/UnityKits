using System;
using System.Collections.Generic;
using LitMotion;
using UnityEngine;
#if UNITY_6000_4_OR_NEWER
using TargetId = UnityEngine.EntityId;
#else
using TargetId = System.Int32;
#endif

namespace UnityKits.LitMotionExtensions
{
    internal static class ReplacePreviousRegistry
    {
        internal const int InitialSweepThreshold = 64;
        private const int SweepThresholdGrowthFactor = 2;
        internal const int MaxReentrancyDepth = 16;

        private readonly struct RegistryKey : IEquatable<RegistryKey>
        {
            private readonly TargetId _targetId;
            private readonly MotionProperty _property;

            public RegistryKey(TargetId targetId, MotionProperty property)
            {
                _targetId = targetId;
                _property = property;
            }

            public bool Equals(RegistryKey other)
            {
                return _targetId.Equals(other._targetId) && _property.Equals(other._property);
            }

            public override bool Equals(object? obj)
            {
                return obj is RegistryKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(_targetId, _property);
            }
        }

        private static readonly Dictionary<RegistryKey, MotionHandle> _handles = new();
        private static readonly List<RegistryKey> _sweepScratch = new();
        private static int _sweepThreshold = InitialSweepThreshold;
        private static int _activeCancelDepth;

        internal static int EntryCount => _handles.Count;

        internal static int SweepThreshold => _sweepThreshold;

        public static void Claim(UnityEngine.Object target, MotionProperty property, MotionHandle newHandle)
        {
            // UnityEngine.Object の == 演算子は破棄済みオブジェクトでも true になるため、
            // C# の null 参照とネイティブ破棄済みオブジェクトを区別するために ReferenceEquals を使う。
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (property == default)
            {
                throw new ArgumentException("MotionProperty must not be default.", nameof(property));
            }

            var key = new RegistryKey(GetTargetId(target), property);

            if (!target || !newHandle.IsActive())
            {
                CancelAndRemoveExisting(key, property);
                return;
            }

            if (_handles.TryGetValue(key, out MotionHandle existing))
            {
                if (existing.Equals(newHandle))
                {
                    return;
                }

                if (existing.IsActive())
                {
                    CancelAndRemoveExisting(key, property, newHandle);
                }
            }

            if (target && newHandle.IsActive())
            {
                _handles[key] = newHandle;
                if (_handles.Count >= _sweepThreshold)
                {
                    SweepInactiveEntries();
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            Clear();
        }

        internal static void Clear()
        {
            _handles.Clear();
            _sweepScratch.Clear();
            _sweepThreshold = InitialSweepThreshold;
        }

        private static void CancelAndRemoveExisting(RegistryKey key, MotionProperty property, MotionHandle preserveHandle = default)
        {
            int cancelCount = 0;
            while (_handles.TryGetValue(key, out MotionHandle current))
            {
                if (preserveHandle != default && current.Equals(preserveHandle))
                {
                    break;
                }

                _handles.Remove(key);
                if (!current.IsActive())
                {
                    break;
                }

                if (cancelCount >= MaxReentrancyDepth || _activeCancelDepth >= MaxReentrancyDepth)
                {
                    throw new InvalidOperationException($"Re-entrant ReplacePrevious calls for property '{property}' exceeded the limit of {MaxReentrancyDepth}.");
                }

                cancelCount++;
                _activeCancelDepth++;
                try
                {
                    current.Cancel();
                }
                finally
                {
                    _activeCancelDepth--;
                }
            }
        }

        private static TargetId GetTargetId(UnityEngine.Object target)
        {
#if UNITY_6000_4_OR_NEWER
            return target.GetEntityId();
#else
            return target.GetInstanceID();
#endif
        }

        private static void SweepInactiveEntries()
        {
            _sweepScratch.Clear();
            foreach (KeyValuePair<RegistryKey, MotionHandle> pair in _handles)
            {
                if (!pair.Value.IsActive())
                {
                    _sweepScratch.Add(pair.Key);
                }
            }

            for (int i = 0; i < _sweepScratch.Count; i++)
            {
                _handles.Remove(_sweepScratch[i]);
            }

            _sweepScratch.Clear();
            _sweepThreshold = Math.Max(InitialSweepThreshold, _handles.Count * SweepThresholdGrowthFactor);
        }
    }
}
