using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace UnityKits.Health
{
    [BurstCompile]
    [UpdateInGroup(typeof(HealthSystemGroup), OrderFirst = true)]
    public partial struct HealthEventClearSystem : ISystem
    {
        private EntityArchetype _singletonArchetype;

        public void OnCreate(ref SystemState state)
        {
            var types = new NativeArray<ComponentType>(6, Allocator.Temp);
            try
            {
                types[0] = ComponentType.ReadWrite<HealthEventSingleton>();
                types[1] = ComponentType.ReadWrite<HealthDamagedEvent>();
                types[2] = ComponentType.ReadWrite<HealthHealedEvent>();
                types[3] = ComponentType.ReadWrite<HealthDiedEvent>();
                types[4] = ComponentType.ReadWrite<HealthRevivedEvent>();
                types[5] = ComponentType.ReadWrite<HealthMaxChangedEvent>();

                _singletonArchetype = state.EntityManager.CreateArchetype(types);
            }
            finally
            {
                types.Dispose();
            }

            EnsureSingleton(ref state);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingletonEntity<HealthEventSingleton>(out var singleton))
            {
                singleton = EnsureSingleton(ref state);
            }

            state.EntityManager.GetBuffer<HealthDamagedEvent>(singleton).Clear();
            state.EntityManager.GetBuffer<HealthHealedEvent>(singleton).Clear();
            state.EntityManager.GetBuffer<HealthDiedEvent>(singleton).Clear();
            state.EntityManager.GetBuffer<HealthRevivedEvent>(singleton).Clear();
            state.EntityManager.GetBuffer<HealthMaxChangedEvent>(singleton).Clear();
        }

        private Entity EnsureSingleton(ref SystemState state)
        {
            if (SystemAPI.TryGetSingletonEntity<HealthEventSingleton>(out var existing))
            {
                return existing;
            }

            return state.EntityManager.CreateEntity(_singletonArchetype);
        }
    }
}
