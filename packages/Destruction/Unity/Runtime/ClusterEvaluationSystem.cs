using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Destruction
{
    [BurstCompile]
    [UpdateInGroup(typeof(DestructionSystemGroup))]
    [UpdateAfter(typeof(CollisionDamageSystem))]
    public partial struct ClusterEvaluationSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<DestructibleCluster>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new EvaluateClusterJob().ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct EvaluateClusterJob : IJobEntity
        {
            private void Execute(
                ref DestructibleCluster cluster,
                DynamicBuffer<ClusterChunkElement> chunks,
                DynamicBuffer<ActiveEdgeElement> activeEdges
            )
            {
                if (cluster.IsDirty == 0)
                {
                    return;
                }

                if (!cluster.Graph.IsCreated)
                {
                    cluster.IsDirty = 0;
                    return;
                }

                EvaluateCluster(ref cluster.Graph.Value, cluster.IgnoreAnchors, chunks, activeEdges);
                cluster.IsDirty = 0;
            }
        }

        private static void EvaluateCluster(
            ref DestructibleGraphBlob graph,
            byte ignoreAnchors,
            DynamicBuffer<ClusterChunkElement> chunks,
            DynamicBuffer<ActiveEdgeElement> activeEdges
        )
        {
            ref var nodes = ref graph.Nodes;
            ref var edges = ref graph.Edges;
            var nodeCount = math.min(chunks.Length, nodes.Length);
            var edgeCount = math.min(activeEdges.Length, edges.Length);

            if (nodeCount == 0)
            {
                return;
            }

            for (var e = 0; e < edgeCount; e++)
            {
                if (activeEdges[e].IsActive == 0)
                {
                    continue;
                }

                ref var edge = ref edges[e];
                var a = edge.ChunkA;
                var b = edge.ChunkB;

                if (a < 0 || a >= nodeCount || b < 0 || b >= nodeCount)
                {
                    activeEdges[e] = new ActiveEdgeElement { IsActive = 0 };
                    continue;
                }

                var chunkA = chunks[a];
                var chunkB = chunks[b];
                var shouldBreak =
                    chunkA.State != ChunkState.Attached
                    || chunkB.State != ChunkState.Attached
                    || chunkA.AccumulatedStrain >= nodes[a].StrainThreshold
                    || chunkB.AccumulatedStrain >= nodes[b].StrainThreshold
                    || math.max(chunkA.AccumulatedStrain, chunkB.AccumulatedStrain) >= edge.ConnectionStrength;

                if (shouldBreak)
                {
                    activeEdges[e] = new ActiveEdgeElement { IsActive = 0 };
                }
            }

            var degrees = new NativeArray<int>(nodeCount, Allocator.Temp);
            var offsets = new NativeArray<int>(nodeCount + 1, Allocator.Temp);
            var cursor = new NativeArray<int>(nodeCount, Allocator.Temp);
            var queue = new NativeArray<int>(nodeCount, Allocator.Temp);

            try
            {
                for (var e = 0; e < edgeCount; e++)
                {
                    if (activeEdges[e].IsActive == 0)
                    {
                        continue;
                    }

                    ref var edge = ref edges[e];
                    var a = edge.ChunkA;
                    var b = edge.ChunkB;
                    if (chunks[a].State == ChunkState.Attached && chunks[b].State == ChunkState.Attached)
                    {
                        degrees[a]++;
                        degrees[b]++;
                    }
                }

                for (var i = 0; i < nodeCount; i++)
                {
                    offsets[i + 1] = offsets[i] + degrees[i];
                    cursor[i] = offsets[i];
                }

                var neighbors = new NativeArray<int>(
                    math.max(offsets[nodeCount], 1),
                    Allocator.Temp,
                    NativeArrayOptions.UninitializedMemory
                );
                try
                {
                    for (var e = 0; e < edgeCount; e++)
                    {
                        if (activeEdges[e].IsActive == 0)
                        {
                            continue;
                        }

                        ref var edge = ref edges[e];
                        var a = edge.ChunkA;
                        var b = edge.ChunkB;
                        if (chunks[a].State == ChunkState.Attached && chunks[b].State == ChunkState.Attached)
                        {
                            neighbors[cursor[a]++] = b;
                            neighbors[cursor[b]++] = a;
                        }
                    }

                    var hasDefinedAnchor = false;
                    if (ignoreAnchors == 0)
                    {
                        for (var i = 0; i < nodeCount; i++)
                        {
                            if (nodes[i].IsAnchor != 0)
                            {
                                hasDefinedAnchor = true;
                                break;
                            }
                        }
                    }

                    if (hasDefinedAnchor)
                    {
                        EvaluateWithAnchors(ref nodes, chunks, offsets, neighbors, queue, nodeCount);
                    }
                    else
                    {
                        EvaluateWithoutAnchors(ref nodes, chunks, offsets, neighbors, queue, nodeCount);
                    }

                    AssignDetachmentGroups(chunks, offsets, neighbors, queue, nodeCount);
                }
                finally
                {
                    neighbors.Dispose();
                }
            }
            finally
            {
                degrees.Dispose();
                offsets.Dispose();
                cursor.Dispose();
                queue.Dispose();
            }
        }

        private static void EvaluateWithAnchors(
            ref BlobArray<ChunkNode> nodes,
            DynamicBuffer<ClusterChunkElement> chunks,
            NativeArray<int> offsets,
            NativeArray<int> neighbors,
            NativeArray<int> queue,
            int nodeCount
        )
        {
            var visited = new NativeArray<byte>(nodeCount, Allocator.Temp);
            try
            {
                var head = 0;
                var tail = 0;

                for (var i = 0; i < nodeCount; i++)
                {
                    var chunk = chunks[i];
                    if (
                        chunk.State == ChunkState.Attached
                        && nodes[i].IsAnchor != 0
                        && chunk.AccumulatedStrain < nodes[i].StrainThreshold
                    )
                    {
                        visited[i] = 1;
                        queue[tail++] = i;
                    }
                }

                while (head < tail)
                {
                    var current = queue[head++];
                    var start = offsets[current];
                    var end = offsets[current + 1];

                    for (var idx = start; idx < end; idx++)
                    {
                        var next = neighbors[idx];
                        if (visited[next] == 0 && chunks[next].State == ChunkState.Attached)
                        {
                            visited[next] = 1;
                            queue[tail++] = next;
                        }
                    }
                }

                for (var i = 0; i < nodeCount; i++)
                {
                    var chunk = chunks[i];
                    if (chunk.State == ChunkState.Attached && visited[i] == 0)
                    {
                        chunk.State = ChunkState.PendingDetach;
                        chunks[i] = chunk;
                    }
                }
            }
            finally
            {
                visited.Dispose();
            }
        }

        private static void EvaluateWithoutAnchors(
            ref BlobArray<ChunkNode> nodes,
            DynamicBuffer<ClusterChunkElement> chunks,
            NativeArray<int> offsets,
            NativeArray<int> neighbors,
            NativeArray<int> queue,
            int nodeCount
        )
        {
            var componentIds = new NativeArray<int>(nodeCount, Allocator.Temp);
            try
            {
                for (var i = 0; i < nodeCount; i++)
                {
                    componentIds[i] = -1;
                }

                var nextComponentId = 0;
                var bestComponentId = -1;
                var bestSize = 0;
                var bestMinIndex = int.MaxValue;

                for (var i = 0; i < nodeCount; i++)
                {
                    var startChunk = chunks[i];
                    if (
                        startChunk.State != ChunkState.Attached
                        || startChunk.AccumulatedStrain >= nodes[i].StrainThreshold
                        || componentIds[i] != -1
                    )
                    {
                        continue;
                    }

                    var componentId = nextComponentId++;
                    var head = 0;
                    var tail = 0;
                    var minIndex = i;

                    componentIds[i] = componentId;
                    queue[tail++] = i;

                    while (head < tail)
                    {
                        var current = queue[head++];
                        if (current < minIndex)
                        {
                            minIndex = current;
                        }

                        var start = offsets[current];
                        var end = offsets[current + 1];
                        for (var idx = start; idx < end; idx++)
                        {
                            var next = neighbors[idx];
                            if (
                                componentIds[next] == -1
                                && chunks[next].State == ChunkState.Attached
                                && chunks[next].AccumulatedStrain < nodes[next].StrainThreshold
                            )
                            {
                                componentIds[next] = componentId;
                                queue[tail++] = next;
                            }
                        }
                    }

                    var size = tail;
                    if (size > bestSize || (size == bestSize && minIndex < bestMinIndex))
                    {
                        bestSize = size;
                        bestMinIndex = minIndex;
                        bestComponentId = componentId;
                    }
                }

                for (var i = 0; i < nodeCount; i++)
                {
                    var chunk = chunks[i];
                    if (chunk.State != ChunkState.Attached)
                    {
                        continue;
                    }

                    if (bestComponentId == -1 || componentIds[i] != bestComponentId)
                    {
                        chunk.State = ChunkState.PendingDetach;
                        chunks[i] = chunk;
                    }
                }
            }
            finally
            {
                componentIds.Dispose();
            }
        }

        private static void AssignDetachmentGroups(
            DynamicBuffer<ClusterChunkElement> chunks,
            NativeArray<int> offsets,
            NativeArray<int> neighbors,
            NativeArray<int> queue,
            int nodeCount
        )
        {
            for (var i = 0; i < chunks.Length; i++)
            {
                var chunk = chunks[i];
                if (chunk.DetachmentGroupId != DestructionConstants.UnassignedDetachmentGroupId)
                {
                    chunk.DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId;
                    chunks[i] = chunk;
                }
            }

            var nextGroupId = DestructionConstants.FirstDetachmentGroupId;
            for (var i = 0; i < nodeCount; i++)
            {
                var chunk = chunks[i];
                if (
                    chunk.State != ChunkState.PendingDetach
                    || chunk.DetachmentGroupId != DestructionConstants.UnassignedDetachmentGroupId
                )
                {
                    continue;
                }

                var groupId = nextGroupId++;
                var head = 0;
                var tail = 0;

                chunk.DetachmentGroupId = groupId;
                chunks[i] = chunk;
                queue[tail++] = i;

                while (head < tail)
                {
                    var current = queue[head++];
                    var start = offsets[current];
                    var end = offsets[current + 1];
                    for (var idx = start; idx < end; idx++)
                    {
                        var next = neighbors[idx];
                        var nextChunk = chunks[next];
                        if (
                            nextChunk.State == ChunkState.PendingDetach
                            && nextChunk.DetachmentGroupId == DestructionConstants.UnassignedDetachmentGroupId
                        )
                        {
                            nextChunk.DetachmentGroupId = groupId;
                            chunks[next] = nextChunk;
                            queue[tail++] = next;
                        }
                    }
                }
            }
        }
    }
}
