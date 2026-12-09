using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Health
{
    [DisallowMultipleComponent]
    public sealed class HealthAuthoring : MonoBehaviour
    {
        public float MaxHealth = 100f;
        public bool UseCustomInitialHealth;
        public float InitialHealth = 100f;
        public float MaxShield;
        public float InitialShield;
        public bool StartInvulnerable;
        public bool AllowOverheal;
        public float InitialInvulnerabilityDuration;
        public MaxHealthChangePolicy DefaultMaxChangePolicy = MaxHealthChangePolicy.KeepCurrentClamped;
        public float HitInvulnerabilityDuration;
        public float MinEffectiveDelta;

        public HealthSpec ToSpec()
        {
            var flags = HealthFlags.None;
            if (StartInvulnerable)
            {
                flags |= HealthFlags.Invulnerable;
            }

            if (AllowOverheal)
            {
                flags |= HealthFlags.AllowOverheal;
            }

            var safeMax = math.isfinite(MaxHealth) && MaxHealth > 0f ? MaxHealth : 1f;
            var rawInitial = UseCustomInitialHealth ? InitialHealth : safeMax;
            var safeInitial = math.isfinite(rawInitial) ? math.max(0f, rawInitial) : safeMax;
            var safeMaxShield = math.isfinite(MaxShield) ? math.max(0f, MaxShield) : 0f;
            var safeInitialShield = math.isfinite(InitialShield) ? math.clamp(InitialShield, 0f, safeMaxShield) : 0f;
            var safeInitInvuln = math.isfinite(InitialInvulnerabilityDuration)
                ? math.max(0f, InitialInvulnerabilityDuration)
                : 0f;
            var safeHitInvuln = math.isfinite(HitInvulnerabilityDuration)
                ? math.max(0f, HitInvulnerabilityDuration)
                : 0f;
            var safeMinDelta = math.isfinite(MinEffectiveDelta) ? math.max(0f, MinEffectiveDelta) : 0f;

            return new HealthSpec(
                maxHealth: safeMax,
                initialHealth: safeInitial,
                maxShield: safeMaxShield,
                initialShield: safeInitialShield,
                flags: flags,
                initialInvulnerabilityDuration: safeInitInvuln,
                defaultMaxChangePolicy: DefaultMaxChangePolicy,
                hitInvulnerabilityDuration: safeHitInvuln,
                minEffectiveDelta: safeMinDelta
            );
        }
    }

    public sealed class HealthBaker : Baker<HealthAuthoring>
    {
        public override void Bake(HealthAuthoring authoring)
        {
            var entity = GetEntity(TransformUsageFlags.None);
            var spec = authoring.ToSpec();
            var state = spec.ToInitialState();
            var config = spec.ToConfig();

            AddComponent(entity, state);
            AddComponent(entity, config);
            AddComponent<HealthDeadTag>(entity);
            SetComponentEnabled<HealthDeadTag>(entity, state.IsDead);
            AddComponent<HealthInvulnerableTag>(entity);
            SetComponentEnabled<HealthInvulnerableTag>(entity, state.IsInvulnerable);
            AddBuffer<DamageRequest>(entity);
            AddBuffer<HealRequest>(entity);
            AddBuffer<HealthLifecycleRequest>(entity);
            AddBuffer<HealthModifier>(entity);
        }
    }
}
