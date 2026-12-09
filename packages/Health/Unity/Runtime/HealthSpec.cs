using System;
using Unity.Mathematics;

namespace UnityKits.Health
{
    public readonly struct HealthSpec
    {
        public float MaxHealth { get; }
        public float InitialHealth { get; }
        public float MaxShield { get; }
        public float InitialShield { get; }
        public HealthFlags Flags { get; }
        public float InitialInvulnerabilityDuration { get; }
        public MaxHealthChangePolicy DefaultMaxChangePolicy { get; }
        public float HitInvulnerabilityDuration { get; }
        public float MinEffectiveDelta { get; }

        public HealthSpec(
            float maxHealth,
            float? initialHealth = null,
            float maxShield = 0f,
            float initialShield = 0f,
            HealthFlags flags = HealthFlags.None,
            float initialInvulnerabilityDuration = 0f,
            MaxHealthChangePolicy defaultMaxChangePolicy = MaxHealthChangePolicy.KeepCurrentClamped,
            float hitInvulnerabilityDuration = 0f,
            float minEffectiveDelta = 0f
        )
        {
            MaxHealth = maxHealth;
            InitialHealth = initialHealth ?? maxHealth;
            MaxShield = maxShield;
            InitialShield = initialShield;
            Flags = flags;
            InitialInvulnerabilityDuration = initialInvulnerabilityDuration;
            DefaultMaxChangePolicy = defaultMaxChangePolicy;
            HitInvulnerabilityDuration = hitInvulnerabilityDuration;
            MinEffectiveDelta = minEffectiveDelta;
        }

        public static HealthSpec Create(
            float maxHealth,
            float? initialHealth = null,
            float maxShield = 0f,
            float initialShield = 0f,
            HealthFlags flags = HealthFlags.None,
            float initialInvulnerabilityDuration = 0f,
            MaxHealthChangePolicy defaultMaxChangePolicy = MaxHealthChangePolicy.KeepCurrentClamped,
            float hitInvulnerabilityDuration = 0f,
            float minEffectiveDelta = 0f
        )
        {
            var resolvedInitialHealth = initialHealth ?? maxHealth;
            var spec = new HealthSpec(
                maxHealth,
                resolvedInitialHealth,
                maxShield,
                initialShield,
                flags,
                initialInvulnerabilityDuration,
                defaultMaxChangePolicy,
                hitInvulnerabilityDuration,
                minEffectiveDelta
            );
            spec.Validate();
            return spec;
        }

        public void Validate()
        {
            if (!math.isfinite(MaxHealth) || MaxHealth <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MaxHealth),
                    MaxHealth,
                    "MaxHealth must be finite and greater than 0."
                );
            }

            if (!math.isfinite(InitialHealth) || InitialHealth < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(InitialHealth),
                    InitialHealth,
                    "InitialHealth must be finite and non-negative."
                );
            }

            if (!math.isfinite(MaxShield) || MaxShield < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MaxShield),
                    MaxShield,
                    "MaxShield must be finite and non-negative."
                );
            }

            if (!math.isfinite(InitialShield) || InitialShield < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(InitialShield),
                    InitialShield,
                    "InitialShield must be finite and non-negative."
                );
            }

            if (!math.isfinite(InitialInvulnerabilityDuration) || InitialInvulnerabilityDuration < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(InitialInvulnerabilityDuration),
                    InitialInvulnerabilityDuration,
                    "InitialInvulnerabilityDuration must be finite and non-negative."
                );
            }

            if (!math.isfinite(HitInvulnerabilityDuration) || HitInvulnerabilityDuration < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(HitInvulnerabilityDuration),
                    HitInvulnerabilityDuration,
                    "HitInvulnerabilityDuration must be finite and non-negative."
                );
            }

            if (!math.isfinite(MinEffectiveDelta) || MinEffectiveDelta < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MinEffectiveDelta),
                    MinEffectiveDelta,
                    "MinEffectiveDelta must be finite and non-negative."
                );
            }
        }

        public HealthState ToInitialState()
        {
            var max = math.isfinite(MaxHealth) && MaxHealth > 0f ? MaxHealth : 1f;
            var allowOverheal = (Flags & HealthFlags.AllowOverheal) != 0;
            var rawCurrent = math.isfinite(InitialHealth) ? math.max(0f, InitialHealth) : max;
            var current = allowOverheal ? rawCurrent : math.min(rawCurrent, max);
            var maxShield = math.isfinite(MaxShield) ? math.max(0f, MaxShield) : 0f;
            var shield = math.isfinite(InitialShield) ? math.clamp(InitialShield, 0f, maxShield) : 0f;
            var invuln = math.isfinite(InitialInvulnerabilityDuration)
                ? math.max(0f, InitialInvulnerabilityDuration)
                : 0f;

            return new HealthState
            {
                Current = current,
                Max = max,
                Shield = shield,
                MaxShield = maxShield,
                LifeState = current <= 0f ? HealthLifeState.Dead : HealthLifeState.Alive,
                Flags = Flags,
                InvulnerabilityRemaining = invuln,
            };
        }

        public HealthConfig ToConfig()
        {
            return new HealthConfig
            {
                DefaultMaxChangePolicy = DefaultMaxChangePolicy,
                HitInvulnerabilityDuration = math.isfinite(HitInvulnerabilityDuration)
                    ? math.max(0f, HitInvulnerabilityDuration)
                    : 0f,
                MinEffectiveDelta = math.isfinite(MinEffectiveDelta) ? math.max(0f, MinEffectiveDelta) : 0f,
            };
        }
    }
}
