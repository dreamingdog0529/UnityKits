using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Health
{
    public static class HealthMath
    {
        internal const float MinAliveHealthFloor = 1e-6f;
        private const int SmallStackIndexCapacity = 14;
        private const int LargeStackIndexCapacity = 126;

        public static float SanitizePositiveFinite(float value)
        {
            return math.isfinite(value) && value > 0f ? value : 0f;
        }

        public static float SanitizeNonNegativeFinite(float value)
        {
            return math.isfinite(value) && value >= 0f ? value : 0f;
        }

        public static float ApplyModifiers(
            float rawAmount,
            in DynamicBuffer<HealthModifier> modifiers,
            HealthModifierTarget target
        )
        {
            var amount = SanitizePositiveFinite(rawAmount);
            if (amount <= 0f || modifiers.Length == 0)
            {
                return amount;
            }

            var matchingCount = 0;
            var singleMatchIndex = -1;
            for (var i = 0; i < modifiers.Length; i++)
            {
                if (modifiers[i].Target == target)
                {
                    matchingCount++;
                    singleMatchIndex = i;
                }
            }

            if (matchingCount == 0)
            {
                return amount;
            }

            if (matchingCount == 1)
            {
                amount = ApplySingleModifier(amount, modifiers[singleMatchIndex]);
                return math.isfinite(amount) ? math.max(0f, amount) : 0f;
            }

            if (matchingCount <= SmallStackIndexCapacity)
            {
                var indices = new FixedList64Bytes<int>();
                for (var i = 0; i < modifiers.Length; i++)
                {
                    if (modifiers[i].Target != target)
                    {
                        continue;
                    }

                    InsertSortedStable(ref indices, modifiers, i);
                }

                for (var i = 0; i < indices.Length; i++)
                {
                    amount = ApplySingleModifier(amount, modifiers[indices[i]]);
                }
            }
            else if (matchingCount <= LargeStackIndexCapacity)
            {
                var indices = new FixedList512Bytes<int>();
                for (var i = 0; i < modifiers.Length; i++)
                {
                    if (modifiers[i].Target != target)
                    {
                        continue;
                    }

                    InsertSortedStable(ref indices, modifiers, i);
                }

                for (var i = 0; i < indices.Length; i++)
                {
                    amount = ApplySingleModifier(amount, modifiers[indices[i]]);
                }
            }
            else
            {
                var indices = new NativeList<int>(matchingCount, Allocator.Temp);
                try
                {
                    for (var i = 0; i < modifiers.Length; i++)
                    {
                        if (modifiers[i].Target != target)
                        {
                            continue;
                        }

                        InsertSortedStable(ref indices, modifiers, i);
                    }

                    for (var i = 0; i < indices.Length; i++)
                    {
                        amount = ApplySingleModifier(amount, modifiers[indices[i]]);
                    }
                }
                finally
                {
                    indices.Dispose();
                }
            }

            return math.isfinite(amount) ? math.max(0f, amount) : 0f;
        }

        public static float ComputeNewCurrentOnMaxChange(
            float previousCurrent,
            float previousMax,
            float newMax,
            HealthLifeState lifeState,
            bool allowOverheal,
            MaxHealthChangePolicy policy
        )
        {
            if (lifeState == HealthLifeState.Dead)
            {
                return 0f;
            }

            var safePreviousCurrent = SanitizeNonNegativeFinite(previousCurrent);
            float candidate;

            switch (policy)
            {
                case MaxHealthChangePolicy.KeepRatio:
                    if (previousMax > 0f && math.isfinite(previousMax))
                    {
                        candidate = safePreviousCurrent * (newMax / previousMax);
                    }
                    else
                    {
                        candidate = safePreviousCurrent;
                    }

                    if (!math.isfinite(candidate))
                    {
                        candidate = newMax;
                    }

                    if (safePreviousCurrent > 0f && candidate <= 0f)
                    {
                        candidate = math.min(newMax, MinAliveHealthFloor);
                    }
                    break;

                case MaxHealthChangePolicy.KeepDelta:
                    candidate = safePreviousCurrent + (newMax - previousMax);
                    if (!math.isfinite(candidate))
                    {
                        candidate = 0f;
                    }

                    if (safePreviousCurrent > 0f && candidate <= 0f)
                    {
                        candidate = math.min(newMax, MinAliveHealthFloor);
                    }
                    break;

                case MaxHealthChangePolicy.KeepCurrentClamped:
                default:
                    candidate = safePreviousCurrent;
                    break;
            }

            candidate = math.max(0f, candidate);
            return allowOverheal ? candidate : math.min(candidate, newMax);
        }

        private static void InsertSortedStable(
            ref FixedList64Bytes<int> indices,
            in DynamicBuffer<HealthModifier> modifiers,
            int bufferIndex
        )
        {
            var order = modifiers[bufferIndex].Order;
            indices.Add(bufferIndex);
            var pos = indices.Length - 1;
            while (pos > 0 && order < modifiers[indices[pos - 1]].Order)
            {
                indices[pos] = indices[pos - 1];
                pos--;
            }

            indices[pos] = bufferIndex;
        }

        private static void InsertSortedStable(
            ref FixedList512Bytes<int> indices,
            in DynamicBuffer<HealthModifier> modifiers,
            int bufferIndex
        )
        {
            var order = modifiers[bufferIndex].Order;
            indices.Add(bufferIndex);
            var pos = indices.Length - 1;
            while (pos > 0 && order < modifiers[indices[pos - 1]].Order)
            {
                indices[pos] = indices[pos - 1];
                pos--;
            }

            indices[pos] = bufferIndex;
        }

        private static void InsertSortedStable(
            ref NativeList<int> indices,
            in DynamicBuffer<HealthModifier> modifiers,
            int bufferIndex
        )
        {
            var order = modifiers[bufferIndex].Order;
            indices.Add(bufferIndex);
            var pos = indices.Length - 1;
            while (pos > 0 && order < modifiers[indices[pos - 1]].Order)
            {
                indices[pos] = indices[pos - 1];
                pos--;
            }

            indices[pos] = bufferIndex;
        }

        private static float ApplySingleModifier(float current, in HealthModifier modifier)
        {
            if (!math.isfinite(modifier.Value))
            {
                return current;
            }

            float next;
            switch (modifier.Operation)
            {
                case HealthModifierOp.FlatAdd:
                    next = current + modifier.Value;
                    break;
                case HealthModifierOp.Multiply:
                    next = current * modifier.Value;
                    break;
                case HealthModifierOp.ClampMin:
                    next = math.max(current, modifier.Value);
                    break;
                case HealthModifierOp.ClampMax:
                    next = math.min(current, modifier.Value);
                    break;
                default:
                    next = current;
                    break;
            }

            return math.isfinite(next) ? next : current;
        }
    }
}
