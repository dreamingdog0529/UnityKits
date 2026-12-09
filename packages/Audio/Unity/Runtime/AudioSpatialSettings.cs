using System;

namespace UnityKits.Audio
{
    public readonly struct AudioSpatialSettings : IEquatable<AudioSpatialSettings>
    {
        public const float MinSpatialBlend = 0f;
        public const float MaxSpatialBlend = 1f;
        public const float DefaultSpatialBlend2D = 0f;
        public const float DefaultSpatialBlend3D = 1f;
        public const float DefaultMinDistance = 1f;
        public const float DefaultMaxDistance = 500f;
        public const float DefaultDopplerLevel = 0f;
        public const float MinDopplerLevel = 0f;
        public const float MaxDopplerLevel = 5f;
        public const float DefaultSpread = 0f;
        public const float MinSpread = 0f;
        public const float MaxSpread = 360f;

        public static AudioSpatialSettings TwoDimensional { get; } =
            new(
                spatialBlend: DefaultSpatialBlend2D,
                minDistance: DefaultMinDistance,
                maxDistance: DefaultMaxDistance,
                dopplerLevel: DefaultDopplerLevel,
                spread: DefaultSpread,
                rolloffMode: AudioRolloffMode.Logarithmic
            );

        public static AudioSpatialSettings ThreeDimensional { get; } =
            new(
                spatialBlend: DefaultSpatialBlend3D,
                minDistance: DefaultMinDistance,
                maxDistance: DefaultMaxDistance,
                dopplerLevel: DefaultDopplerLevel,
                spread: DefaultSpread,
                rolloffMode: AudioRolloffMode.Logarithmic
            );

        public AudioSpatialSettings()
        {
            SpatialBlend = DefaultSpatialBlend2D;
            MinDistance = DefaultMinDistance;
            MaxDistance = DefaultMaxDistance;
            DopplerLevel = DefaultDopplerLevel;
            Spread = DefaultSpread;
            RolloffMode = AudioRolloffMode.Logarithmic;
        }

        public AudioSpatialSettings(
            float spatialBlend = DefaultSpatialBlend3D,
            float minDistance = DefaultMinDistance,
            float maxDistance = DefaultMaxDistance,
            float dopplerLevel = DefaultDopplerLevel,
            float spread = DefaultSpread,
            AudioRolloffMode rolloffMode = AudioRolloffMode.Logarithmic
        )
        {
            if (float.IsNaN(spatialBlend) || spatialBlend < MinSpatialBlend || spatialBlend > MaxSpatialBlend)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(spatialBlend),
                    spatialBlend,
                    "SpatialBlend must be within [0, 1]."
                );
            }

            if (float.IsNaN(minDistance) || float.IsInfinity(minDistance) || minDistance < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(minDistance),
                    minDistance,
                    "MinDistance must be a finite non-negative number."
                );
            }

            if (float.IsNaN(maxDistance) || float.IsInfinity(maxDistance) || maxDistance < minDistance)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDistance),
                    maxDistance,
                    "MaxDistance must be a finite number greater than or equal to MinDistance."
                );
            }

            if (float.IsNaN(dopplerLevel) || dopplerLevel < MinDopplerLevel || dopplerLevel > MaxDopplerLevel)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(dopplerLevel),
                    dopplerLevel,
                    "DopplerLevel must be within [0, 5]."
                );
            }

            if (float.IsNaN(spread) || spread < MinSpread || spread > MaxSpread)
            {
                throw new ArgumentOutOfRangeException(nameof(spread), spread, "Spread must be within [0, 360].");
            }

            if (rolloffMode != AudioRolloffMode.Logarithmic && rolloffMode != AudioRolloffMode.Linear)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rolloffMode),
                    rolloffMode,
                    "RolloffMode must be a defined AudioRolloffMode value."
                );
            }

            SpatialBlend = spatialBlend == 0f ? 0f : spatialBlend;
            MinDistance = minDistance == 0f ? 0f : minDistance;
            MaxDistance = maxDistance == 0f ? 0f : maxDistance;
            DopplerLevel = dopplerLevel == 0f ? 0f : dopplerLevel;
            Spread = spread == 0f ? 0f : spread;
            RolloffMode = rolloffMode;
        }

        public float SpatialBlend { get; }

        public float MinDistance { get; }

        public float MaxDistance { get; }

        public float DopplerLevel { get; }

        public float Spread { get; }

        public AudioRolloffMode RolloffMode { get; }

        public bool IsThreeDimensional => SpatialBlend > MinSpatialBlend;

        public AudioSpatialSettings WithSpatialBlend(float spatialBlend) =>
            new(spatialBlend, MinDistance, MaxDistance, DopplerLevel, Spread, RolloffMode);

        public AudioSpatialSettings WithDistance(float minDistance, float maxDistance) =>
            new(SpatialBlend, minDistance, maxDistance, DopplerLevel, Spread, RolloffMode);

        public AudioSpatialSettings WithDopplerLevel(float dopplerLevel) =>
            new(SpatialBlend, MinDistance, MaxDistance, dopplerLevel, Spread, RolloffMode);

        public AudioSpatialSettings WithSpread(float spread) =>
            new(SpatialBlend, MinDistance, MaxDistance, DopplerLevel, spread, RolloffMode);

        public AudioSpatialSettings WithRolloffMode(AudioRolloffMode rolloffMode) =>
            new(SpatialBlend, MinDistance, MaxDistance, DopplerLevel, Spread, rolloffMode);

        public bool Equals(AudioSpatialSettings other) =>
            SpatialBlend.Equals(other.SpatialBlend)
            && MinDistance.Equals(other.MinDistance)
            && MaxDistance.Equals(other.MaxDistance)
            && DopplerLevel.Equals(other.DopplerLevel)
            && Spread.Equals(other.Spread)
            && RolloffMode == other.RolloffMode;

        public override bool Equals(object? obj) => obj is AudioSpatialSettings other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(SpatialBlend, MinDistance, MaxDistance, DopplerLevel, Spread, RolloffMode);

        public static bool operator ==(AudioSpatialSettings left, AudioSpatialSettings right) => left.Equals(right);

        public static bool operator !=(AudioSpatialSettings left, AudioSpatialSettings right) => !left.Equals(right);
    }
}
