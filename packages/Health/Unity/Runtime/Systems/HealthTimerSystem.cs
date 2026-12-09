using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Health
{
    [BurstCompile]
    [UpdateInGroup(typeof(HealthSystemGroup))]
    [UpdateAfter(typeof(HealthEventClearSystem))]
    public partial struct HealthTimerSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var rawDt = SystemAPI.Time.DeltaTime;
            var dt = math.isfinite(rawDt) && rawDt > 0f ? rawDt : 0f;

            foreach (
                var (healthState, modifiers, invulnerableTag) in SystemAPI
                    .Query<RefRW<HealthState>, DynamicBuffer<HealthModifier>, EnabledRefRW<HealthInvulnerableTag>>()
                    .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)
            )
            {
                ref var s = ref healthState.ValueRW;
                if (dt > 0f && s.InvulnerabilityRemaining > 0f)
                {
                    s.InvulnerabilityRemaining = math.max(0f, s.InvulnerabilityRemaining - dt);
                }

                var isInvulnerable = s.IsInvulnerable;
                if (invulnerableTag.ValueRO != isInvulnerable)
                {
                    invulnerableTag.ValueRW = isInvulnerable;
                }

                var modifierBuffer = modifiers;
                if (dt > 0f && modifierBuffer.Length > 0)
                {
                    for (var i = modifierBuffer.Length - 1; i >= 0; i--)
                    {
                        var mod = modifierBuffer[i];
                        if (mod.IsPermanent)
                        {
                            continue;
                        }

                        var nextDuration = mod.RemainingDuration - dt;
                        if (!math.isfinite(nextDuration) || nextDuration <= 0f)
                        {
                            modifierBuffer.RemoveAt(i);
                        }
                        else
                        {
                            mod.RemainingDuration = nextDuration;
                            modifierBuffer[i] = mod;
                        }
                    }
                }
            }
        }
    }
}
