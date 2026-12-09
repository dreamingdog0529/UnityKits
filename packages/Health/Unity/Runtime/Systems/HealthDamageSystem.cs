using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Health
{
    [BurstCompile]
    [UpdateInGroup(typeof(HealthSystemGroup))]
    [UpdateAfter(typeof(HealthLifecyclePreSystem))]
    public partial struct HealthDamageSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<HealthEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var damagedEvents = SystemAPI.GetSingletonBuffer<HealthDamagedEvent>();
            var diedEvents = SystemAPI.GetSingletonBuffer<HealthDiedEvent>();

            foreach (
                var (healthState, config, requests, modifiers, deadTag, invulnerableTag, entity) in SystemAPI
                    .Query<
                        RefRW<HealthState>,
                        RefRO<HealthConfig>,
                        DynamicBuffer<DamageRequest>,
                        DynamicBuffer<HealthModifier>,
                        EnabledRefRW<HealthDeadTag>,
                        EnabledRefRW<HealthInvulnerableTag>
                    >()
                    .WithEntityAccess()
                    .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)
            )
            {
                if (requests.Length == 0)
                {
                    continue;
                }

                ref var s = ref healthState.ValueRW;
                var cfg = config.ValueRO;
                var minDelta = HealthMath.SanitizeNonNegativeFinite(cfg.MinEffectiveDelta);

                for (var i = 0; i < requests.Length; i++)
                {
                    var req = requests[i];
                    var rawAmount = HealthMath.SanitizePositiveFinite(req.Amount);
                    if (rawAmount <= 0f)
                    {
                        continue;
                    }

                    if (s.LifeState == HealthLifeState.Dead)
                    {
                        continue;
                    }

                    var bypassInvulnerability = (req.Flags & DamageFlags.BypassInvulnerability) != 0;
                    if (!bypassInvulnerability && s.IsInvulnerable)
                    {
                        damagedEvents.Add(
                            new HealthDamagedEvent
                            {
                                Target = entity,
                                Instigator = req.Instigator,
                                RawAmount = rawAmount,
                                AppliedHealthDamage = 0f,
                                AppliedShieldDamage = 0f,
                                OverkillAmount = 0f,
                                RemainingHealth = s.Current,
                                RemainingShield = s.Shield,
                                WasBlockedByInvulnerability = true,
                                Tag = req.Tag,
                            }
                        );
                        continue;
                    }

                    var bypassModifiers = (req.Flags & DamageFlags.BypassModifiers) != 0;
                    var effectiveAmount = bypassModifiers
                        ? rawAmount
                        : HealthMath.ApplyModifiers(rawAmount, in modifiers, HealthModifierTarget.Damage);

                    effectiveAmount = math.max(0f, effectiveAmount);
                    if (effectiveAmount <= 0f || (minDelta > 0f && effectiveAmount < minDelta))
                    {
                        continue;
                    }

                    var bypassShield = (req.Flags & DamageFlags.BypassShield) != 0;
                    var appliedShieldDamage = 0f;
                    var remainingDamage = effectiveAmount;

                    if (!bypassShield && s.Shield > 0f)
                    {
                        appliedShieldDamage = math.min(s.Shield, remainingDamage);
                        s.Shield = math.max(0f, s.Shield - appliedShieldDamage);
                        remainingDamage -= appliedShieldDamage;
                    }

                    var appliedHealthDamage = 0f;
                    var overkillAmount = 0f;

                    if (remainingDamage > 0f)
                    {
                        appliedHealthDamage = math.min(s.Current, remainingDamage);
                        overkillAmount = math.max(0f, remainingDamage - s.Current);
                        s.Current = math.max(0f, s.Current - remainingDamage);
                    }

                    var diedNow = false;
                    if (s.Current <= 0f)
                    {
                        s.Current = 0f;
                        s.LifeState = HealthLifeState.Dead;
                        deadTag.ValueRW = true;
                        diedNow = true;
                    }
                    else if (math.isfinite(cfg.HitInvulnerabilityDuration) && cfg.HitInvulnerabilityDuration > 0f)
                    {
                        s.InvulnerabilityRemaining = math.max(
                            s.InvulnerabilityRemaining,
                            cfg.HitInvulnerabilityDuration
                        );
                        invulnerableTag.ValueRW = true;
                    }

                    damagedEvents.Add(
                        new HealthDamagedEvent
                        {
                            Target = entity,
                            Instigator = req.Instigator,
                            RawAmount = rawAmount,
                            AppliedHealthDamage = appliedHealthDamage,
                            AppliedShieldDamage = appliedShieldDamage,
                            OverkillAmount = overkillAmount,
                            RemainingHealth = s.Current,
                            RemainingShield = s.Shield,
                            WasBlockedByInvulnerability = false,
                            Tag = req.Tag,
                        }
                    );

                    if (diedNow)
                    {
                        diedEvents.Add(
                            new HealthDiedEvent
                            {
                                Target = entity,
                                Instigator = req.Instigator,
                                OverkillAmount = overkillAmount,
                                Tag = req.Tag,
                            }
                        );
                    }
                }

                requests.Clear();
            }
        }
    }
}
