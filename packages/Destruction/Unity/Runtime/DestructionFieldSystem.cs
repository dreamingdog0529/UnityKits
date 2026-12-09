using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace UnityKits.Destruction
{
    [BurstCompile]
    [UpdateInGroup(typeof(DestructionSystemGroup))]
    public partial struct DestructionFieldSystem : ISystem
    {
        private EntityQuery _requestQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _requestQuery = SystemAPI.QueryBuilder().WithAll<DestructionFieldRequest>().Build();
            state.RequireForUpdate(_requestQuery);
            state.RequireForUpdate<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var requests = _requestQuery.ToComponentDataArray<DestructionFieldRequest>(Allocator.TempJob);
            using var requestEntities = _requestQuery.ToEntityArray(Allocator.Temp);

            var ecbSingleton = SystemAPI.GetSingleton<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
            var ecb = ecbSingleton.CreateCommandBuffer(state.WorldUnmanaged);

            for (var r = 0; r < requestEntities.Length; r++)
            {
                ecb.DestroyEntity(requestEntities[r]);
            }

            var job = new ApplyDestructionFieldJob { Requests = requests };
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct ApplyDestructionFieldJob : IJobEntity
        {
            [ReadOnly]
            [DeallocateOnJobCompletion]
            public NativeArray<DestructionFieldRequest> Requests;

            private void Execute(
                ref DestructibleCluster cluster,
                in LocalTransform clusterTransform,
                DynamicBuffer<ClusterChunkElement> chunks
            )
            {
                var graph = cluster.Graph;
                if (!graph.IsCreated)
                {
                    return;
                }

                ref var nodes = ref graph.Value.Nodes;
                var chunkCount = math.min(chunks.Length, nodes.Length);
                var dirty = false;

                for (var r = 0; r < Requests.Length; r++)
                {
                    var request = Requests[r];
                    if (
                        !math.all(math.isfinite(request.Center))
                        || !math.isfinite(request.StrainAmount)
                        || !math.isfinite(request.ImpulseStrength)
                        || !math.isfinite(request.FalloffExponent)
                    )
                    {
                        continue;
                    }

                    var strainAmount = math.max(0f, request.StrainAmount);
                    var impulseStrength = math.max(0f, request.ImpulseStrength);
                    if (strainAmount <= 0f && impulseStrength <= 0f)
                    {
                        continue;
                    }

                    var isBox = request.Shape == DestructionFieldShape.Box;
                    if (
                        isBox
                        && (
                            !math.all(math.isfinite(request.HalfExtents))
                            || !math.all(math.isfinite(request.Rotation.value))
                        )
                    )
                    {
                        continue;
                    }

                    if (!isBox && !math.isfinite(request.Radius))
                    {
                        continue;
                    }

                    var radius = math.max(DestructionConstants.MinRadius, request.Radius);
                    var radiusSq = radius * radius;
                    var halfExtents = math.max(new float3(DestructionConstants.MinColliderExtent), request.HalfExtents);
                    var invBoxRot = isBox ? math.inverse(math.normalizesafe(request.Rotation)) : quaternion.identity;

                    for (var i = 0; i < chunkCount; i++)
                    {
                        var chunk = chunks[i];
                        if (chunk.State != ChunkState.Attached)
                        {
                            continue;
                        }

                        var chunkWorldPos = clusterTransform.TransformPoint(nodes[i].LocalPosition);
                        var delta = chunkWorldPos - request.Center;
                        var distSq = math.lengthsq(delta);

                        float normalizedDistance;
                        if (isBox)
                        {
                            var localDelta = math.rotate(invBoxRot, delta);
                            var absLocal = math.abs(localDelta);
                            if (math.any(absLocal > halfExtents))
                            {
                                continue;
                            }

                            normalizedDistance = math.saturate(math.cmax(absLocal / halfExtents));
                        }
                        else
                        {
                            if (distSq > radiusSq)
                            {
                                continue;
                            }

                            normalizedDistance = math.saturate(math.sqrt(distSq) / radius);
                        }

                        var falloff =
                            request.FalloffExponent <= 0f
                                ? 1f
                                : math.pow(math.saturate(1f - normalizedDistance), request.FalloffExponent);
                        if (falloff <= 0f)
                        {
                            continue;
                        }

                        var direction =
                            distSq > DestructionConstants.DirectionEpsilonSq ? delta * math.rsqrt(distSq) : math.up();

                        chunk.AccumulatedStrain += strainAmount * falloff;
                        chunk.AccumulatedLinearImpulse += direction * (impulseStrength * falloff);
                        chunks[i] = chunk;
                        dirty = true;
                    }
                }

                if (dirty)
                {
                    cluster.IsDirty = 1;
                }
            }
        }
    }
}
