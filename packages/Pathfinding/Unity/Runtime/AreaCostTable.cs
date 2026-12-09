using System;
using System.Runtime.CompilerServices;

namespace UnityKits.Pathfinding
{
    public struct AreaCostTable : IEquatable<AreaCostTable>
    {
        public const int AreaCount = 32;
        public const ushort DefaultMultiplierHundredths = 100;
        public const float MinMultiplier = 0.05f;
        public const float MaxMultiplier = 655.35f;

        private ulong _b0;
        private ulong _b1;
        private ulong _b2;
        private ulong _b3;
        private ulong _b4;
        private ulong _b5;
        private ulong _b6;
        private ulong _b7;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly float GetMultiplier(byte areaId)
        {
            if (areaId >= AreaCount)
            {
                return 1.0f;
            }

            var raw = GetRaw(areaId);
            return raw == 0 ? 1.0f : raw * 0.01f;
        }

        public void SetMultiplier(byte areaId, float multiplier)
        {
            if (areaId >= AreaCount)
            {
                return;
            }

            var sanitized =
                float.IsFinite(multiplier) && multiplier > 0f
                    ? Math.Clamp(multiplier, MinMultiplier, MaxMultiplier)
                    : 1.0f;
            var encoded = (ushort)Math.Clamp((int)MathF.Round(sanitized * 100f), 5, ushort.MaxValue);
            SetRaw(areaId, encoded == DefaultMultiplierHundredths ? (ushort)0 : encoded);
        }

        public readonly AreaCostTable WithMultiplier(byte areaId, float multiplier)
        {
            var copy = this;
            copy.SetMultiplier(areaId, multiplier);
            return copy;
        }

        public readonly float ComputeMinAllowedMultiplier(uint areaMask)
        {
            var minVal = 1.0f;
            for (byte i = 0; i < AreaCount; i++)
            {
                if ((areaMask & (1u << i)) == 0u)
                {
                    continue;
                }

                var m = GetMultiplier(i);
                if (m < minVal)
                {
                    minVal = m;
                }
            }

            return MathF.Max(MinMultiplier, minVal);
        }

        public readonly float GetMaxMultiplierInMask(uint areaMask)
        {
            var maxVal = 1.0f;
            for (byte i = 0; i < AreaCount; i++)
            {
                if ((areaMask & (1u << i)) == 0u)
                {
                    continue;
                }

                var m = GetMultiplier(i);
                if (m > maxVal)
                {
                    maxVal = m;
                }
            }

            return maxVal;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly ushort GetRaw(byte areaId)
        {
            var lane = areaId >> 2;
            var shift = (areaId & 3) << 4;
            var word = lane switch
            {
                0 => _b0,
                1 => _b1,
                2 => _b2,
                3 => _b3,
                4 => _b4,
                5 => _b5,
                6 => _b6,
                _ => _b7,
            };
            return (ushort)((word >> shift) & 0xFFFFul);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetRaw(byte areaId, ushort value)
        {
            var lane = areaId >> 2;
            var shift = (areaId & 3) << 4;
            var clearMask = ~(0xFFFFul << shift);
            var bits = (ulong)value << shift;

            switch (lane)
            {
                case 0:
                    _b0 = (_b0 & clearMask) | bits;
                    break;
                case 1:
                    _b1 = (_b1 & clearMask) | bits;
                    break;
                case 2:
                    _b2 = (_b2 & clearMask) | bits;
                    break;
                case 3:
                    _b3 = (_b3 & clearMask) | bits;
                    break;
                case 4:
                    _b4 = (_b4 & clearMask) | bits;
                    break;
                case 5:
                    _b5 = (_b5 & clearMask) | bits;
                    break;
                case 6:
                    _b6 = (_b6 & clearMask) | bits;
                    break;
                default:
                    _b7 = (_b7 & clearMask) | bits;
                    break;
            }
        }

        public readonly bool Equals(AreaCostTable other) =>
            _b0 == other._b0
            && _b1 == other._b1
            && _b2 == other._b2
            && _b3 == other._b3
            && _b4 == other._b4
            && _b5 == other._b5
            && _b6 == other._b6
            && _b7 == other._b7;

        public override readonly bool Equals(object? obj) => obj is AreaCostTable other && Equals(other);

        public override readonly int GetHashCode() => HashCode.Combine(_b0, _b1, _b2, _b3, _b4, _b5, _b6, _b7);

        public static bool operator ==(AreaCostTable left, AreaCostTable right) => left.Equals(right);

        public static bool operator !=(AreaCostTable left, AreaCostTable right) => !left.Equals(right);
    }
}
