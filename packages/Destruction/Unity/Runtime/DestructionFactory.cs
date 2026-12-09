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

    public static class DestructionFactory
    {
        public static RuntimeClusterHandle CreateCluster(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings
        )
        {
            return CreateClusterInternal(entityManager, chunks, settings, default, ownsSharedCollider: false);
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
            var dim = math.max(new int3(1), dimensions);
            var size = math.max(new float3(DestructionConstants.MinColliderExtent * 2f), chunkSize);
            var halfExtents = size * 0.5f;
            var total = dim.x * dim.y * dim.z;
            var offset = new float3(dim.x - 1, dim.y - 1, dim.z - 1) * size * 0.5f;

            var inputs = new NativeArray<ChunkBuildInput>(total, Allocator.Temp);
            try
            {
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

                var sharedBoxCollider = DestructibleGraphBuilder.CreateChunkBoxCollider(
                    DestructibleGraphBuilder.ComputeInsetHalfExtents(halfExtents),
                    CollisionFilter.Default,
                    DestructibleGraphBuilder.CreateCollisionEventMaterial()
                );

                return CreateClusterInternal(
                    entityManager,
                    inputs,
                    settings,
                    sharedBoxCollider,
                    ownsSharedCollider: true
                );
            }
            finally
            {
                inputs.Dispose();
            }
        }

        private static RuntimeClusterHandle CreateClusterInternal(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings,
            BlobAssetReference<Collider> sharedChunkCollider,
            bool ownsSharedCollider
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

            var ownedColliders = new List<BlobAssetReference<Collider>>(ownsSharedCollider ? 2 : count + 1);
            if (ownsSharedCollider && sharedChunkCollider.IsCreated)
            {
                ownedColliders.Add(sharedChunkCollider);
            }

            BlobAssetReference<DestructibleGraphBlob> graphBlob = default;
            var compoundChildren = new NativeArray<CompoundCollider.ColliderBlobInstance>(count, Allocator.Temp);

            try
            {
                graphBlob = DestructibleGraphBuilder.Build(
                    chunks,
                    settings.ProximityTolerance,
                    settings.DefaultConnectionStrength,
                    Allocator.Persistent
                );

                var filter = CollisionFilter.Default;
                var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
                var clusterEntity = entityManager.CreateEntity();
                var worldRot = math.normalizesafe(settings.WorldRotation);
                var clusterTransform = LocalTransform.FromPositionRotation(settings.WorldPosition, worldRot);
                var clusterLtw = new LocalToWorld { Value = float4x4.TRS(settings.WorldPosition, worldRot, 1f) };

                entityManager.AddComponentData(clusterEntity, clusterTransform);
                entityManager.AddComponentData(clusterEntity, clusterLtw);

                var chunkElements = new NativeArray<ClusterChunkElement>(count, Allocator.Temp);
                var totalMass = 0f;

                try
                {
                    for (var i = 0; i < count; i++)
                    {
                        ref var node = ref graphBlob.Value.Nodes[i];
                        totalMass += node.Mass;

                        var chunkEntity = entityManager.CreateEntity();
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
                    }

                    var chunkBuffer = entityManager.AddBuffer<ClusterChunkElement>(clusterEntity);
                    chunkBuffer.CopyFrom(chunkElements);
                }
                finally
                {
                    chunkElements.Dispose();
                }

                var edgeCount = graphBlob.Value.Edges.Length;
                var edgeBuffer = entityManager.AddBuffer<ActiveEdgeElement>(clusterEntity);
                edgeBuffer.ResizeUninitialized(edgeCount);
                for (var i = 0; i < edgeCount; i++)
                {
                    edgeBuffer[i] = new ActiveEdgeElement { IsActive = 1 };
                }

                var compoundCollider = CompoundCollider.Create(compoundChildren);
                ownedColliders.Add(compoundCollider);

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

                return new RuntimeClusterHandle(clusterEntity, graphBlob, ownedColliders);
            }
            catch
            {
                if (graphBlob.IsCreated)
                {
                    graphBlob.Dispose();
                }

                for (var i = 0; i < ownedColliders.Count; i++)
                {
                    if (ownedColliders[i].IsCreated)
                    {
                        ownedColliders[i].Dispose();
                    }
                }

                throw;
            }
            finally
            {
                compoundChildren.Dispose();
            }
        }
    }
}
