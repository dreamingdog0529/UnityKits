using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal struct SpatialEntry : IComparable<SpatialEntry>
    {
        public ulong CellHash;
        public int AgentIndex;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int CompareTo(SpatialEntry other)
        {
            var cmp = CellHash.CompareTo(other.CellHash);
            return cmp != 0 ? cmp : AgentIndex.CompareTo(other.AgentIndex);
        }
    }

    internal struct AvoidanceAgentState
    {
        public float3 Position;
        public float3 CurrentVelocity;
        public float3 PreferredVelocity;
        public float3 SurfaceNormal;
        public float Radius;
        public float Height;
        public float MaxSpeed;
        public float TimeHorizon;
        public float NeighborDistance;
        public int MaxNeighbors;
        public uint LayerMask;
        public uint AreaMask;
        public byte Priority;
        public LocomotionMode Mode;
        public AvoidanceQuality Quality;
        public byte Active;
    }

    internal static class SpatialHashHelper
    {
        private const int Offset = 1 << 20;
        private const ulong Mask21 = (1ul << 21) - 1ul;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 WorldToCell(float3 pos, float invCellSize) => (int3)math.floor(pos * invCellSize);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong PackCellKey(int3 cell)
        {
            var x = (ulong)(cell.x + Offset) & Mask21;
            var y = (ulong)(cell.y + Offset) & Mask21;
            var z = (ulong)(cell.z + Offset) & Mask21;
            return x | (y << 21) | (z << 42);
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct ComputeSpatialHashJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<AvoidanceAgentState> Agents;

        public float InvCellSize;

        [WriteOnly]
        public NativeArray<SpatialEntry> Entries;

        public void Execute(int index)
        {
            var agent = Agents[index];
            if (agent.Active == 0)
            {
                Entries[index] = new SpatialEntry { CellHash = ulong.MaxValue, AgentIndex = index };
                return;
            }

            var cell = SpatialHashHelper.WorldToCell(agent.Position, InvCellSize);
            Entries[index] = new SpatialEntry { CellHash = SpatialHashHelper.PackCellKey(cell), AgentIndex = index };
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BuildSpatialGridJob : IJob
    {
        [ReadOnly]
        public NativeArray<SpatialEntry> SortedEntries;

        [ReadOnly]
        public NativeArray<AvoidanceAgentState> Agents;

        public NativeParallelHashMap<ulong, int2> CellRanges;

        [WriteOnly]
        public NativeArray<AvoidanceAgentState> ReorderedAgents;

        [WriteOnly]
        public NativeArray<int> SortedToOriginal;

        public void Execute()
        {
            CellRanges.Clear();
            var count = SortedEntries.Length;
            if (count == 0)
            {
                return;
            }

            var i = 0;
            while (i < count)
            {
                var hash = SortedEntries[i].CellHash;
                if (hash == ulong.MaxValue)
                {
                    break;
                }

                var start = i;
                while (i < count && SortedEntries[i].CellHash == hash)
                {
                    var origIdx = SortedEntries[i].AgentIndex;
                    ReorderedAgents[i] = Agents[origIdx];
                    SortedToOriginal[i] = origIdx;
                    i++;
                }

                CellRanges.TryAdd(hash, new int2(start, i - start));
            }
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct SolveAvoidanceJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<AvoidanceAgentState> Agents;

        [ReadOnly]
        public NativeArray<AvoidanceAgentState> ReorderedAgents;

        [ReadOnly]
        public NativeArray<int> SortedToOriginal;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        public byte HasVolume;
        public byte EnableStaticBoundaryConstraints;
        public float DeltaTime;
        public float InvCellSize;
        public float StaticObstacleTimeHorizon;
        public float PriorityWeightScale;
        public float VelocitySmoothing;
        public byte HasFocusPosition;
        public float3 FocusPosition;
        public float LodTimeSliceDistSq;
        public float LodSeparationDistSq;
        public int TimeSliceInterval;
        public int FrameIndex;

        [NativeDisableParallelForRestriction]
        public NativeArray<float3> OutputVelocities;

        public void Execute(int index)
        {
            var agent = Agents[index];
            if (agent.Active == 0)
            {
                OutputVelocities[index] = float3.zero;
                return;
            }

            var prefVel = ClampSpeed(agent.PreferredVelocity, agent.MaxSpeed);
            if (agent.Quality == AvoidanceQuality.Disabled || agent.MaxSpeed <= 1e-4f)
            {
                OutputVelocities[index] = prefVel;
                return;
            }

            var effectiveQuality = ResolveEffectiveQuality(in agent);
            if (effectiveQuality == AvoidanceQuality.TimeSliced && TimeSliceInterval > 1)
            {
                if (((index + FrameIndex) % TimeSliceInterval) != 0)
                {
                    var prev = OutputVelocities[index];
                    var alpha = VelocitySmoothing > 0f ? math.saturate(VelocitySmoothing) : 1f;
                    OutputVelocities[index] = ClampSpeed(math.lerp(prev, prefVel, alpha), agent.MaxSpeed);
                    return;
                }
            }

            // Collect closest neighbors up to MaxNeighbors (capped at 24 for stack budget)
            var maxK = math.clamp(agent.MaxNeighbors, 1, 24);
            var neighborSortedIndices = new FixedList128Bytes<int>();
            var neighborDistSq = new FixedList128Bytes<float>();
            CollectNeighbors(index, in agent, maxK, ref neighborSortedIndices, ref neighborDistSq);

            if (effectiveQuality == AvoidanceQuality.SeparationOnly)
            {
                OutputVelocities[index] = SolveSeparationOnly(in agent, prefVel, in neighborSortedIndices);
                return;
            }

            if (agent.Mode == LocomotionMode.Air)
            {
                OutputVelocities[index] = SolveAir3DOrca(index, in agent, prefVel, in neighborSortedIndices);
                return;
            }

            OutputVelocities[index] = SolvePlanarOrca(index, in agent, prefVel, in neighborSortedIndices);
        }

        private AvoidanceQuality ResolveEffectiveQuality(in AvoidanceAgentState agent)
        {
            if (agent.Quality != AvoidanceQuality.FullOrca || HasFocusPosition == 0)
            {
                return agent.Quality;
            }

            var distSq = math.distancesq(agent.Position, FocusPosition);
            if (LodSeparationDistSq > 0f && distSq >= LodSeparationDistSq)
            {
                return AvoidanceQuality.SeparationOnly;
            }

            if (LodTimeSliceDistSq > 0f && distSq >= LodTimeSliceDistSq)
            {
                return AvoidanceQuality.TimeSliced;
            }

            return AvoidanceQuality.FullOrca;
        }

        private void CollectNeighbors(
            int selfOrigIndex,
            in AvoidanceAgentState self,
            int maxK,
            ref FixedList128Bytes<int> outSortedIndices,
            ref FixedList128Bytes<float> outDistSq
        )
        {
            var centerCell = SpatialHashHelper.WorldToCell(self.Position, InvCellSize);
            var cellRange = math.clamp((int)math.ceil(self.NeighborDistance * InvCellSize), 1, 3);
            var yRange = self.Mode == LocomotionMode.Ground ? 1 : cellRange;
            var maxDistSq = self.NeighborDistance * self.NeighborDistance;
            var worstIdx = -1;
            var worstDistSq = maxDistSq;

            for (var dz = -cellRange; dz <= cellRange; dz++)
            {
                for (var dy = -yRange; dy <= yRange; dy++)
                {
                    for (var dx = -cellRange; dx <= cellRange; dx++)
                    {
                        var key = SpatialHashHelper.PackCellKey(centerCell + new int3(dx, dy, dz));
                        if (!CellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (var si = range.x; si < end; si++)
                        {
                            if (SortedToOriginal[si] == selfOrigIndex)
                            {
                                continue;
                            }

                            var other = ReorderedAgents[si];
                            if ((self.LayerMask & other.LayerMask) == 0u)
                            {
                                continue;
                            }

                            var diff = other.Position - self.Position;
                            if (self.Mode == LocomotionMode.Ground)
                            {
                                if (math.abs(diff.y) > (self.Height + other.Height) * 0.5f)
                                {
                                    continue;
                                }

                                diff.y = 0f;
                            }

                            var dSq = math.lengthsq(diff);
                            if (dSq >= worstDistSq)
                            {
                                continue;
                            }

                            if (outSortedIndices.Length < maxK)
                            {
                                outSortedIndices.Add(si);
                                outDistSq.Add(dSq);
                                if (outSortedIndices.Length == maxK)
                                {
                                    FindWorst(in outDistSq, out worstIdx, out worstDistSq);
                                }
                            }
                            else
                            {
                                outSortedIndices[worstIdx] = si;
                                outDistSq[worstIdx] = dSq;
                                FindWorst(in outDistSq, out worstIdx, out worstDistSq);
                            }
                        }
                    }
                }
            }
        }

        private static void FindWorst(in FixedList128Bytes<float> distSqList, out int worstIdx, out float worstVal)
        {
            worstIdx = 0;
            worstVal = distSqList[0];
            for (var i = 1; i < distSqList.Length; i++)
            {
                if (distSqList[i] > worstVal)
                {
                    worstVal = distSqList[i];
                    worstIdx = i;
                }
            }
        }

        private float3 SolvePlanarOrca(
            int selfOrigIndex,
            in AvoidanceAgentState self,
            float3 prefVel3,
            in FixedList128Bytes<int> neighborSortedIndices
        )
        {
            float3 tangentU;
            float3 tangentV;
            if (self.Mode == LocomotionMode.Ground)
            {
                tangentU = new float3(1f, 0f, 0f);
                tangentV = new float3(0f, 0f, 1f);
            }
            else
            {
                OrcaMath.ComputeTangentBasis(self.SurfaceNormal, out tangentU, out tangentV);
            }

            var velA2 = new float2(math.dot(self.CurrentVelocity, tangentU), math.dot(self.CurrentVelocity, tangentV));
            var pref2 = new float2(math.dot(prefVel3, tangentU), math.dot(prefVel3, tangentV));
            // Deterministic symmetry-breaking perturbation (prevents exact N-fold ring deadlock while staying bit-deterministic)
            var prefLenSq = math.lengthsq(pref2);
            if (prefLenSq > 1e-4f)
            {
                var h = (uint)selfOrigIndex * 2654435761u ^ ((uint)FrameIndex * 2246822519u);
                h ^= h >> 16;
                var randUnit = (h & 0xFFFFu) * (1f / 65535f); // [0..1]
                var anglePerturb = (randUnit - 0.35f) * 0.08f; // slight right-hand preference + per-agent asymmetry
                var s = math.sin(anglePerturb);
                var c = math.cos(anglePerturb);
                var speedScale = 0.96f + 0.04f * (((h >> 16) & 0xFFu) * (1f / 255f));
                pref2 = new float2(pref2.x * c + pref2.y * s, -pref2.x * s + pref2.y * c) * speedScale;
            }

            var lines = new FixedList512Bytes<OrcaLine2D>();

            // 1. Static boundary constraints from VoxelVolumeReadOnly (walls, cliffs, forbidden areas)
            if (HasVolume != 0 && EnableStaticBoundaryConstraints != 0 && self.Mode == LocomotionMode.Ground)
            {
                AddGroundStaticBoundaryLines(in self, ref lines);
            }

            var numObstLines = lines.Length;
            var invTimeHorizon = 1f / math.max(0.1f, self.TimeHorizon);
            var invTimeStep = 1f / math.max(0.01f, DeltaTime);

            // 2. Agent-to-agent ORCA lines
            for (var i = 0; i < neighborSortedIndices.Length; i++)
            {
                if (lines.Length >= lines.Capacity)
                {
                    break;
                }

                var si = neighborSortedIndices[i];
                var other = ReorderedAgents[si];
                var otherOrigIndex = SortedToOriginal[si];

                var diff3 = other.Position - self.Position;
                var relPos2 = new float2(math.dot(diff3, tangentU), math.dot(diff3, tangentV));
                var velB2 = new float2(
                    math.dot(other.CurrentVelocity, tangentU),
                    math.dot(other.CurrentVelocity, tangentV)
                );
                var relVel2 = velA2 - velB2;
                var combinedRadius = self.Radius + other.Radius;
                var resp = OrcaMath.ComputeResponsibility(self.Priority, other.Priority, PriorityWeightScale);

                if (self.Mode == LocomotionMode.Surface && math.dot(self.SurfaceNormal, other.SurfaceNormal) < 0.5f)
                {
                    resp *= 0.5f;
                }

                var line = OrcaMath.CreateAgentOrcaLine2D(
                    relPos2,
                    relVel2,
                    velA2,
                    combinedRadius,
                    invTimeHorizon,
                    invTimeStep,
                    resp,
                    selfOrigIndex,
                    otherOrigIndex
                );
                lines.Add(line);
            }

            var safe2 = OrcaMath.SolveOrca2D(in lines, numObstLines, self.MaxSpeed, pref2);
            var result3 = tangentU * safe2.x + tangentV * safe2.y;
            if (self.Mode == LocomotionMode.Ground)
            {
                result3.y = prefVel3.y;
            }

            return result3;
        }

        private void AddGroundStaticBoundaryLines(in AvoidanceAgentState self, ref FixedList512Bytes<OrcaLine2D> lines)
        {
            var voxel = Volume.WorldToVoxel(self.Position);
            if (!Volume.IsVoxelInBounds(voxel))
            {
                return;
            }

            var voxelSize = Volume.VoxelSize;
            var halfVoxel = voxelSize * 0.5f;
            var invStaticHorizon = 1f / math.max(0.05f, StaticObstacleTimeHorizon);
            var voxelCenter = Volume.VoxelCenterToWorld(voxel);

            // Check 4 cardinal neighbors in XZ plane for walls, cliffs, or forbidden areas
            CheckGroundBoundaryNeighbor(
                in self,
                voxel,
                voxelCenter,
                new int3(1, 0, 0),
                new float2(-1f, 0f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
            CheckGroundBoundaryNeighbor(
                in self,
                voxel,
                voxelCenter,
                new int3(-1, 0, 0),
                new float2(1f, 0f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
            CheckGroundBoundaryNeighbor(
                in self,
                voxel,
                voxelCenter,
                new int3(0, 0, 1),
                new float2(0f, -1f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
            CheckGroundBoundaryNeighbor(
                in self,
                voxel,
                voxelCenter,
                new int3(0, 0, -1),
                new float2(0f, 1f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
        }

        private void CheckGroundBoundaryNeighbor(
            in AvoidanceAgentState self,
            int3 voxel,
            float3 voxelCenter,
            int3 dir,
            float2 outNormal2D,
            float halfVoxel,
            float invStaticHorizon,
            ref FixedList512Bytes<OrcaLine2D> lines
        )
        {
            if (lines.Length >= lines.Capacity)
            {
                return;
            }

            var neighbor = voxel + dir;
            var isBlocked = !Volume.IsVoxelInBounds(neighbor);
            if (!isBlocked)
            {
                var nCell = Volume.GetCell(neighbor);
                var areaDisallowed =
                    nCell.AreaId < AreaCostTable.AreaCount && (self.AreaMask & (1u << nCell.AreaId)) == 0u;
                var noFloor = nCell.IsEmpty && (nCell.SurfaceMask & VoxelCell.SurfaceNegY) == 0;
                // Allow stepping down 1 voxel before treating as cliff
                if (noFloor)
                {
                    var below = Volume.GetCell(neighbor + new int3(0, -1, 0));
                    if (below.IsEmpty && (below.SurfaceMask & VoxelCell.SurfaceNegY) != 0)
                    {
                        noFloor = false;
                    }
                }

                isBlocked = nCell.IsSolid || areaDisallowed || noFloor;
            }

            if (!isBlocked)
            {
                return;
            }

            // Distance from agent position to boundary face between voxel and neighbor
            var faceCoord = dir.x != 0 ? voxelCenter.x + dir.x * halfVoxel : voxelCenter.z + dir.z * halfVoxel;
            var agentCoord = dir.x != 0 ? self.Position.x : self.Position.z;
            var distToWall = dir.x != 0 ? (faceCoord - agentCoord) * dir.x : (faceCoord - agentCoord) * dir.z;
            var clearance = distToWall - self.Radius;

            if (clearance > self.MaxSpeed * StaticObstacleTimeHorizon + 0.25f)
            {
                return;
            }

            // Outward normal points away from wall into safe space
            lines.Add(
                new OrcaLine2D
                {
                    Point = outNormal2D * (-clearance * invStaticHorizon),
                    Direction = new float2(outNormal2D.y, -outNormal2D.x),
                }
            );
        }

        private float3 SolveAir3DOrca(
            int selfOrigIndex,
            in AvoidanceAgentState self,
            float3 prefVel,
            in FixedList128Bytes<int> neighborSortedIndices
        )
        {
            var invTimeHorizon = 1f / math.max(0.1f, self.TimeHorizon);
            var invTimeStep = 1f / math.max(0.01f, DeltaTime);
            var result = prefVel;
            // Subtle deterministic lateral bias for symmetric 3D head-on passing
            var prefLenSq = math.lengthsq(result);
            if (prefLenSq > 1e-4f)
            {
                var sideAxis =
                    math.abs(result.y) < 0.9f * math.sqrt(prefLenSq) ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                var lat = math.normalizesafe(math.cross(result, sideAxis), float3.zero);
                result = ClampSpeed(result + lat * (math.sqrt(prefLenSq) * 0.02f), self.MaxSpeed);
            }

            // Fixed-iteration 3D half-space projection ORCA: guaranteed O(K) bounded cost
            const int iterations = 4;
            for (var iter = 0; iter < iterations; iter++)
            {
                var changed = false;
                for (var i = 0; i < neighborSortedIndices.Length; i++)
                {
                    var si = neighborSortedIndices[i];
                    var other = ReorderedAgents[si];
                    var otherOrigIndex = SortedToOriginal[si];

                    var relPos = other.Position - self.Position;
                    var relVel = self.CurrentVelocity - other.CurrentVelocity;
                    var distSq = math.lengthsq(relPos);
                    var combR = self.Radius + other.Radius;
                    var combRSq = combR * combR;

                    float3 planeNormal;
                    float3 u;

                    if (distSq > combRSq)
                    {
                        var w = relVel - invTimeHorizon * relPos;
                        var wLenSq = math.lengthsq(w);
                        var dot = math.dot(w, relPos);

                        if (dot < 0f && dot * dot > combRSq * wLenSq)
                        {
                            var wLen = math.sqrt(wLenSq);
                            planeNormal = wLen > OrcaMath.Epsilon ? w / wLen : new float3(0f, 1f, 0f);
                            u = (combR * invTimeHorizon - wLen) * planeNormal;
                        }
                        else
                        {
                            var dist = math.sqrt(distSq);
                            var leg = math.sqrt(math.max(0f, distSq - combRSq));
                            var relDir = relPos / dist;
                            var perp = w - math.dot(w, relDir) * relDir;
                            var perpLen = math.length(perp);
                            float3 sideDir;
                            if (perpLen > 1e-4f)
                            {
                                sideDir = perp / perpLen;
                            }
                            else
                            {
                                // Consistent handedness tie-breaking: facing agents separate onto opposite sides
                                var refUp = math.abs(relDir.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                                sideDir = math.normalizesafe(math.cross(relDir, refUp), new float3(0f, 1f, 0f));
                            }

                            var cosAlpha = leg / dist;
                            var sinAlpha = combR / dist;
                            planeNormal = math.normalize(sideDir * cosAlpha - relDir * sinAlpha);
                            var proj = math.dot(relVel, planeNormal);
                            u = (-proj) * planeNormal;
                        }
                    }
                    else
                    {
                        var w = relVel - invTimeStep * relPos;
                        var wLen = math.length(w);
                        if (wLen > OrcaMath.Epsilon)
                        {
                            planeNormal = w / wLen;
                        }
                        else
                        {
                            var sign = selfOrigIndex < otherOrigIndex ? 1f : -1f;
                            planeNormal = new float3(0f, sign, 0f);
                        }

                        u = (combR * invTimeStep - wLen) * planeNormal;
                    }

                    var resp = OrcaMath.ComputeResponsibility(self.Priority, other.Priority, PriorityWeightScale);
                    var planePoint = self.CurrentVelocity + resp * u;
                    var violation = math.dot(planePoint - result, planeNormal);
                    if (violation > 0f)
                    {
                        result += violation * planeNormal;
                        changed = true;
                    }
                }

                // Static solid wall repulsion for Air when volume and static boundary constraints are enabled
                if (HasVolume != 0 && EnableStaticBoundaryConstraints != 0)
                {
                    var v = Volume.WorldToVoxel(self.Position);
                    if (Volume.IsVoxelInBounds(v))
                    {
                        var cell = Volume.GetCell(v);
                        if (cell.SurfaceMask != 0)
                        {
                            var wallNormal = TraversalRules.ComputeNormalFromMask(cell.SurfaceMask);
                            var towardWall = math.dot(result, wallNormal);
                            if (towardWall < 0f)
                            {
                                result -= towardWall * wallNormal;
                                changed = true;
                            }
                        }
                    }
                }

                result = ClampSpeed(result, self.MaxSpeed);
                if (!changed)
                {
                    break;
                }
            }

            return result;
        }

        private float3 SolveSeparationOnly(
            in AvoidanceAgentState self,
            float3 prefVel,
            in FixedList128Bytes<int> neighborSortedIndices
        )
        {
            var separation = float3.zero;
            for (var i = 0; i < neighborSortedIndices.Length; i++)
            {
                var other = ReorderedAgents[neighborSortedIndices[i]];
                var away = self.Position - other.Position;
                if (self.Mode == LocomotionMode.Ground)
                {
                    away.y = 0f;
                }

                var dist = math.length(away);
                var minDist = self.Radius + other.Radius;
                if (dist < minDist * 1.5f)
                {
                    var dir = dist > 1e-4f ? away / dist : new float3(1f, 0f, 0f);
                    var weight = (minDist * 1.5f - dist) / math.max(0.05f, minDist);
                    separation += dir * (weight * self.MaxSpeed);
                }
            }

            return ClampSpeed(prefVel + separation, self.MaxSpeed);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float3 ClampSpeed(float3 vel, float maxSpeed)
        {
            var lenSq = math.lengthsq(vel);
            var maxSq = maxSpeed * maxSpeed;
            return lenSq > maxSq && lenSq > 1e-8f ? vel * (maxSpeed * math.rsqrt(lenSq)) : vel;
        }
    }
}
