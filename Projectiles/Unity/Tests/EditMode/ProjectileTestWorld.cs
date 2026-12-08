using System;
using System.Collections.Generic;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;

namespace UnityKits.Projectiles.Tests
{
    internal sealed class ProjectileTestWorld : IDisposable
    {
        private readonly List<BlobAssetReference<Collider>> _blobs = new List<BlobAssetReference<Collider>>();
        private double _elapsedTime;

        public World World { get; }
        public EntityManager EntityManager => World.EntityManager;
        public Entity SingletonEntity { get; }

        public ProjectileTestWorld(string name = "ProjectileTestWorld")
        {
            World = new World(name);

            var simGroup = World.GetOrCreateSystemManaged<SimulationSystemGroup>();
            var fixedGroup = World.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var physicsGroup = World.GetOrCreateSystemManaged<PhysicsSystemGroup>();
            var physicsInitGroup = World.GetOrCreateSystemManaged<PhysicsInitializeGroup>();
            var afterPhysicsGroup = World.GetOrCreateSystemManaged<AfterPhysicsSystemGroup>();
            var projectileGroup = World.GetOrCreateSystemManaged<ProjectileSystemGroup>();
            var consumptionGroup = World.GetOrCreateSystemManaged<ProjectileEventConsumptionSystemGroup>();
            var endFixedEcb = World.GetOrCreateSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

            simGroup.AddSystemToUpdateList(fixedGroup);
            fixedGroup.AddSystemToUpdateList(physicsGroup);
            fixedGroup.AddSystemToUpdateList(afterPhysicsGroup);
            fixedGroup.AddSystemToUpdateList(endFixedEcb);
            physicsGroup.AddSystemToUpdateList(physicsInitGroup);
            physicsInitGroup.AddSystemToUpdateList(World.GetOrCreateSystem<BuildPhysicsWorld>());

            afterPhysicsGroup.AddSystemToUpdateList(projectileGroup);
            projectileGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ProjectileBeginStepSystem>());
            projectileGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ProjectileShapeAndHomingSystem>());
            projectileGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ProjectileStepAndSweepSystem>());
            projectileGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ProjectileBeamResolveSystem>());
            projectileGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ProjectileDetonationAndFlushSystem>());
            projectileGroup.AddSystemToUpdateList(consumptionGroup);
            projectileGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ProjectileCleanupSystem>());

            projectileGroup.SortSystems();
            fixedGroup.SortSystems();
            SingletonEntity = ProjectileFactory.EnsureSingleton(EntityManager);
        }

        public Entity CreateStaticBox(
            float3 position,
            float3 size,
            uint belongsTo = ~0u,
            uint collidesWith = ~0u,
            bool isTrigger = false
        )
        {
            var filter = new CollisionFilter
            {
                BelongsTo = belongsTo,
                CollidesWith = collidesWith,
                GroupIndex = 0,
            };
            var material = Material.Default;
            if (isTrigger)
            {
                material.CollisionResponse = CollisionResponsePolicy.RaiseTriggerEvents;
            }

            var blob = BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = math.max(new float3(0.001f), size),
                    BevelRadius = 0f,
                },
                filter,
                material
            );
            _blobs.Add(blob);

            var entity = EntityManager.CreateEntity();
            EntityManager.AddComponentData(entity, LocalTransform.FromPosition(position));
            EntityManager.AddComponentData(entity, new LocalToWorld { Value = float4x4.Translate(position) });
            EntityManager.AddComponentData(entity, new PhysicsCollider { Value = blob });
            EntityManager.AddSharedComponent(entity, new PhysicsWorldIndex());
            return entity;
        }

        public void RebuildCollisionWorld()
        {
            var buildHandle = World.GetExistingSystem<BuildPhysicsWorld>();
            buildHandle.Update(World.Unmanaged);
        }

        public void Step(float dt)
        {
            _elapsedTime += dt;
            World.SetTime(new TimeData(_elapsedTime, dt));
            // 本番と同じ非同期ジョブ依存連鎖（BuildPhysicsWorld -> ProjectileSystemGroup -> EndFixedStepECB）で実行
            RebuildCollisionWorld();
            var projectileGroup = World.GetExistingSystemManaged<ProjectileSystemGroup>();
            projectileGroup.Update();
            var endFixedEcb = World.GetExistingSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();
            endFixedEcb.Update();
            EntityManager.CompleteAllTrackedJobs();
        }

        public DynamicBuffer<ProjectileHitEvent> GetHitEvents()
        {
            return EntityManager.GetBuffer<ProjectileHitEvent>(SingletonEntity);
        }

        public DynamicBuffer<ProjectileExpiredEvent> GetExpiredEvents()
        {
            return EntityManager.GetBuffer<ProjectileExpiredEvent>(SingletonEntity);
        }

        public DynamicBuffer<ProjectileBeamSegment> GetBeamSegments()
        {
            return EntityManager.GetBuffer<ProjectileBeamSegment>(SingletonEntity);
        }

        public void Dispose()
        {
            if (World != null && World.IsCreated)
            {
                EntityManager.CompleteAllTrackedJobs();
                World.Dispose();
            }

            for (var i = 0; i < _blobs.Count; i++)
            {
                if (_blobs[i].IsCreated)
                {
                    _blobs[i].Dispose();
                }
            }

            _blobs.Clear();
        }
    }
}
