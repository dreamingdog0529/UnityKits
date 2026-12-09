using System;
using Unity.Core;
using Unity.Entities;

namespace UnityKits.Health.Tests
{
    internal sealed class HealthTestWorld : IDisposable
    {
        private double _elapsedTime;
        private bool _disposed;

        public World World { get; }
        public EntityManager EntityManager => World.EntityManager;
        public HealthSystemGroup HealthGroup { get; }

        public HealthTestWorld(string name = "HealthTestWorld")
        {
            World = new World(name);

            var simGroup = World.GetOrCreateSystemManaged<SimulationSystemGroup>();
            HealthGroup = World.GetOrCreateSystemManaged<HealthSystemGroup>();

            simGroup.AddSystemToUpdateList(HealthGroup);
            HealthGroup.AddSystemToUpdateList(World.GetOrCreateSystem<HealthEventClearSystem>());
            HealthGroup.AddSystemToUpdateList(World.GetOrCreateSystem<HealthTimerSystem>());
            HealthGroup.AddSystemToUpdateList(World.GetOrCreateSystem<HealthLifecyclePreSystem>());
            HealthGroup.AddSystemToUpdateList(World.GetOrCreateSystem<HealthDamageSystem>());
            HealthGroup.AddSystemToUpdateList(World.GetOrCreateSystem<HealthHealSystem>());
            HealthGroup.AddSystemToUpdateList(World.GetOrCreateSystem<HealthKillSystem>());

            HealthGroup.SortSystems();
            simGroup.SortSystems();
        }

        public void Step(float dt = 1f / 60f)
        {
            _elapsedTime += dt;
            World.SetTime(new TimeData(_elapsedTime, dt));
            HealthGroup.Update();
            EntityManager.CompleteAllTrackedJobs();
        }

        public Entity CreateEntity(in HealthSpec spec)
        {
            return HealthFactory.Create(EntityManager, in spec);
        }

        public Entity GetEventSingleton()
        {
            return HealthFactory.EnsureEventSingleton(EntityManager);
        }

        public DynamicBuffer<T> GetEvents<T>()
            where T : unmanaged, IBufferElementData
        {
            return EntityManager.GetBuffer<T>(GetEventSingleton());
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (World.IsCreated)
            {
                World.Dispose();
            }
        }
    }
}
