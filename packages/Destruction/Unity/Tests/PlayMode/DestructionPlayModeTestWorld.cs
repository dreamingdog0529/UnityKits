using System;
using System.Collections.Generic;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;

namespace UnityKits.Destruction.Tests.PlayMode
{
    internal sealed class DestructionPlayModeTestWorld : IDisposable
    {
        private readonly List<RuntimeClusterHandle> _clusterHandles = new List<RuntimeClusterHandle>();
        private readonly List<BlobAssetReference<Collider>> _blobs = new List<BlobAssetReference<Collider>>();
        private double _elapsedTime;
        private bool _disposed;

        public World World { get; }
        public EntityManager EntityManager => World.EntityManager;

        public DestructionPlayModeTestWorld(string name = "DestructionPlayModeTestWorld")
        {
            World = new World(name);

            var simGroup = World.GetOrCreateSystemManaged<SimulationSystemGroup>();
            var fixedGroup = World.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var physicsGroup = World.GetOrCreateSystemManaged<PhysicsSystemGroup>();
            var physicsInitGroup = World.GetOrCreateSystemManaged<PhysicsInitializeGroup>();
            var physicsSimGroup = World.GetOrCreateSystemManaged<PhysicsSimulationGroup>();
            var afterPhysicsGroup = World.GetOrCreateSystemManaged<AfterPhysicsSystemGroup>();
            var destructionGroup = World.GetOrCreateSystemManaged<DestructionSystemGroup>();
            var endFixedEcb = World.GetOrCreateSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

            simGroup.AddSystemToUpdateList(fixedGroup);
            fixedGroup.AddSystemToUpdateList(physicsGroup);
            fixedGroup.AddSystemToUpdateList(afterPhysicsGroup);
            fixedGroup.AddSystemToUpdateList(endFixedEcb);

            physicsInitGroup.AddSystemToUpdateList(World.GetOrCreateSystem<BuildPhysicsWorld>());
            physicsGroup.AddSystemToUpdateList(physicsInitGroup);
            physicsGroup.AddSystemToUpdateList(physicsSimGroup);
            physicsGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ExportPhysicsWorld>());

            RegisterPhysicsSimulationSystems();

            afterPhysicsGroup.AddSystemToUpdateList(destructionGroup);
            destructionGroup.AddSystemToUpdateList(World.GetOrCreateSystem<DestructionFieldSystem>());
            destructionGroup.AddSystemToUpdateList(World.GetOrCreateSystem<CollisionDamageSystem>());
            destructionGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ClusterEvaluationSystem>());
            destructionGroup.AddSystemToUpdateList(World.GetOrCreateSystem<ChunkDetachmentSystem>());
            destructionGroup.AddSystemToUpdateList(World.GetOrCreateSystem<DebrisCleanupSystem>());

            physicsInitGroup.SortSystems();
            physicsSimGroup.SortSystems();
            physicsGroup.SortSystems();
            destructionGroup.SortSystems();
            afterPhysicsGroup.SortSystems();
            fixedGroup.SortSystems();
            simGroup.SortSystems();

