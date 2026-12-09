using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Destruction
{
    [BurstCompile]
    [UpdateInGroup(typeof(DestructionSystemGroup))]
    [UpdateAfter(typeof(ClusterEvaluationSystem))]
    public partial struct ChunkDetachmentSystem : ISystem
    {
        private NativeList<BlobAssetReference<Collider>> _liveRuntimeColliders;
        private NativeList<BlobAssetReference<Collider>> _pendingDisposeColliders;
        private ComponentLookup<PhysicsVelocity> _velocityLookup;
        private ComponentLookup<PhysicsMass> _massLookup;
        private ComponentLookup<RuntimeColliderCleanup> _cleanupLookup;
        private EntityQuery _orphanedCleanupQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _liveRuntimeColliders = new NativeList<BlobAssetReference<Collider>>(16, Allocator.Persistent);
            _pendingDisposeColliders = new NativeList<BlobAssetReference<Collider>>(16, Allocator.Persistent);
            _velocityLookup = state.GetComponentLookup<PhysicsVelocity>(true);
            _massLookup = state.GetComponentLookup<PhysicsMass>(false);
            _cleanupLookup = state.GetComponentLookup<RuntimeColliderCleanup>(true);
            _orphanedCleanupQuery = SystemAPI
                .QueryBuilder()
                .WithAll<RuntimeColliderCleanup>()
                .WithNone<DestructibleCluster>()
                .Build();
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            DisposePendingColliders();
            if (_pendingDisposeColliders.IsCreated)
            {
                _pendingDisposeColliders.Dispose();
            }

            if (_liveRuntimeColliders.IsCreated)
            {
                for (var i = 0; i < _liveRuntimeColliders.Length; i++)
                {
                    var collider = _liveRuntimeColliders[i];
                    if (collider.IsCreated)
                    {
                        collider.Dispose();
                    }
                }

                _liveRuntimeColliders.Dispose();
            }
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            DisposePendingColliders();

            if (!SystemAPI.TryGetSingleton<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>(out var ecbRef))
            {
                return;
            }

            var ecb = ecbRef.CreateCommandBuffer(state.WorldUnmanaged);

            if (!_orphanedCleanupQuery.IsEmptyIgnoreFilter)
            {
                using var orphanEntities = _orphanedCleanupQuery.ToEntityArray(Allocator.Temp);
                using var orphanCleanups = _orphanedCleanupQuery.ToComponentDataArray<RuntimeColliderCleanup>(
                    Allocator.Temp
                );
                for (var i = 0; i < orphanEntities.Length; i++)
                {
                    ScheduleForDisposal(orphanCleanups[i].Collider);
                    ecb.RemoveComponent<RuntimeColliderCleanup>(orphanEntities[i]);
                }
            }

            _velocityLookup.Update(ref state);
            _massLookup.Update(ref state);
            _cleanupLookup.Update(ref state);

            foreach (
                var (clusterRef, clusterTransformRef, chunks, clusterEntity) in SystemAPI
                    .Query<RefRW<DestructibleCluster>, RefRO<LocalTransform>, DynamicBuffer<ClusterChunkElement>>()
                    .WithEntityAccess()
            )
            {
                var cluster = clusterRef.ValueRO;
                if (!cluster.Graph.IsCreated)
                {
                    continue;
                }

                ref var nodes = ref cluster.Graph.Value.Nodes;
                var chunkCount = math.min(chunks.Length, nodes.Length);

                var hasPendingDetach = false;
                for (var i = 0; i < chunkCount; i++)
                {
                    if (chunks[i].State == ChunkState.PendingDetach)
                    {
                        hasPendingDetach = true;
                        break;
                    }
                }

                if (!hasPendingDetach)
                {
                    continue;
                }

                var clusterTransform = clusterTransformRef.ValueRO;
                var hasParentVelocity = _velocityLookup.TryGetComponent(clusterEntity, out var parentVelocity);
                var hasParentMass = _massLookup.TryGetComponent(clusterEntity, out var parentMass);

                var parentLinear = hasParentVelocity ? parentVelocity.Linear : float3.zero;
                var parentWorldAngular = float3.zero;
                var parentComWorld = clusterTransform.Position;

                if (hasParentVelocity)
                {
                    var inertiaOrientation = hasParentMass ? parentMass.InertiaOrientation : quaternion.identity;
                    var parentInertiaWorldRot = math.mul(clusterTransform.Rotation, inertiaOrientation);
                    parentWorldAngular = math.rotate(parentInertiaWorldRot, parentVelocity.Angular);
                    if (hasParentMass)
                    {
                        parentComWorld = clusterTransform.TransformPoint(parentMass.CenterOfMass);
                    }
                }

                var chunkBuffer = chunks;
                var remainingChildren = new NativeList<CompoundCollider.ColliderBlobInstance>(
                    chunkCount,
                    Allocator.Temp
                );
                var remainingMass = 0f;

                try
                {
                    for (var i = 0; i < chunkCount; i++)
                    {
                        var chunk = chunkBuffer[i];
                        ref var node = ref nodes[i];

                        if (chunk.State == ChunkState.PendingDetach)
                        {
                            DetachChunk(
                                ref ecb,
                                ref chunk,
                                ref node,
                                in cluster,
                                in clusterTransform,
                                parentLinear,
                                parentWorldAngular,
                                parentComWorld
                            );
                            chunkBuffer[i] = chunk;
                        }
                        else if (chunk.State == ChunkState.Attached)
                        {
                            remainingMass += math.max(DestructionConstants.MinMass, node.Mass);
                            if (chunk.ChunkCollider.IsCreated)
                            {
                                remainingChildren.Add(
                                    new CompoundCollider.ColliderBlobInstance
                                    {
                                        Collider = chunk.ChunkCollider,
                                        CompoundFromChild = new RigidTransform(node.LocalRotation, node.LocalPosition),
                                        Entity = chunk.ChunkEntity,
                                    }
                                );
                            }
                        }
                    }

                    RebuildParentCollider(ref ecb, clusterEntity, ref cluster, remainingChildren, remainingMass);
                    clusterRef.ValueRW = cluster;
                }
                finally
                {
                    remainingChildren.Dispose();
                }
            }
        }

        private void ScheduleForDisposal(BlobAssetReference<Collider> collider)
        {
            if (!collider.IsCreated || !_liveRuntimeColliders.IsCreated)
            {
                return;
            }

            for (var i = 0; i < _liveRuntimeColliders.Length; i++)
            {
                if (_liveRuntimeColliders[i] == collider)
                {
                    _liveRuntimeColliders.RemoveAtSwapBack(i);
                    _pendingDisposeColliders.Add(collider);
                    return;
                }
            }
        }

        private void DisposePendingColliders()
        {
            if (!_pendingDisposeColliders.IsCreated)
            {
                return;
            }

            for (var i = 0; i < _pendingDisposeColliders.Length; i++)
            {
                var collider = _pendingDisposeColliders[i];
                if (collider.IsCreated)
                {
                    collider.Dispose();
                }
            }

            _pendingDisposeColliders.Clear();
        }

        private unsafe void DetachChunk(
            ref EntityCommandBuffer ecb,
            ref ClusterChunkElement chunk,
            ref ChunkNode node,
            in DestructibleCluster cluster,
            in LocalTransform clusterTransform,
            float3 parentLinear,
            float3 parentWorldAngular,
            float3 parentComWorld
        )
        {
            chunk.State = ChunkState.Detached;

            var chunkEntity = chunk.ChunkEntity;
            if (chunkEntity == Entity.Null)
            {
                return;
            }

            var worldPos = clusterTransform.TransformPoint(node.LocalPosition);
            var worldRot = math.normalizesafe(math.mul(clusterTransform.Rotation, node.LocalRotation));

            ecb.RemoveComponent<Parent>(chunkEntity);
            ecb.SetComponent(
                chunkEntity,
                LocalTransform.FromPositionRotationScale(worldPos, worldRot, clusterTransform.Scale)
            );

            var mass = math.max(DestructionConstants.MinMass, node.Mass);
            var radial = worldPos - parentComWorld;
            var childLinear =
                parentLinear + math.cross(parentWorldAngular, radial) + (chunk.AccumulatedLinearImpulse / mass);
            var childWorldAngular = parentWorldAngular + chunk.AccumulatedAngularImpulse;

            var childInertiaOrientation = quaternion.identity;
            if (chunk.ChunkCollider.IsCreated)
            {
                ecb.AddComponent(chunkEntity, new PhysicsCollider { Value = chunk.ChunkCollider });
                var childMass = PhysicsMass.CreateDynamic(chunk.ChunkCollider.Value.MassProperties, mass);
                childInertiaOrientation = childMass.InertiaOrientation;
                ecb.AddComponent(chunkEntity, childMass);
            }

            var childInertiaWorldRot = math.mul(worldRot, childInertiaOrientation);
            var childLocalAngular = math.rotate(math.inverse(childInertiaWorldRot), childWorldAngular);

            ecb.AddComponent(chunkEntity, new PhysicsVelocity { Linear = childLinear, Angular = childLocalAngular });
            ecb.AddSharedComponent(chunkEntity, new PhysicsWorldIndex());
            ecb.AddComponent(
                chunkEntity,
                new DebrisLifetime
                {
                    ElapsedTime = 0f,
                    MaxLifetime = cluster.DebrisMaxLifetime,
                    LowSpeedElapsed = 0f,
                    SleepSpeedThreshold = cluster.DebrisSleepSpeedThreshold,
                    SleepAngularSpeedThreshold = cluster.DebrisSleepAngularSpeedThreshold,
                    SleepDuration = cluster.DebrisSleepDuration,
                    RestBehavior = cluster.DebrisRestBehavior,
                    IsSettled = 0,
                }
            );

            chunk.AccumulatedLinearImpulse = float3.zero;
            chunk.AccumulatedAngularImpulse = float3.zero;
        }

        private unsafe void RebuildParentCollider(
            ref EntityCommandBuffer ecb,
            Entity clusterEntity,
            ref DestructibleCluster cluster,
            NativeList<CompoundCollider.ColliderBlobInstance> remainingChildren,
            float remainingMass
        )
        {
            var hasExistingCleanup = _cleanupLookup.TryGetComponent(clusterEntity, out var existingCleanup);
            if (hasExistingCleanup)
            {
                ScheduleForDisposal(existingCleanup.Collider);
            }

            if (remainingChildren.Length > 0)
            {
                var newCompound = CompoundCollider.Create(remainingChildren.AsArray());
                _liveRuntimeColliders.Add(newCompound);
                ecb.SetComponent(clusterEntity, new PhysicsCollider { Value = newCompound });

                if (hasExistingCleanup)
                {
                    ecb.SetComponent(clusterEntity, new RuntimeColliderCleanup { Collider = newCompound });
                }
                else
                {
                    ecb.AddComponent(clusterEntity, new RuntimeColliderCleanup { Collider = newCompound });
                }

                cluster.RemainingMass = math.max(DestructionConstants.MinMass, remainingMass);

                if (cluster.IsStaticCluster == 0 && _massLookup.HasComponent(clusterEntity))
                {
                    var newMass = PhysicsMass.CreateDynamic(newCompound.Value.MassProperties, cluster.RemainingMass);
                    ecb.SetComponent(clusterEntity, newMass);
                }
            }
            else
            {
                cluster.RemainingMass = 0f;
                ecb.RemoveComponent<PhysicsCollider>(clusterEntity);
                if (hasExistingCleanup)
                {
                    ecb.RemoveComponent<RuntimeColliderCleanup>(clusterEntity);
                }
            }
        }
    }
}
