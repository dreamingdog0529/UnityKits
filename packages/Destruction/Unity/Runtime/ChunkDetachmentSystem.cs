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
            _massLookup = state.GetComponentLookup<PhysicsMass>(true);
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
            state.CompleteDependency();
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
                var (clusterRef, clusterTransformRef, chunks, activeEdges, clusterEntity) in SystemAPI
                    .Query<
                        RefRW<DestructibleCluster>,
                        RefRO<LocalTransform>,
                        DynamicBuffer<ClusterChunkElement>,
                        DynamicBuffer<ActiveEdgeElement>
                    >()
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
                var maxGroupId = DestructionConstants.UnassignedDetachmentGroupId;
                for (var i = 0; i < chunkCount; i++)
                {
                    var chunk = chunks[i];
                    if (chunk.State == ChunkState.PendingDetach)
                    {
                        hasPendingDetach = true;
                        if (chunk.DetachmentGroupId > maxGroupId)
                        {
                            maxGroupId = chunk.DetachmentGroupId;
                        }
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
                    var parentInertiaWorldRot = math.normalizesafe(
                        math.mul(clusterTransform.Rotation, inertiaOrientation)
                    );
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
                    if (maxGroupId >= DestructionConstants.FirstDetachmentGroupId)
                    {
                        var groupCounts = new NativeArray<int>(maxGroupId + 1, Allocator.Temp);
                        try
                        {
                            for (var i = 0; i < chunkCount; i++)
                            {
                                var chunk = chunkBuffer[i];
                                if (
                                    chunk.State == ChunkState.PendingDetach
                                    && chunk.DetachmentGroupId >= DestructionConstants.FirstDetachmentGroupId
                                    && chunk.DetachmentGroupId <= maxGroupId
                                )
                                {
                                    groupCounts[chunk.DetachmentGroupId]++;
                                }
                            }

                            for (
                                var groupId = DestructionConstants.FirstDetachmentGroupId;
                                groupId <= maxGroupId;
                                groupId++
                            )
                            {
                                if (groupCounts[groupId] >= DestructionConstants.MinSubClusterChunkCount)
                                {
                                    SpawnSubCluster(
                                        ref ecb,
                                        groupId,
                                        groupCounts[groupId],
                                        ref cluster.Graph.Value,
                                        in cluster,
                                        in clusterTransform,
                                        chunkBuffer,
                                        activeEdges,
                                        chunkCount,
                                        parentLinear,
                                        parentWorldAngular,
                                        parentComWorld
                                    );
                                }
                            }
                        }
                        finally
                        {
                            groupCounts.Dispose();
                        }
                    }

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

                    RebuildParentCollider(
                        ref ecb,
                        clusterEntity,
                        ref cluster,
                        in clusterTransform,
                        hasParentVelocity,
                        parentLinear,
                        parentWorldAngular,
                        parentComWorld,
                        remainingChildren,
                        remainingMass
                    );
                    clusterRef.ValueRW = cluster;
                }
                finally
                {
                    remainingChildren.Dispose();
                }
            }
        }

        private unsafe void SpawnSubCluster(
            ref EntityCommandBuffer ecb,
            int groupId,
            int groupSize,
            ref DestructibleGraphBlob graph,
            in DestructibleCluster parentCluster,
            in LocalTransform clusterTransform,
            DynamicBuffer<ClusterChunkElement> parentChunks,
            DynamicBuffer<ActiveEdgeElement> parentEdges,
            int chunkCount,
            float3 parentLinear,
            float3 parentWorldAngular,
            float3 parentComWorld
        )
        {
            ref var nodes = ref graph.Nodes;
            ref var graphEdges = ref graph.Edges;

            var subCompoundChildren = new NativeList<CompoundCollider.ColliderBlobInstance>(groupSize, Allocator.Temp);
            try
            {
                var subTotalMass = 0f;
                for (var i = 0; i < chunkCount; i++)
                {
                    var chunk = parentChunks[i];
                    if (chunk.State != ChunkState.PendingDetach || chunk.DetachmentGroupId != groupId)
                    {
                        continue;
                    }

                    ref var node = ref nodes[i];
                    subTotalMass += math.max(DestructionConstants.MinMass, node.Mass);

                    if (chunk.ChunkCollider.IsCreated)
                    {
                        subCompoundChildren.Add(
                            new CompoundCollider.ColliderBlobInstance
                            {
                                Collider = chunk.ChunkCollider,
                                CompoundFromChild = new RigidTransform(node.LocalRotation, node.LocalPosition),
                                Entity = chunk.ChunkEntity,
                            }
                        );
                    }
                }

                if (subCompoundChildren.Length == 0)
                {
                    return;
                }

                subTotalMass = math.max(DestructionConstants.MinMass, subTotalMass);
                var subCompound = CompoundCollider.Create(subCompoundChildren.AsArray());
                _liveRuntimeColliders.Add(subCompound);

                var subClusterEntity = ecb.CreateEntity();
                ecb.AddComponent(subClusterEntity, clusterTransform);
                ecb.AddComponent(subClusterEntity, new LocalToWorld { Value = clusterTransform.ToMatrix() });
                ecb.AddComponent(
                    subClusterEntity,
                    new DestructibleCluster
                    {
                        Graph = parentCluster.Graph,
                        InitialTotalMass = subTotalMass,
                        RemainingMass = subTotalMass,
                        CollisionDamageScale = parentCluster.CollisionDamageScale,
                        MinimumCollisionImpulse = parentCluster.MinimumCollisionImpulse,
                        DebrisMaxLifetime = parentCluster.DebrisMaxLifetime,
                        DebrisSleepSpeedThreshold = parentCluster.DebrisSleepSpeedThreshold,
                        DebrisSleepAngularSpeedThreshold = parentCluster.DebrisSleepAngularSpeedThreshold,
                        DebrisSleepDuration = parentCluster.DebrisSleepDuration,
                        DebrisRestBehavior = parentCluster.DebrisRestBehavior,
                        IsDirty = 0,
                        IsStaticCluster = 0,
                        IgnoreAnchors = 1,
                    }
                );

                var subMass = PhysicsMass.CreateDynamic(subCompound.Value.MassProperties, subTotalMass);
                var subComWorld = clusterTransform.TransformPoint(subMass.CenterOfMass);
                var subInertiaWorldRot = math.normalizesafe(
                    math.mul(clusterTransform.Rotation, subMass.InertiaOrientation)
                );
                var invSubInertiaWorldRot = math.inverse(subInertiaWorldRot);

                var totalLinearImpulse = float3.zero;
                var totalWorldAngularImpulse = float3.zero;

                var subChunks = ecb.AddBuffer<ClusterChunkElement>(subClusterEntity);
                subChunks.ResizeUninitialized(parentChunks.Length);

                for (var i = 0; i < parentChunks.Length; i++)
                {
                    if (i < chunkCount)
                    {
                        var chunk = parentChunks[i];
                        if (chunk.State == ChunkState.PendingDetach && chunk.DetachmentGroupId == groupId)
                        {
                            var chunkWorldPos = clusterTransform.TransformPoint(nodes[i].LocalPosition);
                            var radial = chunkWorldPos - subComWorld;
                            totalLinearImpulse += chunk.AccumulatedLinearImpulse;
                            totalWorldAngularImpulse +=
                                math.cross(radial, chunk.AccumulatedLinearImpulse) + chunk.AccumulatedAngularImpulse;

                            subChunks[i] = new ClusterChunkElement
                            {
                                ChunkEntity = chunk.ChunkEntity,
                                ChunkCollider = chunk.ChunkCollider,
                                AccumulatedStrain = 0f,
                                AccumulatedLinearImpulse = float3.zero,
                                AccumulatedAngularImpulse = float3.zero,
                                State = ChunkState.Attached,
                                DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId,
                            };
                            continue;
                        }
                    }

                    subChunks[i] = new ClusterChunkElement
                    {
                        ChunkEntity = Entity.Null,
                        ChunkCollider = default,
                        AccumulatedStrain = 0f,
                        AccumulatedLinearImpulse = float3.zero,
                        AccumulatedAngularImpulse = float3.zero,
                        State = ChunkState.Detached,
                        DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId,
                    };
                }

                var subEdges = ecb.AddBuffer<ActiveEdgeElement>(subClusterEntity);
                subEdges.ResizeUninitialized(parentEdges.Length);
                var edgeCount = math.min(parentEdges.Length, graphEdges.Length);
                for (var e = 0; e < parentEdges.Length; e++)
                {
                    byte isActive = 0;
                    if (e < edgeCount && parentEdges[e].IsActive != 0)
                    {
                        ref var edge = ref graphEdges[e];
                        var a = edge.ChunkA;
                        var b = edge.ChunkB;
                        if (
                            a >= 0
                            && a < chunkCount
                            && b >= 0
                            && b < chunkCount
                            && parentChunks[a].State == ChunkState.PendingDetach
                            && parentChunks[a].DetachmentGroupId == groupId
                            && parentChunks[b].State == ChunkState.PendingDetach
                            && parentChunks[b].DetachmentGroupId == groupId
                        )
                        {
                            isActive = 1;
                        }
                    }

                    subEdges[e] = new ActiveEdgeElement { IsActive = isActive };
                }

                for (var i = 0; i < chunkCount; i++)
                {
                    var chunk = parentChunks[i];
                    if (chunk.State != ChunkState.PendingDetach || chunk.DetachmentGroupId != groupId)
                    {
                        continue;
                    }

                    if (chunk.ChunkEntity != Entity.Null)
                    {
                        ecb.SetComponent(chunk.ChunkEntity, new Parent { Value = subClusterEntity });
                        ecb.SetComponent(
                            chunk.ChunkEntity,
                            new ChunkTag { ClusterEntity = subClusterEntity, ChunkIndex = i }
                        );
                    }

                    chunk.State = ChunkState.Detached;
                    chunk.DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId;
                    chunk.AccumulatedStrain = 0f;
                    chunk.AccumulatedLinearImpulse = float3.zero;
                    chunk.AccumulatedAngularImpulse = float3.zero;
                    parentChunks[i] = chunk;
                }

                var inheritedLinear = parentLinear + math.cross(parentWorldAngular, subComWorld - parentComWorld);
                var subLinear = inheritedLinear + (totalLinearImpulse / subTotalMass);
                var inheritedLocalAngular = math.rotate(invSubInertiaWorldRot, parentWorldAngular);
                var localAngularImpulse = math.rotate(invSubInertiaWorldRot, totalWorldAngularImpulse);
                var subLocalAngular = inheritedLocalAngular + (localAngularImpulse * subMass.InverseInertia);

                ecb.AddComponent(subClusterEntity, new PhysicsCollider { Value = subCompound });
                ecb.AddComponent(subClusterEntity, new RuntimeColliderCleanup { Collider = subCompound });
                ecb.AddSharedComponent(subClusterEntity, new PhysicsWorldIndex());
                ecb.AddComponent(subClusterEntity, subMass);
                ecb.AddComponent(
                    subClusterEntity,
                    new PhysicsVelocity { Linear = subLinear, Angular = subLocalAngular }
                );
                ecb.AddComponent(
                    subClusterEntity,
                    new DebrisLifetime
                    {
                        ElapsedTime = 0f,
                        MaxLifetime = parentCluster.DebrisMaxLifetime,
                        LowSpeedElapsed = 0f,
                        SleepSpeedThreshold = parentCluster.DebrisSleepSpeedThreshold,
                        SleepAngularSpeedThreshold = parentCluster.DebrisSleepAngularSpeedThreshold,
                        SleepDuration = parentCluster.DebrisSleepDuration,
                        RestBehavior = parentCluster.DebrisRestBehavior,
                        IsSettled = 0,
                    }
                );
            }
            finally
            {
                subCompoundChildren.Dispose();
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
            chunk.DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId;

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

            var childInertiaOrientation = quaternion.identity;
            var childInverseInertia = new float3(1f);
            if (chunk.ChunkCollider.IsCreated)
            {
                ecb.AddComponent(chunkEntity, new PhysicsCollider { Value = chunk.ChunkCollider });
                var childMass = PhysicsMass.CreateDynamic(chunk.ChunkCollider.Value.MassProperties, mass);
                childInertiaOrientation = childMass.InertiaOrientation;
                childInverseInertia = childMass.InverseInertia;
                ecb.AddComponent(chunkEntity, childMass);
            }

            var childInertiaWorldRot = math.normalizesafe(math.mul(worldRot, childInertiaOrientation));
            var invChildInertiaWorldRot = math.inverse(childInertiaWorldRot);
            var inheritedLocalAngular = math.rotate(invChildInertiaWorldRot, parentWorldAngular);
            var localAngularImpulse = math.rotate(invChildInertiaWorldRot, chunk.AccumulatedAngularImpulse);
            var childLocalAngular = inheritedLocalAngular + (localAngularImpulse * childInverseInertia);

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
            in LocalTransform clusterTransform,
            bool hasParentVelocity,
            float3 parentLinear,
            float3 parentWorldAngular,
            float3 parentComWorld,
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

                    if (hasParentVelocity)
                    {
                        var newComWorld = clusterTransform.TransformPoint(newMass.CenterOfMass);
                        var newInertiaWorldRot = math.normalizesafe(
                            math.mul(clusterTransform.Rotation, newMass.InertiaOrientation)
                        );
                        var newLinear = parentLinear + math.cross(parentWorldAngular, newComWorld - parentComWorld);
                        var newLocalAngular = math.rotate(math.inverse(newInertiaWorldRot), parentWorldAngular);
                        ecb.SetComponent(
                            clusterEntity,
                            new PhysicsVelocity { Linear = newLinear, Angular = newLocalAngular }
                        );
                    }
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

                if (cluster.IgnoreAnchors != 0)
                {
                    ecb.DestroyEntity(clusterEntity);
                }
            }
        }
    }
}
