using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Health
{
    [BurstCompile]
    [UpdateInGroup(typeof(HealthSystemGroup))]
    [UpdateAfter(typeof(HealthTimerSystem))]
    public partial struct HealthLifecyclePreSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<HealthEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var revivedEvents = SystemAPI.GetSingletonBuffer<HealthRevivedEvent>();
            var maxChangedEvents = SystemAPI.GetSingletonBuffer<HealthMaxChangedEvent>();

            foreach (
                var (healthState, config, requests, deadTag, invulnerableTag, entity) in SystemAPI
                    .Query<
                        RefRW<HealthState>,
                        RefRO<HealthConfig>,
                        DynamicBuffer<HealthLifecycleRequest>,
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
                var defaultPolicy = config.ValueRO.DefaultMaxChangePolicy;
                var requestBuffer = requests;
                var writeIndex = 0;

                for (var i = 0; i < requestBuffer.Length; i++)
                {
                    var req = requestBuffer[i];
                    switch (req.Kind)
                    {
                        case HealthLifecycleCommand.SetMaxHealth:
                            ApplySetMaxHealth(ref s, in req, defaultPolicy, entity, ref maxChangedEvents);
                            break;

                        case HealthLifecycleCommand.SetMaxShield:
                            if (math.isfinite(req.Value) && req.Value >= 0f)
                            {
                                s.MaxShield = req.Value;
                                s.Shield = math.min(s.Shield, s.MaxShield);
                            }
                            break;

                        case HealthLifecycleCommand.SetShield:
                            if (math.isfinite(req.Value) && req.Value >= 0f)
                            {
                                s.Shield = math.clamp(req.Value, 0f, s.MaxShield);
                            }
                            break;

                        case HealthLifecycleCommand.SetInvulnerable:
                            if (math.isfinite(req.Value))
                            {
                                if (req.Value > 0f)
                                {
                                    s.Flags |= HealthFlags.Invulnerable;
                                }
                                else
                                {
                                    s.Flags &= ~HealthFlags.Invulnerable;
                                }

                                invulnerableTag.ValueRW = s.IsInvulnerable;
                            }
                            break;

                        case HealthLifecycleCommand.GrantInvulnerabilityDuration:
                            if (math.isfinite(req.Value) && req.Value > 0f)
                            {
                                s.InvulnerabilityRemaining = math.max(s.InvulnerabilityRemaining, req.Value);
                                invulnerableTag.ValueRW = true;
                            }
                            break;

                        case HealthLifecycleCommand.Revive:
                            ApplyRevive(ref s, in req, entity, deadTag, ref revivedEvents);
                            break;

                        case HealthLifecycleCommand.Kill:
                            requestBuffer[writeIndex++] = req;
                            break;
                    }
                }

                if (writeIndex < requestBuffer.Length)
                {
                    requestBuffer.ResizeUninitialized(writeIndex);
                }
            }
        }

        private static void ApplySetMaxHealth(
            ref HealthState s,
            in HealthLifecycleRequest req,
            MaxHealthChangePolicy defaultPolicy,
            Entity entity,
            ref DynamicBuffer<HealthMaxChangedEvent> maxChangedEvents
        )
        {
            if (!math.isfinite(req.Value) || req.Value <= 0f)
            {
                return;
            }

            var resolvedPolicy = req.Policy == MaxHealthChangePolicy.UseConfigDefault ? defaultPolicy : req.Policy;
            if (resolvedPolicy == MaxHealthChangePolicy.UseConfigDefault)
            {
                resolvedPolicy = MaxHealthChangePolicy.KeepCurrentClamped;
            }

            var prevMax = s.Max;
            var prevCurrent = s.Current;
            var newMax = req.Value;
            var newCurrent = HealthMath.ComputeNewCurrentOnMaxChange(
                prevCurrent,
                prevMax,
                newMax,
                s.LifeState,
                s.AllowsOverheal,
                resolvedPolicy
            );

            s.Max = newMax;
            s.Current = newCurrent;

            if (prevMax != newMax || prevCurrent != newCurrent)
            {
                maxChangedEvents.Add(
                    new HealthMaxChangedEvent
                    {
                        Target = entity,
                        PreviousMax = prevMax,
                        NewMax = newMax,
                        PreviousCurrent = prevCurrent,
                        NewCurrent = newCurrent,
                    }
                );
            }
        }

        private static void ApplyRevive(
            ref HealthState s,
            in HealthLifecycleRequest req,
            Entity entity,
            EnabledRefRW<HealthDeadTag> deadTag,
            ref DynamicBuffer<HealthRevivedEvent> revivedEvents
        )
        {
            if (s.LifeState != HealthLifeState.Dead)
            {
                return;
            }

            if (!math.isfinite(req.SecondaryValue) || !math.isfinite(req.Value))
            {
                return;
            }

            float restored;
            if (req.SecondaryValue > 0f)
            {
                restored = req.SecondaryValue;
            }
            else if (req.Value > 0f)
            {
                restored = s.Max * math.clamp(req.Value, 0f, 1f);
            }
            else
            {
                restored = s.Max;
            }

            if (!s.AllowsOverheal)
            {
                restored = math.min(restored, s.Max);
            }

            if (restored <= 0f)
            {
                restored = math.min(s.Max, HealthMath.MinAliveHealthFloor);
            }

            s.Current = restored;
            s.LifeState = HealthLifeState.Alive;
            deadTag.ValueRW = false;

            revivedEvents.Add(
                new HealthRevivedEvent
                {
                    Target = entity,
                    Instigator = req.Instigator,
                    RestoredHealth = restored,
                    MaxHealth = s.Max,
                }
            );
        }
    }
}