            EntityManager.CreateSingleton(PhysicsStep.Default);
        }

        public RuntimeClusterHandle Track(RuntimeClusterHandle handle)
        {
            if (handle != null)
            {
                _clusterHandles.Add(handle);
            }

            return handle;
        }

        public BlobAssetReference<Collider> TrackBlob(BlobAssetReference<Collider> blob)
        {
            if (blob.IsCreated)
            {
                _blobs.Add(blob);
            }

            return blob;
        }

        public void StepDestructionOnly(float dt)
        {
            _elapsedTime += dt;
            World.SetTime(new TimeData(_elapsedTime, dt));

            var destructionGroup = World.GetExistingSystemManaged<DestructionSystemGroup>();
            destructionGroup.Update();

            var endFixedEcb = World.GetExistingSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();
            endFixedEcb.Update();

            EntityManager.CompleteAllTrackedJobs();
        }

        public void StepWithPhysics(float dt)
        {
            _elapsedTime += dt;
            World.SetTime(new TimeData(_elapsedTime, dt));

            var physicsGroup = World.GetExistingSystemManaged<PhysicsSystemGroup>();
            physicsGroup.Update();

            var afterPhysicsGroup = World.GetExistingSystemManaged<AfterPhysicsSystemGroup>();
            afterPhysicsGroup.Update();

            var endFixedEcb = World.GetExistingSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();
            endFixedEcb.Update();

            EntityManager.CompleteAllTrackedJobs();
        }

        public Entity CreateStaticFloor(float y, float3 halfExtents)
        {
            var clampedHalfExtents = math.max(new float3(DestructionConstants.MinColliderExtent), halfExtents);
            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var collider = TrackBlob(
                DestructibleGraphBuilder.CreateChunkBoxCollider(clampedHalfExtents, CollisionFilter.Default, material)
            );

            var center = new float3(0f, y - clampedHalfExtents.y, 0f);
            var entity = EntityManager.CreateEntity();
            EntityManager.AddComponentData(entity, LocalTransform.FromPosition(center));
            EntityManager.AddComponentData(entity, new LocalToWorld { Value = float4x4.Translate(center) });
            EntityManager.AddComponentData(entity, new PhysicsCollider { Value = collider });
            EntityManager.AddSharedComponent(entity, new PhysicsWorldIndex());
            return entity;
        }

        public Entity CreateDynamicProjectileBox(
            float3 position,
            float3 halfExtents,
            float mass,
            float3 linearVelocity,
            float3 angularVelocity = default,
            float gravityFactor = 0f
        )
        {
            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var collider = TrackBlob(
                DestructibleGraphBuilder.CreateChunkBoxCollider(halfExtents, CollisionFilter.Default, material)
            );

            var entity = EntityManager.CreateEntity();
            EntityManager.AddComponentData(entity, LocalTransform.FromPosition(position));
            EntityManager.AddComponentData(entity, new LocalToWorld { Value = float4x4.Translate(position) });
            EntityManager.AddComponentData(entity, new PhysicsCollider { Value = collider });

            unsafe
            {
                EntityManager.AddComponentData(
                    entity,
                    PhysicsMass.CreateDynamic(
                        collider.Value.MassProperties,
                        math.max(DestructionConstants.MinMass, mass)
                    )
                );
            }

            EntityManager.AddComponentData(
                entity,
                new PhysicsVelocity { Linear = linearVelocity, Angular = angularVelocity }
            );
            EntityManager.AddComponentData(entity, new PhysicsGravityFactor { Value = gravityFactor });
            EntityManager.AddSharedComponent(entity, new PhysicsWorldIndex());
            return entity;
        }

        public Entity SpawnSphereField(
            float3 center,
            float radius,
            float strainAmount,
            float impulseStrength = 0f,
            float falloffExponent = 1f
        )
        {
            var entity = EntityManager.CreateEntity();
            EntityManager.AddComponentData(
                entity,
                DestructionFieldRequest.CreateSphere(center, radius, strainAmount, impulseStrength, falloffExponent)
            );
            return entity;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (World != null && World.IsCreated)
            {
                EntityManager.CompleteAllTrackedJobs();
                World.Dispose();
            }

            for (var i = 0; i < _clusterHandles.Count; i++)
            {
                _clusterHandles[i]?.Dispose();
            }

            _clusterHandles.Clear();

            for (var i = 0; i < _blobs.Count; i++)
            {
                if (_blobs[i].IsCreated)
                {
                    _blobs[i].Dispose();
                }
            }

            _blobs.Clear();
        }

        private void RegisterPhysicsSimulationSystems()
        {
            var physicsAssembly = typeof(PhysicsSystemGroup).Assembly;
            var allDefaultSystems = DefaultWorldInitialization.GetAllSystems(WorldSystemFilterFlags.Default);
            var physicsSystems = new List<Type>();

            for (var i = 0; i < allDefaultSystems.Count; i++)
            {
                var systemType = allDefaultSystems[i];
                if (
                    systemType.Assembly == physicsAssembly
                    && string.Equals(systemType.Namespace, "Unity.Physics.Systems", StringComparison.Ordinal)
                )
                {
                    physicsSystems.Add(systemType);
                }
            }

            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(World, physicsSystems);
        }
    }
}
