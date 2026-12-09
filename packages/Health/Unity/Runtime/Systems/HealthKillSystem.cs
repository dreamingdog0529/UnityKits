using Unity.Burst;
using Unity.Entities;

namespace UnityKits.Health
{
    [BurstCompile]
    [UpdateInGroup(typeof(HealthSystemGroup))]
    [UpdateAfter(typeof(HealthHealSystem))]
    public partial struct HealthKillSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<HealthEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var diedEvents = SystemAPI.GetSingletonBuffer<HealthDiedEvent>();

            foreach (
                var (healthState, requests, deadTag, entity) in SystemAPI
                    .Query<RefRW<HealthState>, DynamicBuffer<HealthLifecycleRequest>, EnabledRefRW<HealthDeadTag>>()
                    .WithEntityAccess()
                    .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)
            )
            {
                if (requests.Length == 0)
                {
                    continue;
                }

                ref var s = ref healthState.ValueRW;

                for (var i = 0; i < requests.Length; i++)
                {
                    var req = requests[i];
                    if (req.Kind != HealthLifecycleCommand.Kill)
                    {
                        continue;
                    }

                    if (s.LifeState == HealthLifeState.Dead)
                    {
                        continue;
                    }

                    s.Current = 0f;
                    s.LifeState = HealthLifeState.Dead;
                    deadTag.ValueRW = true;

                    diedEvents.Add(
                        new HealthDiedEvent
                        {
                            Target = entity,
                            Instigator = req.Instigator,
                            OverkillAmount = 0f,
                            Tag = req.Tag,
                        }
                    );
                }

                requests.Clear();
            }
        }
    }
}
