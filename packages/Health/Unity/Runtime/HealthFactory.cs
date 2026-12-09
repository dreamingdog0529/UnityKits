using Unity.Entities;

namespace UnityKits.Health
{
    public static class HealthFactory
    {
        public static Entity Create(EntityManager entityManager, in HealthSpec spec)
        {
            spec.Validate();
            var entity = entityManager.CreateEntity();
            AddToEntityValidated(entityManager, entity, in spec);
            return entity;
        }

        public static void AddToEntity(EntityManager entityManager, Entity entity, in HealthSpec spec)
        {
            spec.Validate();
            AddToEntityValidated(entityManager, entity, in spec);
        }

        public static Entity Create(EntityCommandBuffer ecb, in HealthSpec spec)
        {
            spec.Validate();
            var entity = ecb.CreateEntity();
            AddToEntityValidated(ecb, entity, in spec);
            return entity;
        }

        public static void AddToEntity(EntityCommandBuffer ecb, Entity entity, in HealthSpec spec)
        {
            spec.Validate();
            AddToEntityValidated(ecb, entity, in spec);
        }

        public static Entity EnsureEventSingleton(EntityManager entityManager)
        {
            if (TryGetEventSingleton(entityManager, out var existing))
            {
                return existing;
            }

            var singleton = entityManager.CreateEntity(typeof(HealthEventSingleton));
            entityManager.AddBuffer<HealthDamagedEvent>(singleton);
            entityManager.AddBuffer<HealthHealedEvent>(singleton);
            entityManager.AddBuffer<HealthDiedEvent>(singleton);
            entityManager.AddBuffer<HealthRevivedEvent>(singleton);
            entityManager.AddBuffer<HealthMaxChangedEvent>(singleton);
            return singleton;
        }

        public static bool TryGetEventSingleton(EntityManager entityManager, out Entity singleton)
        {
            using var query = entityManager.CreateEntityQuery(ComponentType.ReadOnly<HealthEventSingleton>());
            if (query.IsEmptyIgnoreFilter)
            {
                singleton = Entity.Null;
                return false;
            }

            singleton = query.GetSingletonEntity();
            return true;
        }

        private static void AddToEntityValidated(EntityManager entityManager, Entity entity, in HealthSpec spec)
        {
            var state = spec.ToInitialState();
            var config = spec.ToConfig();

            entityManager.AddComponentData(entity, state);
            entityManager.AddComponentData(entity, config);
            entityManager.AddComponent<HealthDeadTag>(entity);
            entityManager.SetComponentEnabled<HealthDeadTag>(entity, state.IsDead);
            entityManager.AddComponent<HealthInvulnerableTag>(entity);
            entityManager.SetComponentEnabled<HealthInvulnerableTag>(entity, state.IsInvulnerable);
            entityManager.AddBuffer<DamageRequest>(entity);
            entityManager.AddBuffer<HealRequest>(entity);
            entityManager.AddBuffer<HealthLifecycleRequest>(entity);
            entityManager.AddBuffer<HealthModifier>(entity);
        }

        private static void AddToEntityValidated(EntityCommandBuffer ecb, Entity entity, in HealthSpec spec)
        {
            var state = spec.ToInitialState();
            var config = spec.ToConfig();

            ecb.AddComponent(entity, state);
            ecb.AddComponent(entity, config);
            ecb.AddComponent<HealthDeadTag>(entity);
            ecb.SetComponentEnabled<HealthDeadTag>(entity, state.IsDead);
            ecb.AddComponent<HealthInvulnerableTag>(entity);
            ecb.SetComponentEnabled<HealthInvulnerableTag>(entity, state.IsInvulnerable);
            ecb.AddBuffer<DamageRequest>(entity);
            ecb.AddBuffer<HealRequest>(entity);
            ecb.AddBuffer<HealthLifecycleRequest>(entity);
            ecb.AddBuffer<HealthModifier>(entity);
        }
    }
}
