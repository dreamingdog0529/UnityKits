using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal struct PortalNode
    {
        public int Id;
        public int3 ChunkCoord;
        public int3 VoxelCoord;
        public LocomotionMode Mode;
        public byte FaceIndex;
        public byte Clearance;
        public byte AreaId;
        public bool Active;
    }

    internal struct PortalEdge
    {
        public int TargetPortalId;
        public float Cost;
        public bool IsInterChunk;
        public uint TouchedAreaMask;
        public float NonDefaultAreaRatio;
    }

    internal sealed class HpaPortalGraph : IDisposable
    {
        private static readonly int3[] FaceDirs =
        {
            new(1, 0, 0),
            new(-1, 0, 0),
            new(0, 1, 0),
            new(0, -1, 0),
            new(0, 0, 1),
            new(0, 0, -1),
        };

        private readonly List<PortalNode> _nodes = new();
        private readonly List<List<PortalEdge>> _adjacency = new();
        private readonly Queue<int> _freePortalIds = new();
        private readonly Dictionary<(int3 Chunk, LocomotionMode Mode), List<int>> _chunkPortals = new();
        private readonly Dictionary<(int3 Voxel, LocomotionMode Mode), int> _voxelToPortal = new();

        private readonly HashSet<int3> _affectedChunksScratch = new(32);
        private readonly HashSet<int> _goalPortalSetScratch = new(16);
        private readonly List<(int PortalId, float F)> _openScratch = new(64);
        private readonly Dictionary<int, float> _gScoreScratch = new(64);
        private readonly Dictionary<int, int> _parentScratch = new(64);
        private readonly HashSet<int> _closedScratch = new(64);
        private readonly int[] _componentIdsScratch = new int[VoxelGridCoord.VoxelsPerChunk];
        private readonly int[] _bfsQueueScratch = new int[VoxelGridCoord.VoxelsPerChunk];
        internal readonly HashSet<int3> ChannelScratch = new(32);

        public int PortalCount => _nodes.Count - _freePortalIds.Count;
        internal int AllocatedPortalSlots => _nodes.Count;

        public void Clear()
        {
            _nodes.Clear();
            _adjacency.Clear();
            _freePortalIds.Clear();
            _chunkPortals.Clear();
            _voxelToPortal.Clear();
        }

        public void RebuildAll(VoxelVolumeData volume)
        {
            Clear();
            var ro = volume.AsReadOnly();
            var minC = volume.MinChunk;
            var maxC = volume.MaxChunk;

            for (var cz = minC.z; cz <= maxC.z; cz++)
            {
                for (var cy = minC.y; cy <= maxC.y; cy++)
                {
                    for (var cx = minC.x; cx <= maxC.x; cx++)
                    {
                        var c = new int3(cx, cy, cz);
                        ExtractPortalsForChunk(in ro, c);
                    }
                }
            }

            ConnectInterChunkEdges(in ro);

            for (var cz = minC.z; cz <= maxC.z; cz++)
            {
                for (var cy = minC.y; cy <= maxC.y; cy++)
                {
                    for (var cx = minC.x; cx <= maxC.x; cx++)
                    {
                        var c = new int3(cx, cy, cz);
                        BuildIntraChunkEdges(in ro, c);
                    }
                }
            }
        }

        public void RebuildLocalChunks(VoxelVolumeData volume, IReadOnlyList<int3> dirtyChunks)
        {
            if (dirtyChunks.Count == 0)
            {
                return;
            }

            var affected = _affectedChunksScratch;
            affected.Clear();
            for (var i = 0; i < dirtyChunks.Count; i++)
            {
                var c = dirtyChunks[i];
                if (volume.IsChunkInBounds(c))
                {
                    affected.Add(c);
                }

                for (var f = 0; f < 6; f++)
                {
                    var n = c + FaceDirs[f];
                    if (volume.IsChunkInBounds(n))
                    {
                        affected.Add(n);
                    }
                }
            }

            // Deactivate existing portals in affected chunks
            foreach (var c in affected)
            {
                for (var m = 0; m < 3; m++)
                {
                    var mode = (LocomotionMode)m;
                    if (_chunkPortals.TryGetValue((c, mode), out var list))
                    {
                        for (var i = 0; i < list.Count; i++)
                        {
                            var id = list[i];
                            var node = _nodes[id];
                            if (node.Active)
                            {
                                node.Active = false;
                                _nodes[id] = node;
                                _voxelToPortal.Remove((node.VoxelCoord, mode));
                                _adjacency[id].Clear();
                                _freePortalIds.Enqueue(id);
                            }
                        }

                        list.Clear();
                    }
                }
            }

            // Prune edges pointing to deactivated portals
            for (var i = 0; i < _adjacency.Count; i++)
            {
                if (!_nodes[i].Active)
                {
                    continue;
                }

                var edges = _adjacency[i];
                for (var e = edges.Count - 1; e >= 0; e--)
                {
                    if (!_nodes[edges[e].TargetPortalId].Active)
                    {
                        edges.RemoveAt(e);
                    }
                }
            }

            var ro = volume.AsReadOnly();
            foreach (var c in affected)
            {
                ExtractPortalsForChunk(in ro, c);
            }

            // Reconnect inter-chunk edges for affected chunks
            foreach (var c in affected)
            {
                ConnectInterChunkEdgesForChunk(in ro, c);
                BuildIntraChunkEdges(in ro, c);
            }
        }

        public int GetChunkPortalCount(int3 chunkCoord, LocomotionMode mode) =>
            _chunkPortals.TryGetValue((chunkCoord, mode), out var list) ? list.Count : 0;

        public bool TryFindChannel(
            in VoxelVolumeReadOnly volume,
            int3 startVoxel,
            int3 goalVoxel,
            in AgentProfile profile,
            HashSet<int3> outChannelChunks
        )
        {
            outChannelChunks.Clear();
            var startChunk = VoxelMathUnity.VoxelToChunk(startVoxel);
            var goalChunk = VoxelMathUnity.VoxelToChunk(goalVoxel);
            outChannelChunks.Add(startChunk);
            outChannelChunks.Add(goalChunk);

            if (
                !_chunkPortals.TryGetValue((startChunk, profile.Mode), out var startPortals)
                || startPortals.Count == 0
                || !_chunkPortals.TryGetValue((goalChunk, profile.Mode), out var goalPortals)
                || goalPortals.Count == 0
            )
            {
                return false;
            }

            var reqClearance = TraversalRules.ComputeRequiredClearance(in profile, volume.VoxelSize);
            var hScale = DirectAStarSolver.ComputeHeuristicScale(volume.VoxelSize, in profile);
            var goalPortalSet = _goalPortalSetScratch;
            goalPortalSet.Clear();
            for (var i = 0; i < goalPortals.Count; i++)
            {
                var pid = goalPortals[i];
                var gNode = _nodes[pid];
                if (
                    gNode.Active
                    && profile.AllowsArea(gNode.AreaId)
                    && (profile.Mode != LocomotionMode.Air || gNode.Clearance >= reqClearance)
                )
                {
                    goalPortalSet.Add(pid);
                }
            }

            if (goalPortalSet.Count == 0)
            {
                return false;
            }

            var open = _openScratch;
            var gScore = _gScoreScratch;
            var parent = _parentScratch;
            var closed = _closedScratch;
            open.Clear();
            gScore.Clear();
            parent.Clear();
            closed.Clear();

            for (var i = 0; i < startPortals.Count; i++)
            {
                var pid = startPortals[i];
                var node = _nodes[pid];
                if (
                    !node.Active
                    || !profile.AllowsArea(node.AreaId)
                    || (profile.Mode == LocomotionMode.Air && node.Clearance < reqClearance)
                )
                {
                    continue;
                }

                var g =
                    math.length((float3)(node.VoxelCoord - startVoxel))
                    * volume.VoxelSize
                    * profile.GetAreaCostMultiplier(node.AreaId);
                var h = math.length((float3)(goalVoxel - node.VoxelCoord)) * hScale;
                gScore[pid] = g;
                parent[pid] = -1;
                open.Add((pid, g + h));
            }

            var reachedGoalPortal = -1;
            while (open.Count > 0)
            {
                var bestIdx = 0;
                for (var i = 1; i < open.Count; i++)
                {
                    if (open[i].F < open[bestIdx].F)
                    {
                        bestIdx = i;
                    }
                }

                var current = open[bestIdx].PortalId;
                var lastIdx = open.Count - 1;
                open[bestIdx] = open[lastIdx];
                open.RemoveAt(lastIdx);
                if (!closed.Add(current))
                {
                    continue;
                }

                if (goalPortalSet.Contains(current))
                {
                    reachedGoalPortal = current;
                    break;
                }

                var currG = gScore[current];
                var edges = _adjacency[current];
                for (var e = 0; e < edges.Count; e++)
                {
                    var edge = edges[e];
                    var nextId = edge.TargetPortalId;
                    if (closed.Contains(nextId))
                    {
                        continue;
                    }

                    var nextNode = _nodes[nextId];
                    if (
                        !nextNode.Active
                        || !profile.AllowsArea(nextNode.AreaId)
                        || (profile.Mode == LocomotionMode.Air && nextNode.Clearance < reqClearance)
                    )
                    {
                        continue;
                    }

                    var edgeCost = EvaluateEdgeCost(in edge, in profile);
                    if (float.IsInfinity(edgeCost))
                    {
                        continue;
                    }

                    var tentativeG = currG + edgeCost;
                    if (!gScore.TryGetValue(nextId, out var prevG) || tentativeG < prevG)
                    {
                        gScore[nextId] = tentativeG;
                        parent[nextId] = current;
                        var h = math.length((float3)(goalVoxel - nextNode.VoxelCoord)) * hScale;
                        open.Add((nextId, tentativeG + h));
                    }
                }
            }

            if (reachedGoalPortal < 0)
            {
                return false;
            }

            var cursor = reachedGoalPortal;
            while (cursor >= 0)
            {
                outChannelChunks.Add(_nodes[cursor].ChunkCoord);
                cursor = parent.TryGetValue(cursor, out var p) ? p : -1;
            }

            return true;
        }

        private void ExtractPortalsForChunk(in VoxelVolumeReadOnly ro, int3 chunkCoord)
        {
            var chunkOrigin = chunkCoord * VoxelGridCoord.ChunkSize;
            var groundProfile = AgentProfile.Ground(radius: 0.1f, height: ro.VoxelSize);
            var surfaceProfile = AgentProfile.Surface(radius: 0.1f);
            var airProfile = AgentProfile.Air(radius: 0.1f, preferredWallClearance: 0f);

            for (byte f = 0; f < 6; f++)
            {
                var dir = FaceDirs[f];
                var neighborChunk = chunkCoord + dir;
                if (!ro.IsChunkInBounds(neighborChunk))
                {
                    continue;
                }

                ExtractFacePortals(in ro, chunkCoord, chunkOrigin, f, dir, in groundProfile);
                ExtractFacePortals(in ro, chunkCoord, chunkOrigin, f, dir, in surfaceProfile);
                ExtractFacePortals(in ro, chunkCoord, chunkOrigin, f, dir, in airProfile);
            }
        }

        private void ExtractFacePortals(
            in VoxelVolumeReadOnly ro,
            int3 chunkCoord,
            int3 chunkOrigin,
            byte faceIndex,
            int3 dir,
            in AgentProfile profile
        )
        {
            var passable = new bool[256];
            var visited = new bool[256];

            for (var v = 0; v < 16; v++)
            {
                for (var u = 0; u < 16; u++)
                {
                    var local = FaceUVToLocal(faceIndex, u, v);
                    var voxel = chunkOrigin + local;
                    var neighbor = voxel + dir;
                    if (
                        TraversalRules.IsPassable(in ro, voxel, in profile)
                        && TraversalRules.IsPassable(in ro, neighbor, in profile)
                    )
                    {
                        passable[v * 16 + u] = true;
                    }
                }
            }

            var queue = new Queue<int>(32);
            var component = new List<int2>(32);

            for (var idx = 0; idx < 256; idx++)
            {
                if (!passable[idx] || visited[idx])
                {
                    continue;
                }

                component.Clear();
                visited[idx] = true;
                queue.Enqueue(idx);

                while (queue.Count > 0)
                {
                    var curr = queue.Dequeue();
                    var cu = curr & 15;
                    var cv = curr >> 4;
                    component.Add(new int2(cu, cv));

                    TryEnqueueFace(cu + 1, cv, passable, visited, queue);
                    TryEnqueueFace(cu - 1, cv, passable, visited, queue);
                    TryEnqueueFace(cu, cv + 1, passable, visited, queue);
                    TryEnqueueFace(cu, cv - 1, passable, visited, queue);
                }

                // Pick representative cell closest to component centroid
                var sum = float2.zero;
                for (var i = 0; i < component.Count; i++)
                {
                    sum += component[i];
                }

                var center = sum / component.Count;
                var bestUv = component[0];
                var bestDist = float.MaxValue;
                byte maxClearance = 0;
                for (var i = 0; i < component.Count; i++)
                {
                    var uv = component[i];
                    var cell = ro.GetCell(chunkOrigin + FaceUVToLocal(faceIndex, uv.x, uv.y));
                    if (cell.Clearance > maxClearance)
                    {
                        maxClearance = cell.Clearance;
                    }

                    var d = math.distancesq(center, uv);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestUv = uv;
                    }
                }

                var repVoxel = chunkOrigin + FaceUVToLocal(faceIndex, bestUv.x, bestUv.y);
                var repAreaId = ro.GetCell(repVoxel).AreaId;
                AddPortal(chunkCoord, repVoxel, profile.Mode, faceIndex, maxClearance, repAreaId);
            }
        }

        private void AddPortal(
            int3 chunkCoord,
            int3 voxelCoord,
            LocomotionMode mode,
            byte faceIndex,
            byte clearance,
            byte areaId
        )
        {
            if (_voxelToPortal.ContainsKey((voxelCoord, mode)))
            {
                return;
            }

            int id;
            var newNode = new PortalNode
            {
                Id = 0,
                ChunkCoord = chunkCoord,
                VoxelCoord = voxelCoord,
                Mode = mode,
                FaceIndex = faceIndex,
                Clearance = clearance,
                AreaId = areaId,
                Active = true,
            };

            if (_freePortalIds.Count > 0)
            {
                id = _freePortalIds.Dequeue();
                newNode.Id = id;
                _nodes[id] = newNode;
                _adjacency[id].Clear();
            }
            else
            {
                id = _nodes.Count;
                newNode.Id = id;
                _nodes.Add(newNode);
                _adjacency.Add(new List<PortalEdge>(8));
            }

            _voxelToPortal[(voxelCoord, mode)] = id;

            if (!_chunkPortals.TryGetValue((chunkCoord, mode), out var list))
            {
                list = new List<int>(8);
                _chunkPortals[(chunkCoord, mode)] = list;
            }

            list.Add(id);
        }

        private void ConnectInterChunkEdges(in VoxelVolumeReadOnly ro)
        {
            for (var i = 0; i < _nodes.Count; i++)
            {
                var node = _nodes[i];
                if (!node.Active)
                {
                    continue;
                }

                ConnectInterChunkEdgeForPortal(in ro, in node);
            }
        }

        private void ConnectInterChunkEdgesForChunk(in VoxelVolumeReadOnly ro, int3 chunkCoord)
        {
            for (var m = 0; m < 3; m++)
            {
                var mode = (LocomotionMode)m;
                if (!_chunkPortals.TryGetValue((chunkCoord, mode), out var list))
                {
                    continue;
                }

                for (var i = 0; i < list.Count; i++)
                {
                    var node = _nodes[list[i]];
                    if (!node.Active)
                    {
                        continue;
                    }

                    ConnectInterChunkEdgeForPortal(in ro, in node);
                }
            }
        }

        private void ConnectInterChunkEdgeForPortal(in VoxelVolumeReadOnly ro, in PortalNode node)
        {
            var neighborVoxel = node.VoxelCoord + FaceDirs[node.FaceIndex];
            if (_voxelToPortal.TryGetValue((neighborVoxel, node.Mode), out var targetId))
            {
                var targetNode = _nodes[targetId];
                SampleEdgeAreas(
                    in ro,
                    node.VoxelCoord,
                    targetNode.VoxelCoord,
                    out var areaMask,
                    out var nonDefaultRatio
                );
                AddUndirectedEdge(node.Id, targetId, ro.VoxelSize, isInterChunk: true, areaMask, nonDefaultRatio);
            }
            else
            {
                // Fallback: connect to nearest active portal on opposite face in neighbor chunk
                var neighborChunk = node.ChunkCoord + FaceDirs[node.FaceIndex];
                if (_chunkPortals.TryGetValue((neighborChunk, node.Mode), out var nList) && nList.Count > 0)
                {
                    var bestId = -1;
                    var bestDist = float.MaxValue;
                    for (var k = 0; k < nList.Count; k++)
                    {
                        var cand = _nodes[nList[k]];
                        if (!cand.Active)
                        {
                            continue;
                        }

                        var d = math.length((float3)(cand.VoxelCoord - node.VoxelCoord));
                        if (d <= 8f && d < bestDist)
                        {
                            bestDist = d;
                            bestId = cand.Id;
                        }
                    }

                    if (bestId >= 0)
                    {
                        var bestNode = _nodes[bestId];
                        SampleEdgeAreas(
                            in ro,
                            node.VoxelCoord,
                            bestNode.VoxelCoord,
                            out var areaMask,
                            out var nonDefaultRatio
                        );
                        AddUndirectedEdge(
                            node.Id,
                            bestId,
                            bestDist * ro.VoxelSize,
                            isInterChunk: true,
                            areaMask,
                            nonDefaultRatio
                        );
                    }
                }
            }
        }

        private void BuildIntraChunkEdges(in VoxelVolumeReadOnly ro, int3 chunkCoord)
        {
            var chunkOrigin = chunkCoord * VoxelGridCoord.ChunkSize;
            for (var m = 0; m < 3; m++)
            {
                var mode = (LocomotionMode)m;
                if (!_chunkPortals.TryGetValue((chunkCoord, mode), out var portals) || portals.Count < 2)
                {
                    continue;
                }

                Array.Clear(_componentIdsScratch, 0, _componentIdsScratch.Length);
                var baseProfile = mode switch
                {
                    LocomotionMode.Ground => AgentProfile.Ground(radius: 0.1f, height: ro.VoxelSize),
                    LocomotionMode.Surface => AgentProfile.Surface(radius: 0.1f),
                    _ => AgentProfile.Air(radius: 0.1f, preferredWallClearance: 0f),
                };

                var nextCompId = 0;
                for (var i = 0; i < portals.Count; i++)
                {
                    var p = _nodes[portals[i]];
                    if (!p.Active)
                    {
                        continue;
                    }

                    var local = p.VoxelCoord - chunkOrigin;
                    if (!IsLocalInChunk(local))
                    {
                        continue;
                    }

                    var flat = LocalToFlat(local);
                    if (_componentIdsScratch[flat] == 0)
                    {
                        FloodFillChunkComponent(in ro, chunkOrigin, local, in baseProfile, ++nextCompId);
                    }
                }

                // Connect pairs of active portals within the same chunk only if they share a connected component.
                for (var i = 0; i < portals.Count; i++)
                {
                    var a = _nodes[portals[i]];
                    if (!a.Active)
                    {
                        continue;
                    }

                    var localA = a.VoxelCoord - chunkOrigin;
                    if (!IsLocalInChunk(localA))
                    {
                        continue;
                    }

                    var compA = _componentIdsScratch[LocalToFlat(localA)];
                    if (compA == 0)
                    {
                        continue;
                    }

                    for (var j = i + 1; j < portals.Count; j++)
                    {
                        var b = _nodes[portals[j]];
                        if (!b.Active)
                        {
                            continue;
                        }

                        var localB = b.VoxelCoord - chunkOrigin;
                        if (!IsLocalInChunk(localB) || _componentIdsScratch[LocalToFlat(localB)] != compA)
                        {
                            continue;
                        }

                        var dist = math.max(1f, math.length((float3)(b.VoxelCoord - a.VoxelCoord))) * ro.VoxelSize;
                        SampleEdgeAreas(in ro, a.VoxelCoord, b.VoxelCoord, out var areaMask, out var nonDefaultRatio);
                        AddUndirectedEdge(a.Id, b.Id, dist, isInterChunk: false, areaMask, nonDefaultRatio);
                    }
                }
            }
        }

        private void FloodFillChunkComponent(
            in VoxelVolumeReadOnly ro,
            int3 chunkOrigin,
            int3 startLocal,
            in AgentProfile profile,
            int compId
        )
        {
            var startFlat = LocalToFlat(startLocal);
            _componentIdsScratch[startFlat] = compId;
            var head = 0;
            var tail = 0;
            _bfsQueueScratch[tail++] = startFlat;

            while (head < tail)
            {
                var currFlat = _bfsQueueScratch[head++];
                var lx = currFlat & 15;
                var ly = (currFlat >> 4) & 15;
                var lz = (currFlat >> 8) & 15;
                var currLocal = new int3(lx, ly, lz);
                var currVoxel = chunkOrigin + currLocal;

                switch (profile.Mode)
                {
                    case LocomotionMode.Air:
                        for (var f = 0; f < 6; f++)
                        {
                            var nextLocal = currLocal + FaceDirs[f];
                            if (!IsLocalInChunk(nextLocal))
                            {
                                continue;
                            }

                            var nextFlat = LocalToFlat(nextLocal);
                            if (_componentIdsScratch[nextFlat] != 0)
                            {
                                continue;
                            }

                            var nextCell = ro.GetCell(chunkOrigin + nextLocal);
                            if (TraversalRules.IsAirPassable(in nextCell, in profile, ro.VoxelSize))
                            {
                                _componentIdsScratch[nextFlat] = compId;
                                _bfsQueueScratch[tail++] = nextFlat;
                            }
                        }

                        break;

                    case LocomotionMode.Ground:
                        for (var dz = -1; dz <= 1; dz++)
                        {
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0)
                                {
                                    continue;
                                }

                                if (
                                    !TraversalRules.TryFindGroundNeighbor(
                                        in ro,
                                        currVoxel,
                                        dx,
                                        dz,
                                        in profile,
                                        out var nextVoxel,
                                        out _
                                    )
                                )
                                {
                                    continue;
                                }

                                var nextLocal = nextVoxel - chunkOrigin;
                                if (!IsLocalInChunk(nextLocal))
                                {
                                    continue;
                                }

                                var nextFlat = LocalToFlat(nextLocal);
                                if (_componentIdsScratch[nextFlat] == 0)
                                {
                                    _componentIdsScratch[nextFlat] = compId;
                                    _bfsQueueScratch[tail++] = nextFlat;
                                }
                            }
                        }

                        break;

                    case LocomotionMode.Surface:
                    {
                        var fromCell = ro.GetCell(currVoxel);
                        for (var dz = -1; dz <= 1; dz++)
                        {
                            for (var dy = -1; dy <= 1; dy++)
                            {
                                for (var dx = -1; dx <= 1; dx++)
                                {
                                    var manhattan = math.abs(dx) + math.abs(dy) + math.abs(dz);
                                    if (manhattan == 0 || manhattan == 3)
                                    {
                                        continue;
                                    }

                                    var delta = new int3(dx, dy, dz);
                                    var nextLocal = currLocal + delta;
                                    if (!IsLocalInChunk(nextLocal))
                                    {
                                        continue;
                                    }

                                    var nextFlat = LocalToFlat(nextLocal);
                                    if (_componentIdsScratch[nextFlat] != 0)
                                    {
                                        continue;
                                    }

                                    if (
                                        TraversalRules.CanStepSurface(
                                            in ro,
                                            currVoxel,
                                            in fromCell,
                                            delta,
                                            in profile,
                                            out _
                                        )
                                    )
                                    {
                                        _componentIdsScratch[nextFlat] = compId;
                                        _bfsQueueScratch[tail++] = nextFlat;
                                    }
                                }
                            }
                        }

                        break;
                    }
                }
            }
        }

        private static bool IsLocalInChunk(int3 local) =>
            (uint)local.x < VoxelGridCoord.ChunkSize
            && (uint)local.y < VoxelGridCoord.ChunkSize
            && (uint)local.z < VoxelGridCoord.ChunkSize;

        private static int LocalToFlat(int3 local) => (local.z << 8) | (local.y << 4) | local.x;

        private static void SampleEdgeAreas(
            in VoxelVolumeReadOnly ro,
            int3 fromVoxel,
            int3 toVoxel,
            out uint areaMask,
            out float nonDefaultRatio
        )
        {
            areaMask = 0u;
            var delta = toVoxel - fromVoxel;
            var steps = math.max(1, math.max(math.abs(delta.x), math.max(math.abs(delta.y), math.abs(delta.z))));
            var nonDefaultCount = 0;
            var totalSamples = steps + 1;

            for (var i = 0; i <= steps; i++)
            {
                var t = i / (float)steps;
                var v = new int3(
                    (int)math.round(math.lerp(fromVoxel.x, toVoxel.x, t)),
                    (int)math.round(math.lerp(fromVoxel.y, toVoxel.y, t)),
                    (int)math.round(math.lerp(fromVoxel.z, toVoxel.z, t))
                );
                var areaId = ro.GetCell(v).AreaId;
                if (areaId < AreaCostTable.AreaCount)
                {
                    areaMask |= 1u << areaId;
                }

                if (areaId != 0)
                {
                    nonDefaultCount++;
                }
            }

            nonDefaultRatio = nonDefaultCount / (float)totalSamples;
        }

        private static float EvaluateEdgeCost(in PortalEdge edge, in AgentProfile profile)
        {
            var defaultAreaRatio = 1f - edge.NonDefaultAreaRatio;
            if ((profile.AreaMask & 1u) == 0u && defaultAreaRatio > 0f)
            {
                return float.PositiveInfinity;
            }

            var forbiddenMask = edge.TouchedAreaMask & ~profile.AreaMask;
            if (forbiddenMask != 0u && edge.NonDefaultAreaRatio >= 0.95f)
            {
                return float.PositiveInfinity;
            }

            var effectiveCost = edge.Cost;
            if (forbiddenMask != 0u)
            {
                effectiveCost *= 100f;
            }

            var allowedMask = edge.TouchedAreaMask & profile.AreaMask;
            var nonDefaultMask = allowedMask & ~1u;
            if (nonDefaultMask != 0u)
            {
                var maxMult = profile.AreaCosts.GetMaxMultiplierInMask(nonDefaultMask);
                effectiveCost *= math.lerp(1f, maxMult, math.max(0.25f, edge.NonDefaultAreaRatio));
            }

            return effectiveCost;
        }

        private void AddUndirectedEdge(
            int a,
            int b,
            float cost,
            bool isInterChunk,
            uint touchedAreaMask = 1u,
            float nonDefaultAreaRatio = 0f
        )
        {
            AddDirectedEdge(a, b, cost, isInterChunk, touchedAreaMask, nonDefaultAreaRatio);
            AddDirectedEdge(b, a, cost, isInterChunk, touchedAreaMask, nonDefaultAreaRatio);
        }

        private void AddDirectedEdge(
            int from,
            int to,
            float cost,
            bool isInterChunk,
            uint touchedAreaMask,
            float nonDefaultAreaRatio
        )
        {
            var edges = _adjacency[from];
            for (var i = 0; i < edges.Count; i++)
            {
                if (edges[i].TargetPortalId == to)
                {
                    return;
                }
            }

            edges.Add(
                new PortalEdge
                {
                    TargetPortalId = to,
                    Cost = cost,
                    IsInterChunk = isInterChunk,
                    TouchedAreaMask = touchedAreaMask,
                    NonDefaultAreaRatio = nonDefaultAreaRatio,
                }
            );
        }

        private static void TryEnqueueFace(int u, int v, bool[] passable, bool[] visited, Queue<int> queue)
        {
            if (u < 0 || u >= 16 || v < 0 || v >= 16)
            {
                return;
            }

            var idx = v * 16 + u;
            if (passable[idx] && !visited[idx])
            {
                visited[idx] = true;
                queue.Enqueue(idx);
            }
        }

        private static int3 FaceUVToLocal(byte faceIndex, int u, int v) =>
            faceIndex switch
            {
                0 => new int3(15, u, v), // +X
                1 => new int3(0, u, v), // -X
                2 => new int3(u, 15, v), // +Y
                3 => new int3(u, 0, v), // -Y
                4 => new int3(u, v, 15), // +Z
                _ => new int3(u, v, 0), // -Z
            };

        public void Dispose() => Clear();
    }
}
