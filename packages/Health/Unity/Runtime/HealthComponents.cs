using System;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Health
{
    public enum HealthLifeState : byte
    {
        Alive = 0,
        Dead = 1,
    }

    [Flags]
    public enum HealthFlags : byte
    {
        None = 0,
        Invulnerable = 1 << 0,
        AllowOverheal = 1 << 1,
    }

    public enum MaxHealthChangePolicy : byte
    {
        KeepCurrentClamped = 0,
        KeepRatio = 1,
        KeepDelta = 2,
        UseConfigDefault = 255,
    }

    public struct HealthState : IComponentData
    {
        public float Current;
        public float Max;
        public float Shield;
        public float MaxShield;
        public HealthLifeState LifeState;
        public HealthFlags Flags;
        public float InvulnerabilityRemaining;

        public readonly bool IsAlive => LifeState == HealthLifeState.Alive;

        public readonly bool IsDead => LifeState == HealthLifeState.Dead;

        public readonly bool HasPermanentInvulnerability => (Flags & HealthFlags.Invulnerable) != 0;

        public readonly bool IsInvulnerable => HasPermanentInvulnerability || InvulnerabilityRemaining > 0f;

        public readonly bool AllowsOverheal => (Flags & HealthFlags.AllowOverheal) != 0;

        public readonly float NormalizedHealth => Max > 0f ? math.clamp(Current / Max, 0f, 1f) : 0f;

        public readonly float NormalizedShield => MaxShield > 0f ? math.clamp(Shield / MaxShield, 0f, 1f) : 0f;
    }

    public struct HealthConfig : IComponentData
    {
        public MaxHealthChangePolicy DefaultMaxChangePolicy;
        public float HitInvulnerabilityDuration;
        public float MinEffectiveDelta;

        public static HealthConfig Default =>
            new HealthConfig
            {
                DefaultMaxChangePolicy = MaxHealthChangePolicy.KeepCurrentClamped,
                HitInvulnerabilityDuration = 0f,
                MinEffectiveDelta = 0f,
            };
    }

    public struct HealthDeadTag : IComponentData, IEnableableComponent { }

    public struct HealthInvulnerableTag : IComponentData, IEnableableComponent { }
}
