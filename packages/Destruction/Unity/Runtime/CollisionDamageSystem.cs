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
    [UpdateAfter(typeof(DestructionFieldSystem))]
    public partial struct CollisionDamageSystem : ISystem
    {
        private ComponentLookup<DestructibleCluster> _clusterLookup;
        private BufferLookup<ClusterChunkElement> _chunkBufferLookup;
        private ComponentLookup<ChunkTag> _chunkTagLookup;
        private ComponentLookup<LocalTransform> _transformLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _clusterLookup = state.GetComponentLookup<DestructibleCluster>(false);
            _chunkBufferLookup = state.GetBufferLookup<ClusterChunkElement>(false);
            _chunkTagLookup = state.GetComponentLookup<ChunkTag>(true);
            _transformLookup = state.GetComponentLookup<LocalTransform>(true);
            state.RequireForUpdate<DestructibleCluster>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (
                !SystemAPI.TryGetSingleton<SimulationSingleton>(out var simulation)
                || !SystemAPI.TryGetSingleton<PhysicsWorldSingleton>(out var physicsWorldSingleton)
            )
            {
                return;
            }

            _clusterLookup.Update(ref state);
            _chunkBufferLookup.Update(ref state);
            _chunkTagLookup.Update(ref state);
            _transformLookup.Update(ref state);

            var job = new CollisionDamageJob
            {
                PhysicsWorld = physicsWorldSingleton.PhysicsWorld,
                ClusterLookup = _clusterLookup,
                ChunkBufferLookup = _chunkBufferLookup,
                ChunkTagLookup = _chunkTagLookup,
                TransformLookup = _transformLookup,
            };

            state.Dependency = job.Schedule(simulation, state.Dependency);
        }

        [BurstCompile]
        private struct CollisionDamageJob : ICollisionEventsJob
        {
            [ReadOnly]
            public PhysicsWorld PhysicsWorld;

            public ComponentLookup<DestructibleCluster> ClusterLookup;
            public BufferLookup<ClusterChunkElement> ChunkBufferLookup;

            [ReadOnly]
            public ComponentLookup<ChunkTag> ChunkTagLookup;

            [ReadOnly]
            public ComponentLookup<LocalTransform> TransformLookup;

            public void Execute(CollisionEvent collisionEvent)
            {
                var entityA = collisionEvent.EntityA;
                var entityB = collisionEvent.EntityB;

                var isClusterA = ClusterLookup.HasComponent(entityA) && ChunkBufferLookup.HasBuffer(entityA);
                var isClusterB = ClusterLookup.HasComponent(entityB) && ChunkBufferLookup.HasBuffer(entityB);

                if (!isClusterA && !isClusterB)
                {
                    return;
                }

                var details = collisionEvent.CalculateDetails(ref PhysicsWorld);
                var estimatedImpulse = details.EstimatedImpulse;

                if (isClusterA)
                {
                    ApplyCollisionDamage(
                        entityA,
                        collisionEvent.BodyIndexA,
                        collisionEvent.ColliderKeyA,
                        estimatedImpulse,
                        collisionEvent.Normal,
                        details.AverageContactPointPosition
                    );
                }

                if (isClusterB)
                {
                    ApplyCollisionDamage(
                        entityB,
                        collisionEvent.BodyIndexB,
                        collisionEvent.ColliderKeyB,
                        estimatedImpulse,
                        -collisionEvent.Normal,
                        details.AverageContactPointPosition
                    );
                }
            }

            private void ApplyCollisionDamage(
                Entity clusterEntity,
                int bodyIndex,
                ColliderKey colliderKey,
                float estimatedImpulse,
                float3 impulseNormal,
                float3 contactPoint
            )
            {
                var cluster = ClusterLookup[clusterEntity];
                if (
                    !cluster.Graph.IsCreated
                    || !math.isfinite(estimatedImpulse)
                    || cluster.CollisionDamageScale <= 0f
                    || estimatedImpulse < cluster.MinimumCollisionImpulse
                )
                {
                    return;
                }

                var chunks = ChunkBufferLookup[clusterEntity];
                var chunkIndex = ResolveChunkIndex(
                    clusterEntity,
                    bodyIndex,
                    colliderKey,
                    cluster,
                    chunks,
                    contactPoint
                );
                if (chunkIndex < 0 || chunkIndex >= chunks.Length)
                {
                    return;
                }

                var chunk = chunks[chunkIndex];
                if (chunk.State != ChunkState.Attached)
                {
                    return;
                }

                var normalDir = math.normalizesafe(impulseNormal, math.up());
                chunk.AccumulatedStrain += estimatedImpulse * cluster.CollisionDamageScale;
                chunk.AccumulatedLinearImpulse += normalDir * estimatedImpulse;
                chunks[chunkIndex] = chunk;

                cluster.IsDirty = 1;
                ClusterLookup[clusterEntity] = cluster;
            }

            private unsafe int ResolveChunkIndex(
                Entity clusterEntity,
                int bodyIndex,
                ColliderKey colliderKey,
                DestructibleCluster cluster,
                DynamicBuffer<ClusterChunkElement> chunks,
                float3 contactPoint
            )
            {
                if (bodyIndex >= 0 && bodyIndex < PhysicsWorld.NumBodies)
                {
                    var bodyCollider = PhysicsWorld.Bodies[bodyIndex].Collider;
                    if (bodyCollider.IsCreated)
                    {
                        var colliderPtr = (Collider*)bodyCollider.GetUnsafePtr();
                        if (colliderPtr->Type == ColliderType.Compound)
                        {
                            var compound = (CompoundCollider*)colliderPtr;
                            var key = colliderKey;
                            if (
                                !key.Equals(ColliderKey.Empty)
                                && key.PopSubKey(compound->NumColliderKeyBits, out var childIndex)
                                && childIndex < (uint)compound->NumChildren
                            )
                            {
                                var childEntity = compound->Children[(int)childIndex].Entity;
                                if (
                                    ChunkTagLookup.TryGetComponent(childEntity, out var chunkTag)
                                    && chunkTag.ClusterEntity == clusterEntity
                                    && chunkTag.ChunkIndex >= 0
                                    && chunkTag.ChunkIndex < chunks.Length
                                )
                                {
                                    return chunkTag.ChunkIndex;
                                }
                            }
                        }
                    }
                }

                return FindClosestAttachedChunk(clusterEntity, cluster, chunks, contactPoint);
            }

            private int FindClosestAttachedChunk(
                Entity clusterEntity,
                DestructibleCluster cluster,
                DynamicBuffer<ClusterChunkElement> chunks,
                float3 contactPoint
            )
            {
                var clusterTransform = TransformLookup.TryGetComponent(clusterEntity, out var transform)
                    ? transform
                    : LocalTransform.Identity;

                ref var nodes = ref cluster.Graph.Value.Nodes;
                var chunkCount = math.min(chunks.Length, nodes.Length);
                var bestIndex = -1;
                var bestDistSq = float.MaxValue;

                for (var i = 0; i < chunkCount; i++)
                {
                    if (chunks[i].State != ChunkState.Attached)
                    {
                        continue;
                    }

                    var chunkWorldPos = clusterTransform.TransformPoint(nodes[i].LocalPosition);
                    var distSq = math.distancesq(chunkWorldPos, contactPoint);
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        bestIndex = i;
                    }
                }

                return bestIndex;
            }
        }
    }
}
