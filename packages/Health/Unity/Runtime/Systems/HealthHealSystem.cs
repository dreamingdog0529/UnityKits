using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Health
{
    [BurstCompile]
    [UpdateInGroup(typeof(HealthSystemGroup))]
    [UpdateAfter(typeof(HealthDamageSystem))]
    public partial struct HealthHealSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<HealthEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var healedEvents = SystemAPI.GetSingletonBuffer<HealthHealedEvent>();

            foreach (
                var (healthState, config, requests, modifiers, entity) in SystemAPI
                    .Query<
                        RefRW<HealthState>,
                        RefRO<HealthConfig>,
                        DynamicBuffer<HealRequest>,
                        DynamicBuffer<HealthModifier>
                    >()
                    .WithEntityAccess()
            )
            {
                if (requests.Length == 0)
                {
                    continue;
                }

                ref var s = ref healthState.ValueRW;
                var minDelta = HealthMath.SanitizeNonNegativeFinite(config.ValueRO.MinEffectiveDelta);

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

                    var bypassModifiers = (req.Flags & HealFlags.BypassModifiers) != 0;
                    var effectiveAmount = bypassModifiers
                        ? rawAmount
                        : HealthMath.ApplyModifiers(rawAmount, in modifiers, HealthModifierTarget.Heal);

                    effectiveAmount = math.max(0f, effectiveAmount);
                    if (effectiveAmount <= 0f || (minDelta > 0f && effectiveAmount < minDelta))
                    {
                        continue;
                    }

                    var allowOverheal = s.AllowsOverheal || (req.Flags & HealFlags.AllowOverheal) != 0;
                    float appliedAmount;
                    float overhealAmount;
                    float nextCurrent;

                    if (allowOverheal)
                    {
                        nextCurrent = s.Current + effectiveAmount;
                        if (!math.isfinite(nextCurrent))
                        {
                            continue;
                        }

                        var baselineMax = math.max(s.Current, s.Max);
                        appliedAmount = effectiveAmount;
                        overhealAmount = math.max(0f, nextCurrent - baselineMax);
                    }
                    else
                    {
                        var missing = math.max(0f, s.Max - s.Current);
                        appliedAmount = math.min(effectiveAmount, missing);
                        overhealAmount = math.max(0f, effectiveAmount - appliedAmount);
                        nextCurrent = s.Current + appliedAmount;
                    }

                    if (appliedAmount <= 0f || (minDelta > 0f && appliedAmount < minDelta))
                    {
                        continue;
                    }

                    s.Current = nextCurrent;

                    healedEvents.Add(
                        new HealthHealedEvent
                        {
                            Target = entity,
                            Instigator = req.Instigator,
                            RawAmount = rawAmount,
                            AppliedAmount = appliedAmount,
                            OverhealAmount = overhealAmount,
                            RemainingHealth = s.Current,
                            Tag = req.Tag,
                        }
                    );
                }

                requests.Clear();
            }
        }
    }
}
