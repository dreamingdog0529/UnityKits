using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Destruction
{
    public struct ClusterCreationSettings
    {
        public float3 WorldPosition;
        public quaternion WorldRotation;
        public bool IsStaticCluster;
        public float ProximityTolerance;
        public float DefaultConnectionStrength;
        public float CollisionDamageScale;
        public float MinimumCollisionImpulse;
        public float DebrisMaxLifetime;
        public float DebrisSleepSpeedThreshold;
        public float DebrisSleepAngularSpeedThreshold;
        public float DebrisSleepDuration;
        public DebrisRestBehavior DebrisRestBehavior;

        public static ClusterCreationSettings Default =>
            new ClusterCreationSettings
            {
                WorldPosition = float3.zero,
                WorldRotation = quaternion.identity,
                IsStaticCluster = true,
                ProximityTolerance = DestructionConstants.DefaultProximityTolerance,
                DefaultConnectionStrength = DestructionConstants.DefaultConnectionStrength,
                CollisionDamageScale = DestructionConstants.DefaultCollisionDamageScale,
                MinimumCollisionImpulse = DestructionConstants.DefaultMinimumCollisionImpulse,
                DebrisMaxLifetime = DestructionConstants.DefaultDebrisMaxLifetime,
                DebrisSleepSpeedThreshold = DestructionConstants.DefaultDebrisSleepSpeedThreshold,
                DebrisSleepAngularSpeedThreshold = DestructionConstants.DefaultDebrisSleepAngularSpeedThreshold,
                DebrisSleepDuration = DestructionConstants.DefaultDebrisSleepDuration,
                DebrisRestBehavior = DebrisRestBehavior.MakeStatic,
            };
    }

    public sealed class RuntimeClusterHandle : IDisposable
    {
        private readonly List<BlobAssetReference<Collider>> _ownedColliders = new List<BlobAssetReference<Collider>>();
        private BlobAssetReference<DestructibleGraphBlob> _graphBlob;
        private bool _disposed;

        public Entity ClusterEntity { get; }
        internal int OwnedColliderCount => _ownedColliders.Count;

        internal RuntimeClusterHandle(
            Entity clusterEntity,
            BlobAssetReference<DestructibleGraphBlob> graphBlob,
            List<BlobAssetReference<Collider>> ownedColliders
        )
        {
            ClusterEntity = clusterEntity;
            _graphBlob = graphBlob;
            _ownedColliders.AddRange(ownedColliders);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_graphBlob.IsCreated)
            {
                _graphBlob.Dispose();
                _graphBlob = default;
            }

            for (var i = 0; i < _ownedColliders.Count; i++)
            {
                if (_ownedColliders[i].IsCreated)
                {
                    _ownedColliders[i].Dispose();
                }
            }

            _ownedColliders.Clear();
        }
    }

    internal enum ClusterCreationFaultPoint
    {
        AfterChunkEntityCreated,
        AfterCompoundColliderCreated,
        AfterPhysicsColliderAdded,
    }

    public static class DestructionFactory
    {
        public static RuntimeClusterHandle CreateCluster(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings
        )
        {
            return CreateClusterInternal(
                entityManager,
                chunks,
                settings,
                default,
                ownsSharedCollider: false,
                faultInjector: null
            );
        }

        internal static RuntimeClusterHandle CreateCluster(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings,
            Action<ClusterCreationFaultPoint> faultInjector
        )
        {
            return CreateClusterInternal(
                entityManager,
                chunks,
                settings,
                default,
                ownsSharedCollider: false,
                faultInjector: faultInjector
            );
        }

        public static RuntimeClusterHandle CreateGridCluster(
            EntityManager entityManager,
            int3 dimensions,
            float3 chunkSize,
            ClusterCreationSettings settings,
            bool anchorBottomLayer = true,
            float chunkMass = DestructionConstants.DefaultChunkMass,
            float strainThreshold = DestructionConstants.DefaultStrainThreshold
        )
        {
            return CreateGridCluster(
                entityManager,
                dimensions,
                chunkSize,
                settings,
                anchorBottomLayer,
                chunkMass,
                strainThreshold,
                faultInjector: null
            );
        }

        internal static RuntimeClusterHandle CreateGridCluster(
            EntityManager entityManager,
            int3 dimensions,
            float3 chunkSize,
            ClusterCreationSettings settings,
            bool anchorBottomLayer,
            float chunkMass,
            float strainThreshold,
            Action<ClusterCreationFaultPoint> faultInjector
        )
        {
            var dim = math.max(new int3(1), dimensions);
            var size = math.max(new float3(DestructionConstants.MinColliderExtent * 2f), chunkSize);
            var halfExtents = size * 0.5f;
            var total = dim.x * dim.y * dim.z;
            var offset = new float3(dim.x - 1, dim.y - 1, dim.z - 1) * size * 0.5f;

            var inputs = default(NativeArray<ChunkBuildInput>);
            BlobAssetReference<Collider> sharedBoxCollider = default;
            var sharedColliderTransferred = false;

            try
            {
                inputs = new NativeArray<ChunkBuildInput>(total, Allocator.Temp);
                var idx = 0;
                for (var y = 0; y < dim.y; y++)
                {
                    for (var z = 0; z < dim.z; z++)
                    {
                        for (var x = 0; x < dim.x; x++)
                        {
                            inputs[idx++] = new ChunkBuildInput
                            {
                                LocalPosition = new float3(x * size.x, y * size.y, z * size.z) - offset,
                                LocalRotation = quaternion.identity,
                                HalfExtents = halfExtents,
                                Mass = chunkMass,
                                StrainThreshold = strainThreshold,
                                IsAnchor = anchorBottomLayer && y == 0,
                            };
                        }
                    }
                }

                sharedBoxCollider = DestructibleGraphBuilder.CreateChunkBoxCollider(
                    DestructibleGraphBuilder.ComputeInsetHalfExtents(halfExtents),
                    CollisionFilter.Default,
                    DestructibleGraphBuilder.CreateCollisionEventMaterial()
                );

                sharedColliderTransferred = true;
                return CreateClusterInternal(
                    entityManager,
                    inputs,
                    settings,
                    sharedBoxCollider,
                    ownsSharedCollider: true,
                    faultInjector: faultInjector
                );
            }
            catch
            {
                if (!sharedColliderTransferred && sharedBoxCollider.IsCreated)
                {
                    sharedBoxCollider.Dispose();
                }

                throw;
            }
            finally
            {
                if (inputs.IsCreated)
                {
                    inputs.Dispose();
                }
            }
        }

        private static RuntimeClusterHandle CreateClusterInternal(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings,
            BlobAssetReference<Collider> sharedChunkCollider,
            bool ownsSharedCollider,
            Action<ClusterCreationFaultPoint> faultInjector
        )
        {
            var count = chunks.Length;
            if (count == 0)
            {
                if (ownsSharedCollider && sharedChunkCollider.IsCreated)
                {
                    sharedChunkCollider.Dispose();
                }

                throw new ArgumentException("At least one chunk is required.", nameof(chunks));
            }

            Entity[] createdEntities = null;
            var createdEntityCount = 0;
            List<BlobAssetReference<Collider>> ownedColliders = null;
            var sharedColliderTracked = false;
            BlobAssetReference<DestructibleGraphBlob> graphBlob = default;
            var compoundChildren = default(NativeArray<CompoundCollider.ColliderBlobInstance>);
            var chunkElements = default(NativeArray<ClusterChunkElement>);
            var ownershipTransferred = false;

            try
            {
                createdEntities = new Entity[count + 1];
                ownedColliders = new List<BlobAssetReference<Collider>>(ownsSharedCollider ? 2 : count + 1);
                if (ownsSharedCollider && sharedChunkCollider.IsCreated)
                {
                    ownedColliders.Add(sharedChunkCollider);
                    sharedColliderTracked = true;
                }

                compoundChildren = new NativeArray<CompoundCollider.ColliderBlobInstance>(count, Allocator.Temp);

                graphBlob = DestructibleGraphBuilder.Build(
                    chunks,
                    settings.ProximityTolerance,
                    settings.DefaultConnectionStrength,
                    Allocator.Persistent
                );

                var filter = CollisionFilter.Default;
                var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
                var clusterEntity = entityManager.CreateEntity();
                createdEntities[createdEntityCount++] = clusterEntity;

                var worldRot = math.normalizesafe(settings.WorldRotation);
                var clusterTransform = LocalTransform.FromPositionRotation(settings.WorldPosition, worldRot);
                var clusterLtw = new LocalToWorld { Value = float4x4.TRS(settings.WorldPosition, worldRot, 1f) };

                entityManager.AddComponentData(clusterEntity, clusterTransform);
                entityManager.AddComponentData(clusterEntity, clusterLtw);

                chunkElements = new NativeArray<ClusterChunkElement>(count, Allocator.Temp);
                var totalMass = 0f;

                for (var i = 0; i < count; i++)
                {
                    ref var node = ref graphBlob.Value.Nodes[i];
                    totalMass += node.Mass;

                    var chunkEntity = entityManager.CreateEntity();
                    createdEntities[createdEntityCount++] = chunkEntity;

                    var chunkWorldPos = settings.WorldPosition + math.rotate(worldRot, node.LocalPosition);
                    var chunkWorldRot = math.mul(worldRot, node.LocalRotation);

                    entityManager.AddComponentData(
                        chunkEntity,
                        LocalTransform.FromPositionRotation(node.LocalPosition, node.LocalRotation)
                    );
                    entityManager.AddComponentData(
                        chunkEntity,
                        new LocalToWorld { Value = float4x4.TRS(chunkWorldPos, chunkWorldRot, 1f) }
                    );
                    entityManager.AddComponentData(chunkEntity, new Parent { Value = clusterEntity });
                    entityManager.AddComponentData(
                        chunkEntity,
                        new ChunkTag { ClusterEntity = clusterEntity, ChunkIndex = i }
                    );

                    BlobAssetReference<Collider> chunkCollider;
                    if (chunks[i].CustomCollider.IsCreated)
                    {
                        chunkCollider = chunks[i].CustomCollider;
                    }
                    else if (sharedChunkCollider.IsCreated)
                    {
                        chunkCollider = sharedChunkCollider;
                    }
                    else
                    {
                        chunkCollider = DestructibleGraphBuilder.CreateChunkBoxCollider(
                            DestructibleGraphBuilder.ComputeInsetHalfExtents(node.HalfExtents),
                            filter,
                            material
                        );
                        ownedColliders.Add(chunkCollider);
                    }

                    compoundChildren[i] = new CompoundCollider.ColliderBlobInstance
                    {
                        Collider = chunkCollider,
                        CompoundFromChild = new RigidTransform(node.LocalRotation, node.LocalPosition),
                        Entity = chunkEntity,
                    };

                    chunkElements[i] = new ClusterChunkElement
                    {
                        ChunkEntity = chunkEntity,
                        ChunkCollider = chunkCollider,
                        AccumulatedStrain = 0f,
                        AccumulatedLinearImpulse = float3.zero,
                        AccumulatedAngularImpulse = float3.zero,
                        State = ChunkState.Attached,
                        DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId,
                    };

                    if (faultInjector != null)
                    {
                        faultInjector(ClusterCreationFaultPoint.AfterChunkEntityCreated);
                    }
                }

                var chunkBuffer = entityManager.AddBuffer<ClusterChunkElement>(clusterEntity);
                chunkBuffer.CopyFrom(chunkElements);
                chunkElements.Dispose();
                chunkElements = default;

                var edgeCount = graphBlob.Value.Edges.Length;
                var edgeBuffer = entityManager.AddBuffer<ActiveEdgeElement>(clusterEntity);
                edgeBuffer.ResizeUninitialized(edgeCount);
                for (var i = 0; i < edgeCount; i++)
                {
                    edgeBuffer[i] = new ActiveEdgeElement { IsActive = 1 };
                }

                var compoundCollider = CompoundCollider.Create(compoundChildren);
                ownedColliders.Add(compoundCollider);

                if (faultInjector != null)
                {
                    faultInjector(ClusterCreationFaultPoint.AfterCompoundColliderCreated);
                }

                entityManager.AddComponentData(
                    clusterEntity,
                    new DestructibleCluster
                    {
                        Graph = graphBlob,
                        InitialTotalMass = totalMass,
                        RemainingMass = totalMass,
                        CollisionDamageScale = math.max(0f, settings.CollisionDamageScale),
                        MinimumCollisionImpulse = math.max(0f, settings.MinimumCollisionImpulse),
                        DebrisMaxLifetime = math.max(0f, settings.DebrisMaxLifetime),
                        DebrisSleepSpeedThreshold = math.max(0f, settings.DebrisSleepSpeedThreshold),
                        DebrisSleepAngularSpeedThreshold = math.max(0f, settings.DebrisSleepAngularSpeedThreshold),
                        DebrisSleepDuration = math.max(0f, settings.DebrisSleepDuration),
                        DebrisRestBehavior = settings.DebrisRestBehavior,
                        IsDirty = 0,
                        IsStaticCluster = settings.IsStaticCluster ? (byte)1 : (byte)0,
                        IgnoreAnchors = 0,
                    }
                );

                entityManager.AddComponentData(clusterEntity, new PhysicsCollider { Value = compoundCollider });

                if (faultInjector != null)
                {
                    faultInjector(ClusterCreationFaultPoint.AfterPhysicsColliderAdded);
                }

                entityManager.AddSharedComponent(clusterEntity, new PhysicsWorldIndex());

                if (!settings.IsStaticCluster)
                {
                    unsafe
                    {
                        entityManager.AddComponentData(
                            clusterEntity,
                            PhysicsMass.CreateDynamic(compoundCollider.Value.MassProperties, totalMass)
                        );
                    }

                    entityManager.AddComponentData(clusterEntity, new PhysicsVelocity());
                }

                var handle = new RuntimeClusterHandle(clusterEntity, graphBlob, ownedColliders);
                ownershipTransferred = true;
                return handle;
            }
            catch (Exception originalException)
            {
                if (!ownershipTransferred)
                {
                    RollbackCreatedCluster(
                        entityManager,
                        createdEntities,
                        createdEntityCount,
                        graphBlob,
                        ownedColliders,
                        sharedChunkCollider,
                        ownsSharedCollider && !sharedColliderTracked,
                        originalException
                    );
                }

                throw;
            }
            finally
            {
                if (chunkElements.IsCreated)
                {
                    chunkElements.Dispose();
                }

                if (compoundChildren.IsCreated)
                {
                    compoundChildren.Dispose();
                }
            }
        }

        private static void RollbackCreatedCluster(
            EntityManager entityManager,
            Entity[] createdEntities,
            int createdEntityCount,
            BlobAssetReference<DestructibleGraphBlob> graphBlob,
            List<BlobAssetReference<Collider>> ownedColliders,
            BlobAssetReference<Collider> untrackedSharedCollider,
            bool ownsUntrackedSharedCollider,
            Exception originalException
        )
        {
            if (createdEntities != null && createdEntityCount > 0)
            {
                try
                {
                    entityManager.CompleteAllTrackedJobs();

                    for (var i = createdEntityCount - 1; i >= 0; i--)
                    {
                        var entity = createdEntities[i];
                        if (entity == Entity.Null || !entityManager.Exists(entity))
                        {
                            continue;
                        }

                        if (entityManager.HasComponent<PhysicsCollider>(entity))
                        {
                            entityManager.RemoveComponent<PhysicsCollider>(entity);
                        }

                        if (entityManager.HasComponent<Parent>(entity))
                        {
                            entityManager.RemoveComponent<Parent>(entity);
                        }

                        if (entityManager.HasComponent<DestructibleCluster>(entity))
                        {
                            entityManager.RemoveComponent<DestructibleCluster>(entity);
                        }

                        if (entityManager.HasComponent<ClusterChunkElement>(entity))
                        {
                            entityManager.RemoveComponent<ClusterChunkElement>(entity);
                        }

                        entityManager.DestroyEntity(entity);
                    }

                    for (var i = 0; i < createdEntityCount; i++)
                    {
                        var entity = createdEntities[i];
                        if (entity != Entity.Null && entityManager.Exists(entity))
                        {
                            throw new InvalidOperationException(
                                "Rollback failed to destroy one or more created entities."
                            );
                        }
                    }
                }
                catch (Exception rollbackException)
                {
                    throw new AggregateException(
                        "Cluster creation failed and entity rollback did not complete; owned blobs were retained to prevent dangling references.",
                        originalException,
                        rollbackException
                    );
                }
            }

            try
            {
                if (ownedColliders != null)
                {
                    for (var i = ownedColliders.Count - 1; i >= 0; i--)
                    {
                        if (ownedColliders[i].IsCreated)
                        {
                            ownedColliders[i].Dispose();
                        }
                    }

                    ownedColliders.Clear();
                }

                if (ownsUntrackedSharedCollider && untrackedSharedCollider.IsCreated)
                {
                    untrackedSharedCollider.Dispose();
                }

                if (graphBlob.IsCreated)
                {
                    graphBlob.Dispose();
                }
            }
            catch (Exception disposeException)
            {
                throw new AggregateException(
                    "Cluster creation failed and owned blob disposal threw an exception during rollback.",
                    originalException,
                    disposeException
                );
            }
        }
    }
}
