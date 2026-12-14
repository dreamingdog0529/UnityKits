using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Crowd.Surface;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Avoidance
{
    internal static class CrowdAvoidanceConstants
    {
        public const float DefaultTimeHorizon = 1.5f;
        public const float DefaultStaticObstacleTimeHorizon = 0.6f;
        public const float DefaultPriorityWeightScale = 0.5f;
        public const float GroundNeighborDistance = 3.5f;
        public const float SurfaceNeighborDistanceSq = 6.25f;
        public const float SurfaceSoftRepulsionStiffness = 1.65f;
        public const float SurfaceSoftRepulsionRangeScale = 1.35f;
        public const float SurfaceSoftRepulsionLateralRatio = 0.35f;
        public const float LowAltitudeGroundQueryBandMeters = 2.5f;
        public const float AirNeighborDistance = 4.5f;
        public const float AirLodTimeSliceDistSq = 900.0f;
        public const float AirLodSeparationDistSq = 6400.0f;
        public const int AirTimeSliceIntervalFrames = 3;
        public const int MaxCloseNeighbors = 8;
        public const int MaxOrcaLines = 10;
    }

    // Ground 2D XZ ORCA job using the dedicated Ground 2D spatial hash table and strict vertical height-band filtering
    // so multi-layer overpasses with 4m clearance have zero cross-layer ORCA interference.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstGroundCrowdAvoidanceJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float3> Velocities;

        [ReadOnly]
        public NativeArray<float3> DesiredVelocities;

        [ReadOnly]
        public NativeArray<float> Radii;

        [ReadOnly]
        public NativeArray<float> Heights;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> DistancesToGoal;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        [ReadOnly]
        public NativeArray<byte> Priorities;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<byte> AvoidanceEnabled;

        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> SortedEntries;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        public byte HasVolume;
        public byte EnableStaticBoundaryConstraints;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public float InvCellSize;
        public float DeltaTime;
        public float VelocitySmoothing;
        public float OpenSpacePersonalSpaceScale;
        public int FrameIndex;

        [WriteOnly]
        public NativeArray<float3> OutVelocities;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                OutVelocities[index] = float3.zero;
                return;
            }

            var maxSpeed = MaxSpeeds[index];
            var desired3 = ClampSpeed(DesiredVelocities[index], maxSpeed);
            if (AvoidanceEnabled[index] == 0 || maxSpeed <= 1e-4f)
            {
                OutVelocities[index] = ApplySinglePassSmoothing(
                    Velocities[index],
                    desired3,
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            var selfPos = Positions[index];
            var selfVel = Velocities[index];
            var selfR = Radii[index];
            var selfH = Heights[index];
            var selfPrio = Priorities[index];

            var velA2 = new float2(selfVel.x, selfVel.z);
            var pref2 = new float2(desired3.x, desired3.z);

            var lines = new FixedList512Bytes<OrcaLine2D>();
            if (HasVolume != 0 && EnableStaticBoundaryConstraints != 0)
            {
                AddGroundStaticBoundaryLines(selfPos, selfR, maxSpeed, ref lines);
            }

            var numObst = lines.Length;
            var centerCell = CrowdSpatialHashKey.WorldToCell2D(selfPos, InvCellSize);
            var cellRange = math.clamp(
                (int)math.ceil(CrowdAvoidanceConstants.GroundNeighborDistance * InvCellSize),
                1,
                2
            );
            var maxDistSq =
                CrowdAvoidanceConstants.GroundNeighborDistance * CrowdAvoidanceConstants.GroundNeighborDistance;

            var closeIdx = new FixedList64Bytes<int>();
            var closeDistSq = new FixedList64Bytes<float>();
            var worstSlot = -1;
            var worstDistSq = maxDistSq;

            // Search inner 3x3 cells first, then outer 2-ring only if we don't already have 8 closer neighbors
            var innerRange = math.min(1, cellRange);
            for (var dz = -innerRange; dz <= innerRange; dz++)
            {
                for (var dx = -innerRange; dx <= innerRange; dx++)
                {
                    ScanGroundHashCell(
                        index,
                        selfPos,
                        selfH,
                        centerCell + new int2(dx, dz),
                        ref closeIdx,
                        ref closeDistSq,
                        ref worstSlot,
                        ref worstDistSq
                    );
                }
            }

            if (cellRange > 1)
            {
                var cellSize = 1.0f / math.max(1e-4f, InvCellSize);
                var minOuterDistSq = cellSize * cellSize;
                if (closeIdx.Length < CrowdAvoidanceConstants.MaxCloseNeighbors || worstDistSq > minOuterDistSq)
                {
                    for (var dz = -cellRange; dz <= cellRange; dz++)
                    {
                        for (var dx = -cellRange; dx <= cellRange; dx++)
                        {
                            if (math.abs(dx) <= 1 && math.abs(dz) <= 1)
                            {
                                continue;
                            }

                            ScanGroundHashCell(
                                index,
                                selfPos,
                                selfH,
                                centerCell + new int2(dx, dz),
                                ref closeIdx,
                                ref closeDistSq,
                                ref worstSlot,
                                ref worstDistSq
                            );
                        }
                    }
                }
            }

            // Fast path: when no neighbors and no static boundary lines exist, follow desired velocity straight with zero drift
            if (closeIdx.Length == 0 && numObst == 0)
            {
                OutVelocities[index] = ApplySinglePassSmoothing(selfVel, desired3, VelocitySmoothing, maxSpeed);
                return;
            }

            var selfGoalDist = DistancesToGoal[index];
            var stopDist = StoppingDistances[index];
            var personalScale =
                OpenSpacePersonalSpaceScale > 1.0f
                    ? math.lerp(
                        1.0f,
                        OpenSpacePersonalSpaceScale,
                        math.saturate((selfGoalDist - stopDist - 3.5f) / 3.0f)
                    )
                    : 1.0f;

            if (closeIdx.Length > 0 && math.lengthsq(pref2) > 1e-4f)
            {
                // Yield and settle peacefully when already inside the goal cluster behind a closer settled neighbor
                if (selfGoalDist <= stopDist + selfR * 5.8f)
                {
                    var prefDir2 = math.normalize(pref2);
                    var yieldFactor = math.lengthsq(selfVel) < 0.16f ? 1.40f : 1.25f;
                    for (var n = 0; n < closeIdx.Length; n++)
                    {
                        var o = closeIdx[n];
                        if (math.lengthsq(Velocities[o]) > 0.04f || DistancesToGoal[o] > selfGoalDist + 0.05f)
                        {
                            continue;
                        }

                        var oPos = Positions[o];
                        var rel2 = new float2(oPos.x - selfPos.x, oPos.z - selfPos.z);
                        var yieldDist = (selfR + Radii[o]) * yieldFactor;
                        if (
                            math.dot(rel2, prefDir2) > -0.15f * yieldDist
                            && math.lengthsq(rel2) <= yieldDist * yieldDist
                        )
                        {
                            pref2 = float2.zero;
                            break;
                        }
                    }
                }
            }

            if (closeIdx.Length > 0 && math.lengthsq(pref2) > 1e-4f)
            {
                var h = (uint)index * 2654435761u ^ ((uint)FrameIndex * 2246822519u);
                h ^= h >> 16;
                var randUnit = (h & 0xFFFFu) * (1f / 65535f);
                var anglePerturb = (randUnit - 0.35f) * 0.08f;
                var s = math.sin(anglePerturb);
                var c = math.cos(anglePerturb);
                pref2 = new float2(pref2.x * c + pref2.y * s, -pref2.x * s + pref2.y * c);
            }

            var invHorizon = 1f / CrowdAvoidanceConstants.DefaultTimeHorizon;
            var invDt = 1f / math.max(0.01f, DeltaTime);
            for (var n = 0; n < closeIdx.Length && lines.Length < CrowdAvoidanceConstants.MaxOrcaLines + numObst; n++)
            {
                var otherIdx = closeIdx[n];
                var otherPos = Positions[otherIdx];
                var otherVel = Velocities[otherIdx];
                var relPos2 = new float2(otherPos.x - selfPos.x, otherPos.z - selfPos.z);
                var velB2 = new float2(otherVel.x, otherVel.z);
                var resp = OrcaMath.ComputeResponsibility(
                    selfPrio,
                    Priorities[otherIdx],
                    CrowdAvoidanceConstants.DefaultPriorityWeightScale
                );
                lines.Add(
                    OrcaMath.CreateAgentOrcaLine2D(
                        relPos2,
                        velA2 - velB2,
                        velA2,
                        (selfR + Radii[otherIdx]) * personalScale,
                        invHorizon,
                        invDt,
                        resp,
                        index,
                        otherIdx
                    )
                );
            }

            var safe2 = OrcaMath.SolveOrca2D(in lines, numObst, maxSpeed, pref2);
            var solved3 = new float3(safe2.x, desired3.y, safe2.y);
            OutVelocities[index] = ApplySinglePassSmoothing(selfVel, solved3, VelocitySmoothing, maxSpeed);
        }

        private void AddGroundStaticBoundaryLines(
            float3 selfPos,
            float selfRadius,
            float maxSpeed,
            ref FixedList512Bytes<OrcaLine2D> lines
        )
        {
            var voxel = Volume.WorldToVoxel(selfPos);
            if (!Volume.IsVoxelInBounds(voxel))
            {
                return;
            }

            var halfVoxel = Volume.VoxelSize * 0.5f;
            var invStaticHorizon = 1f / CrowdAvoidanceConstants.DefaultStaticObstacleTimeHorizon;
            var voxelCenter = Volume.VoxelCenterToWorld(voxel);

            CheckBoundary(
                selfPos,
                selfRadius,
                maxSpeed,
                voxel,
                voxelCenter,
                new int3(1, 0, 0),
                new float2(-1f, 0f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
            CheckBoundary(
                selfPos,
                selfRadius,
                maxSpeed,
                voxel,
                voxelCenter,
                new int3(-1, 0, 0),
                new float2(1f, 0f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
            CheckBoundary(
                selfPos,
                selfRadius,
                maxSpeed,
                voxel,
                voxelCenter,
                new int3(0, 0, 1),
                new float2(0f, -1f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
            CheckBoundary(
                selfPos,
                selfRadius,
                maxSpeed,
                voxel,
                voxelCenter,
                new int3(0, 0, -1),
                new float2(0f, 1f),
                halfVoxel,
                invStaticHorizon,
                ref lines
            );
        }

        private void CheckBoundary(
            float3 selfPos,
            float selfRadius,
            float maxSpeed,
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

            // Geometric clearance check first so interior agents skip all neighbor voxel lookups
            var faceCoord = dir.x != 0 ? voxelCenter.x + dir.x * halfVoxel : voxelCenter.z + dir.z * halfVoxel;
            var agentCoord = dir.x != 0 ? selfPos.x : selfPos.z;
            var distToWall = dir.x != 0 ? (faceCoord - agentCoord) * dir.x : (faceCoord - agentCoord) * dir.z;
            var wallRadius = math.min(selfRadius, halfVoxel * 0.72f);
            var clearance = distToWall - wallRadius;
            if (clearance > maxSpeed * CrowdAvoidanceConstants.DefaultStaticObstacleTimeHorizon + 0.25f)
            {
                return;
            }

            var maxStep = MaxStepVoxels > 0 ? MaxStepVoxels : 1;
            var maxDrop = MaxDropVoxels > 0 ? MaxDropVoxels : 1;
            var neighbor = voxel + dir;
            var isBlocked = !Volume.IsVoxelInBounds(neighbor);
            if (!isBlocked)
            {
                var nCell = Volume.GetCell(neighbor);
                if (nCell.IsSolid)
                {
                    var canStepUp = false;
                    for (var up = 1; up <= maxStep; up++)
                    {
                        var stepV = neighbor + new int3(0, up, 0);
                        if (!Volume.IsVoxelInBounds(stepV))
                        {
                            break;
                        }

                        var stepCell = Volume.GetCell(stepV);
                        if (stepCell.IsEmpty && (stepCell.SurfaceMask & VoxelCell.SurfaceNegY) != 0)
                        {
                            canStepUp = true;
                            break;
                        }
                    }

                    isBlocked = !canStepUp;
                }
                else
                {
                    var hasFloor = (nCell.SurfaceMask & VoxelCell.SurfaceNegY) != 0;
                    if (!hasFloor)
                    {
                        for (var dn = 1; dn <= maxDrop; dn++)
                        {
                            var belowV = neighbor + new int3(0, -dn, 0);
                            if (!Volume.IsVoxelInBounds(belowV))
                            {
                                break;
                            }

                            var belowCell = Volume.GetCell(belowV);
                            if (belowCell.IsSolid)
                            {
                                break;
                            }

                            if (belowCell.IsEmpty && (belowCell.SurfaceMask & VoxelCell.SurfaceNegY) != 0)
                            {
                                hasFloor = true;
                                break;
                            }
                        }
                    }

                    isBlocked = !hasFloor;
                }
            }

            if (!isBlocked)
            {
                return;
            }

            lines.Add(
                new OrcaLine2D
                {
                    Point = outNormal2D * (-clearance * invStaticHorizon),
                    Direction = new float2(outNormal2D.y, -outNormal2D.x),
                }
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ScanGroundHashCell(
            int index,
            float3 selfPos,
            float selfH,
            int2 cellCoord,
            ref FixedList64Bytes<int> closeIdx,
            ref FixedList64Bytes<float> closeDistSq,
            ref int worstSlot,
            ref float worstDistSq
        )
        {
            var key = CrowdSpatialHashKey.Pack2D(cellCoord);
            if (!CellRanges.TryGetValue(key, out var range))
            {
                return;
            }

            var end = range.x + range.y;
            for (var si = range.x; si < end; si++)
            {
                var otherIdx = SortedEntries[si].LocalAgentIndex;
                if (otherIdx == index)
                {
                    continue;
                }

                var otherPos = Positions[otherIdx];
                // Height-band filter matching AStar/Internal/AvoidanceJobs.cs (2*|yi-yj| > Hi+Hj)
                var otherH = Heights[otherIdx];
                if (2f * math.abs(selfPos.y - otherPos.y) > selfH + otherH)
                {
                    continue;
                }

                var dxz = new float2(otherPos.x - selfPos.x, otherPos.z - selfPos.z);
                var dSq = math.lengthsq(dxz);
                if (dSq >= worstDistSq)
                {
                    continue;
                }

                InsertClosestNeighbor(otherIdx, dSq, ref closeIdx, ref closeDistSq, ref worstSlot, ref worstDistSq);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void InsertClosestNeighbor(
            int otherIdx,
            float dSq,
            ref FixedList64Bytes<int> closeIdx,
            ref FixedList64Bytes<float> closeDistSq,
            ref int worstSlot,
            ref float worstDistSq
        )
        {
            if (closeIdx.Length < CrowdAvoidanceConstants.MaxCloseNeighbors)
            {
                closeIdx.Add(otherIdx);
                closeDistSq.Add(dSq);
                if (closeIdx.Length == CrowdAvoidanceConstants.MaxCloseNeighbors)
                {
                    RecomputeWorst(in closeDistSq, out worstSlot, out worstDistSq);
                }
            }
            else
            {
                closeIdx[worstSlot] = otherIdx;
                closeDistSq[worstSlot] = dSq;
                RecomputeWorst(in closeDistSq, out worstSlot, out worstDistSq);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RecomputeWorst(in FixedList64Bytes<float> dists, out int worstSlot, out float worstDistSq)
        {
            worstSlot = 0;
            worstDistSq = dists[0];
            for (var k = 1; k < dists.Length; k++)
            {
                if (dists[k] > worstDistSq)
                {
                    worstDistSq = dists[k];
                    worstSlot = k;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float3 ClampSpeed(float3 vel, float maxSpeed)
        {
            var lenSq = math.lengthsq(vel);
            var maxSq = maxSpeed * maxSpeed;
            return lenSq > maxSq && lenSq > 1e-8f ? vel * (maxSpeed * math.rsqrt(lenSq)) : vel;
        }

        // Single-pass EMA smoothing: VelocitySmoothing in [0..1] where 0 = no lag, 0.25 = default mild damping.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float3 ApplySinglePassSmoothing(
            float3 prevVel,
            float3 targetVel,
            float smoothing,
            float maxSpeed
        )
        {
            if (smoothing <= 1e-4f)
            {
                return ClampSpeed(targetVel, maxSpeed);
            }

            var alpha = 1f - math.clamp(smoothing, 0f, 0.9f);
            return ClampSpeed(math.lerp(prevVel, targetVel, alpha), maxSpeed);
        }
    }

    // Surface Tier 0 (2D tangent-plane ORCA) validated in W0-4b with shared-edge hinge tangent rotation,
    // 4-bit NonConnectedEdgeMask static boundaries, and opt-in low-altitude one-way Ground avoidance (weight 1.0).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstSurfaceOrcaAvoidanceJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float3> Velocities;

        [ReadOnly]
        public NativeArray<float3> Normals;

        [ReadOnly]
        public NativeArray<float3> DesiredVelocities;

        [ReadOnly]
        public NativeArray<float> Radii;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> DistancesToGoal;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        [ReadOnly]
        public NativeArray<byte> NonConnectedMasks;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<byte> AvoidanceEnabled;

        [ReadOnly]
        public NativeArray<byte> LowAltitudeGroundAvoidanceFlags;

        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> SortedEntries;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

        // Read-only Ground 2D XZ table for opt-in low-altitude one-way avoidance (Surface never dual-registers in Ground)
        [ReadOnly]
        public NativeArray<float3> GroundPositions;

        [ReadOnly]
        public NativeArray<float3> GroundVelocities;

        [ReadOnly]
        public NativeArray<float> GroundRadii;

        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> GroundSortedEntries;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly GroundCellRanges;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        public byte HasVolume;
        public byte EnableStaticBoundaryConstraints;
        public byte EnableLowAltitudeGroundAvoidance;
        public byte HasGroundAgents;
        public float InvCellSize;
        public float GroundInvCellSize;
        public float DeltaTime;
        public float VelocitySmoothing;
        public float OpenSpacePersonalSpaceScale;
        public int FrameIndex;

        [WriteOnly]
        public NativeArray<float3> OutVelocities;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                OutVelocities[index] = float3.zero;
                return;
            }

            var maxSpeed = MaxSpeeds[index];
            var pref3 = BurstGroundCrowdAvoidanceJob.ClampSpeed(DesiredVelocities[index], maxSpeed);
            if (AvoidanceEnabled[index] == 0 || maxSpeed <= 1e-4f)
            {
                OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                    Velocities[index],
                    pref3,
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            var selfPos = Positions[index];
            var selfNormal = math.normalizesafe(Normals[index], new float3(0f, 1f, 0f));
            var rawSelfVel = Velocities[index];
            var selfVel = rawSelfVel - selfNormal * math.dot(rawSelfVel, selfNormal);
            var selfRadius = Radii[index];

            OrcaMath.ComputeTangentBasis(selfNormal, out var tangentU, out var tangentV);
            var velA2 = new float2(math.dot(selfVel, tangentU), math.dot(selfVel, tangentV));
            var pref2 = new float2(math.dot(pref3, tangentU), math.dot(pref3, tangentV));

            var lines = new FixedList512Bytes<OrcaLine2D>();
            if (EnableStaticBoundaryConstraints != 0)
            {
                var edgeMask = NonConnectedMasks[index];
                if (edgeMask != 0)
                {
                    var faceDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(selfNormal));
                    SurfaceFaceMath.GetFaceTangents(faceDir, out var t0, out var t1, out var t2, out var t3);
                    var invStaticHorizon = 1f / CrowdAvoidanceConstants.DefaultStaticObstacleTimeHorizon;
                    var hasValidVoxel = false;
                    var voxelCenter = float3.zero;
                    var halfVoxel = 0.5f;
                    if (HasVolume != 0)
                    {
                        var airVoxel = Volume.WorldToVoxel(selfPos + selfNormal * (Volume.VoxelSize * 0.25f));
                        if (Volume.IsVoxelInBounds(airVoxel))
                        {
                            voxelCenter = Volume.VoxelCenterToWorld(airVoxel);
                            halfVoxel = Volume.VoxelSize * 0.5f;
                            hasValidVoxel = true;
                        }
                    }

                    for (var e = 0; e < 4; e++)
                    {
                        if ((edgeMask & (1 << e)) == 0 || lines.Length >= lines.Capacity)
                        {
                            continue;
                        }

                        var tVec = (float3)(e == 0 ? t0 : (e == 1 ? t1 : (e == 2 ? t2 : t3)));
                        var inNormal3 = -tVec;
                        var outNormal2D = math.normalizesafe(
                            new float2(math.dot(inNormal3, tangentU), math.dot(inNormal3, tangentV)),
                            float2.zero
                        );
                        if (math.lengthsq(outNormal2D) < 1e-4f)
                        {
                            continue;
                        }

                        var linePoint = float2.zero;
                        if (hasValidVoxel)
                        {
                            var distToEdge = halfVoxel - math.dot(selfPos - voxelCenter, tVec);
                            var edgeRadius = math.min(selfRadius, halfVoxel * 0.72f);
                            var clearance = distToEdge - edgeRadius;
                            if (clearance > maxSpeed * CrowdAvoidanceConstants.DefaultStaticObstacleTimeHorizon + 0.25f)
                            {
                                continue;
                            }

                            linePoint = outNormal2D * (-clearance * invStaticHorizon);
                        }

                        lines.Add(
                            new OrcaLine2D { Point = linePoint, Direction = new float2(outNormal2D.y, -outNormal2D.x) }
                        );
                    }
                }
            }

            var numObst = lines.Length;
            var centerCell = CrowdSpatialHashKey.WorldToCell3D(selfPos, InvCellSize);
            var invHorizon = 1f / CrowdAvoidanceConstants.DefaultTimeHorizon;
            var invDt = 1f / math.max(0.01f, DeltaTime);

            // Tangent-plane 9-cell scan when aligned with a cardinal axis (validated in W0-4b)
            var absN = math.abs(selfNormal);
            var rx = absN.x > 0.98f ? 0 : 1;
            var ry = absN.y > 0.98f ? 0 : 1;
            var rz = absN.z > 0.98f ? 0 : 1;
            var closeIdx = new FixedList64Bytes<int>();
            var closeDistSq = new FixedList64Bytes<float>();
            var worstSlot = -1;
            var worstDistSq = CrowdAvoidanceConstants.SurfaceNeighborDistanceSq;

            for (var dz = -rz; dz <= rz; dz++)
            {
                for (var dy = -ry; dy <= ry; dy++)
                {
                    for (var dx = -rx; dx <= rx; dx++)
                    {
                        var key = CrowdSpatialHashKey.Pack3D(centerCell + new int3(dx, dy, dz));
                        if (!CellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (var si = range.x; si < end; si++)
                        {
                            var otherIdx = SortedEntries[si].LocalAgentIndex;
                            if (otherIdx == index)
                            {
                                continue;
                            }

                            var dSq = math.distancesq(Positions[otherIdx], selfPos);
                            if (dSq >= worstDistSq)
                            {
                                continue;
                            }

                            BurstGroundCrowdAvoidanceJob.InsertClosestNeighbor(
                                otherIdx,
                                dSq,
                                ref closeIdx,
                                ref closeDistSq,
                                ref worstSlot,
                                ref worstDistSq
                            );
                        }
                    }
                }
            }

            var selfGoalDist = DistancesToGoal[index];
            var stopDist = StoppingDistances[index];
            var personalScale =
                OpenSpacePersonalSpaceScale > 1.0f
                    ? math.lerp(
                        1.0f,
                        OpenSpacePersonalSpaceScale,
                        math.saturate((selfGoalDist - stopDist - 3.5f) / 3.0f)
                    )
                    : 1.0f;

            for (var n = 0; n < closeIdx.Length && lines.Length < CrowdAvoidanceConstants.MaxOrcaLines + numObst; n++)
            {
                var otherIdx = closeIdx[n];
                var otherNormal = math.normalizesafe(Normals[otherIdx], new float3(0f, 1f, 0f));
                var diff = Positions[otherIdx] - selfPos;
                var normalDot = math.dot(selfNormal, otherNormal);
                var unfoldedDiff = diff;
                var unfoldedOtherVel = Velocities[otherIdx];
                if (normalDot < 0.7f && normalDot > -0.7f)
                {
                    var hingeAxis = math.normalizesafe(math.cross(otherNormal, selfNormal), tangentU);
                    var angle = math.acos(math.clamp(normalDot, -1f, 1f));
                    var rot = quaternion.AxisAngle(hingeAxis, angle);
                    unfoldedDiff = math.mul(rot, diff);
                    unfoldedOtherVel = math.mul(rot, unfoldedOtherVel);
                }

                var relPos2 = new float2(math.dot(unfoldedDiff, tangentU), math.dot(unfoldedDiff, tangentV));
                var velB2 = new float2(math.dot(unfoldedOtherVel, tangentU), math.dot(unfoldedOtherVel, tangentV));
                var resp = normalDot < 0.5f ? 0.35f : 0.5f;
                lines.Add(
                    OrcaMath.CreateAgentOrcaLine2D(
                        relPos2,
                        velA2 - velB2,
                        velA2,
                        (selfRadius + Radii[otherIdx]) * personalScale,
                        invHorizon,
                        invDt,
                        resp,
                        index,
                        otherIdx
                    )
                );
            }

            // Opt-in one-way low-altitude Ground avoidance (Surface yields 100% with responsibility = 1.0)
            if (
                EnableLowAltitudeGroundAvoidance != 0
                && LowAltitudeGroundAvoidanceFlags[index] != 0
                && HasGroundAgents != 0
                && lines.Length < CrowdAvoidanceConstants.MaxOrcaLines + numObst + 4
            )
            {
                var gCell = CrowdSpatialHashKey.WorldToCell2D(selfPos, GroundInvCellSize);
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var key = CrowdSpatialHashKey.Pack2D(gCell + new int2(dx, dz));
                        if (!GroundCellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (
                            var si = range.x;
                            si < end && lines.Length < CrowdAvoidanceConstants.MaxOrcaLines + numObst + 4;
                            si++
                        )
                        {
                            var gIdx = GroundSortedEntries[si].LocalAgentIndex;
                            var gPos = GroundPositions[gIdx];
                            if (
                                math.abs(selfPos.y - gPos.y) >= CrowdAvoidanceConstants.LowAltitudeGroundQueryBandMeters
                            )
                            {
                                continue;
                            }

                            var diff = gPos - selfPos;
                            if (math.lengthsq(diff) >= CrowdAvoidanceConstants.SurfaceNeighborDistanceSq)
                            {
                                continue;
                            }

                            var relPos2 = new float2(math.dot(diff, tangentU), math.dot(diff, tangentV));
                            var gVel = GroundVelocities[gIdx];
                            var velB2 = new float2(math.dot(gVel, tangentU), math.dot(gVel, tangentV));
                            lines.Add(
                                OrcaMath.CreateAgentOrcaLine2D(
                                    relPos2,
                                    velA2 - velB2,
                                    velA2,
                                    selfRadius + GroundRadii[gIdx],
                                    invHorizon,
                                    invDt,
                                    responsibility: 1.0f,
                                    index,
                                    gIdx + 100000
                                )
                            );
                        }
                    }
                }
            }

            if (lines.Length == 0)
            {
                OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                    selfVel,
                    pref3,
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            if (closeIdx.Length > 0 && math.lengthsq(pref2) > 1e-4f)
            {
                if (selfGoalDist <= stopDist + selfRadius * 5.8f)
                {
                    var prefDir2 = math.normalize(pref2);
                    var yieldFactor = math.lengthsq(selfVel) < 0.16f ? 1.40f : 1.25f;
                    for (var n = 0; n < closeIdx.Length; n++)
                    {
                        var o = closeIdx[n];
                        if (math.lengthsq(Velocities[o]) > 0.04f || DistancesToGoal[o] > selfGoalDist + 0.05f)
                        {
                            continue;
                        }

                        var diff = Positions[o] - selfPos;
                        var rel2 = new float2(math.dot(diff, tangentU), math.dot(diff, tangentV));
                        var yieldDist = (selfRadius + Radii[o]) * yieldFactor;
                        if (
                            math.dot(rel2, prefDir2) > -0.15f * yieldDist
                            && math.lengthsq(rel2) <= yieldDist * yieldDist
                        )
                        {
                            pref2 = float2.zero;
                            break;
                        }
                    }
                }
            }

            if (lines.Length > numObst && math.lengthsq(pref2) > 1e-4f)
            {
                var h = (uint)index * 2654435761u ^ ((uint)FrameIndex * 2246822519u);
                h ^= h >> 16;
                var randUnit = (h & 0xFFFFu) * (1f / 65535f);
                var anglePerturb = (randUnit - 0.35f) * 0.10f;
                var s = math.sin(anglePerturb);
                var c = math.cos(anglePerturb);
                pref2 = new float2(pref2.x * c + pref2.y * s, -pref2.x * s + pref2.y * c);
            }

            var safe2 = OrcaMath.SolveOrca2D(in lines, numObst, maxSpeed, pref2);
            var solved3 = tangentU * safe2.x + tangentV * safe2.y;
            OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                selfVel,
                solved3,
                VelocitySmoothing,
                maxSpeed
            );
        }
    }

    // Surface Tier 1 (Soft Repulsion + tangential slide) validated in W0-4b for >=750 Surface agents.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstSurfaceSoftRepulsionJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float3> Velocities;

        [ReadOnly]
        public NativeArray<float3> Normals;

        [ReadOnly]
        public NativeArray<float3> DesiredVelocities;

        [ReadOnly]
        public NativeArray<float> Radii;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<byte> NonConnectedMasks;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<byte> AvoidanceEnabled;

        [ReadOnly]
        public NativeArray<byte> LowAltitudeGroundAvoidanceFlags;

        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> SortedEntries;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

        [ReadOnly]
        public NativeArray<float3> GroundPositions;

        [ReadOnly]
        public NativeArray<float> GroundRadii;

        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> GroundSortedEntries;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly GroundCellRanges;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        public byte HasVolume;
        public byte EnableStaticBoundaryConstraints;
        public byte EnableLowAltitudeGroundAvoidance;
        public byte HasGroundAgents;
        public float InvCellSize;
        public float GroundInvCellSize;
        public float VelocitySmoothing;

        [WriteOnly]
        public NativeArray<float3> OutVelocities;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                OutVelocities[index] = float3.zero;
                return;
            }

            var maxSpeed = MaxSpeeds[index];
            var pref3 = BurstGroundCrowdAvoidanceJob.ClampSpeed(DesiredVelocities[index], maxSpeed);
            if (AvoidanceEnabled[index] == 0 || maxSpeed <= 1e-4f)
            {
                OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                    Velocities[index],
                    pref3,
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            var selfPos = Positions[index];
            var selfNormal = math.normalizesafe(Normals[index], new float3(0f, 1f, 0f));
            var selfRadius = Radii[index];
            OrcaMath.ComputeTangentBasis(selfNormal, out var tangentU, out var tangentV);

            var centerCell = CrowdSpatialHashKey.WorldToCell3D(selfPos, InvCellSize);
            var push2 = float2.zero;
            var absN = math.abs(selfNormal);
            var rx = absN.x > 0.98f ? 0 : 1;
            var ry = absN.y > 0.98f ? 0 : 1;
            var rz = absN.z > 0.98f ? 0 : 1;

            for (var dz = -rz; dz <= rz; dz++)
            {
                for (var dy = -ry; dy <= ry; dy++)
                {
                    for (var dx = -rx; dx <= rx; dx++)
                    {
                        var key = CrowdSpatialHashKey.Pack3D(centerCell + new int3(dx, dy, dz));
                        if (!CellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (var si = range.x; si < end; si++)
                        {
                            var otherIdx = SortedEntries[si].LocalAgentIndex;
                            if (otherIdx == index)
                            {
                                continue;
                            }

                            AccumulateRepulsion(
                                selfPos,
                                selfRadius,
                                Positions[otherIdx],
                                Radii[otherIdx],
                                maxSpeed,
                                tangentU,
                                tangentV,
                                index,
                                weightScale: 1.0f,
                                ref push2
                            );
                        }
                    }
                }
            }

            if (
                EnableLowAltitudeGroundAvoidance != 0
                && LowAltitudeGroundAvoidanceFlags[index] != 0
                && HasGroundAgents != 0
            )
            {
                var gCell = CrowdSpatialHashKey.WorldToCell2D(selfPos, GroundInvCellSize);
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var key = CrowdSpatialHashKey.Pack2D(gCell + new int2(dx, dz));
                        if (!GroundCellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (var si = range.x; si < end; si++)
                        {
                            var gIdx = GroundSortedEntries[si].LocalAgentIndex;
                            var gPos = GroundPositions[gIdx];
                            if (
                                math.abs(selfPos.y - gPos.y) >= CrowdAvoidanceConstants.LowAltitudeGroundQueryBandMeters
                            )
                            {
                                continue;
                            }

                            AccumulateRepulsion(
                                selfPos,
                                selfRadius,
                                gPos,
                                GroundRadii[gIdx],
                                maxSpeed,
                                tangentU,
                                tangentV,
                                index,
                                weightScale: 1.0f,
                                ref push2
                            );
                        }
                    }
                }
            }

            var pref2 = new float2(math.dot(pref3, tangentU), math.dot(pref3, tangentV)) + push2;
            if (EnableStaticBoundaryConstraints != 0)
            {
                var edgeMask = NonConnectedMasks[index];
                if (edgeMask != 0)
                {
                    var faceDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(selfNormal));
                    SurfaceFaceMath.GetFaceTangents(faceDir, out var t0, out var t1, out var t2, out var t3);
                    var hasValidVoxel = false;
                    var voxelCenter = float3.zero;
                    var halfVoxel = 0.5f;
                    if (HasVolume != 0)
                    {
                        var airVoxel = Volume.WorldToVoxel(selfPos + selfNormal * (Volume.VoxelSize * 0.25f));
                        if (Volume.IsVoxelInBounds(airVoxel))
                        {
                            voxelCenter = Volume.VoxelCenterToWorld(airVoxel);
                            halfVoxel = Volume.VoxelSize * 0.5f;
                            hasValidVoxel = true;
                        }
                    }

                    for (var e = 0; e < 4; e++)
                    {
                        if ((edgeMask & (1 << e)) == 0)
                        {
                            continue;
                        }

                        var tVec = (float3)(e == 0 ? t0 : (e == 1 ? t1 : (e == 2 ? t2 : t3)));
                        if (hasValidVoxel)
                        {
                            var distToEdge = halfVoxel - math.dot(selfPos - voxelCenter, tVec);
                            if (distToEdge - selfRadius > selfRadius * 0.5f)
                            {
                                continue;
                            }
                        }

                        var outDir2 = math.normalizesafe(
                            new float2(math.dot(tVec, tangentU), math.dot(tVec, tangentV)),
                            float2.zero
                        );
                        var towardEdge = math.dot(pref2, outDir2);
                        if (towardEdge > 0f)
                        {
                            pref2 -= outDir2 * towardEdge;
                        }
                    }
                }
            }

            var spdSq = math.lengthsq(pref2);
            if (spdSq > maxSpeed * maxSpeed)
            {
                pref2 *= maxSpeed * math.rsqrt(spdSq);
            }

            var solved3 = tangentU * pref2.x + tangentV * pref2.y;
            var rawSelfVel = Velocities[index];
            var tangentSelfVel = rawSelfVel - selfNormal * math.dot(rawSelfVel, selfNormal);
            OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                tangentSelfVel,
                solved3,
                VelocitySmoothing,
                maxSpeed
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AccumulateRepulsion(
            float3 selfPos,
            float selfRadius,
            float3 otherPos,
            float otherRadius,
            float maxSpeed,
            float3 tangentU,
            float3 tangentV,
            int selfIdx,
            float weightScale,
            ref float2 push2
        )
        {
            var away = selfPos - otherPos;
            var combR = selfRadius + otherRadius;
            var rangeDist = combR * CrowdAvoidanceConstants.SurfaceSoftRepulsionRangeScale;
            var distSq = math.lengthsq(away);
            if (distSq >= rangeDist * rangeDist)
            {
                return;
            }

            var dist = math.sqrt(math.max(1e-6f, distSq));
            var away2 = new float2(math.dot(away, tangentU), math.dot(away, tangentV));
            var len2 = math.length(away2);
            var dir2 =
                len2 > 1e-4f
                    ? away2 / len2
                    : new float2((selfIdx & 1) == 0 ? 1f : -1f, (selfIdx & 2) == 0 ? 0.5f : -0.5f);
            var lateral = new float2(-dir2.y, dir2.x);
            var overlap = (rangeDist - dist) / math.max(0.1f, combR);
            var penBoost = dist < combR ? 1.0f + ((combR - dist) / math.max(0.1f, combR)) * 2.5f : 1.0f;
            push2 +=
                (dir2 + lateral * CrowdAvoidanceConstants.SurfaceSoftRepulsionLateralRatio)
                * (overlap * penBoost * CrowdAvoidanceConstants.SurfaceSoftRepulsionStiffness * weightScale * maxSpeed);
        }
    }

    // Air 3D ORCA LOD job querying ONLY the dedicated Air 3D spatial hash table (low-altitude Ground excluded by design).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstAirCrowdAvoidanceJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float3> Velocities;

        [ReadOnly]
        public NativeArray<float3> DesiredVelocities;

        [ReadOnly]
        public NativeArray<float> Radii;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> DistancesToGoal;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        [ReadOnly]
        public NativeArray<byte> Priorities;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<byte> AvoidanceEnabled;

        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> SortedEntries;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        public byte HasVolume;
        public byte EnableStaticBoundaryConstraints;
        public byte HasFocusPosition;
        public float3 FocusPosition;
        public float InvCellSize;
        public float DeltaTime;
        public float VelocitySmoothing;
        public float OpenSpacePersonalSpaceScale;
        public int FrameIndex;

        [NativeDisableParallelForRestriction]
        public NativeArray<float3> OutVelocities;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                OutVelocities[index] = float3.zero;
                return;
            }

            var maxSpeed = MaxSpeeds[index];
            var prefVel = BurstGroundCrowdAvoidanceJob.ClampSpeed(DesiredVelocities[index], maxSpeed);
            if (AvoidanceEnabled[index] == 0 || maxSpeed <= 1e-4f)
            {
                OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                    Velocities[index],
                    prefVel,
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            var selfPos = Positions[index];
            var selfVel = Velocities[index];
            var selfR = Radii[index];
            var selfPrio = Priorities[index];

            // 3D ORCA distance LOD: far -> separation only, mid -> time-sliced every 3 frames, near -> full 3D ORCA
            var separationOnly = false;
            if (HasFocusPosition != 0)
            {
                var focusDistSq = math.distancesq(selfPos, FocusPosition);
                if (focusDistSq >= CrowdAvoidanceConstants.AirLodSeparationDistSq)
                {
                    separationOnly = true;
                }
                else if (
                    focusDistSq >= CrowdAvoidanceConstants.AirLodTimeSliceDistSq
                    && ((index + FrameIndex) % CrowdAvoidanceConstants.AirTimeSliceIntervalFrames) != 0
                )
                {
                    OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                        OutVelocities[index],
                        prefVel,
                        VelocitySmoothing,
                        maxSpeed
                    );
                    return;
                }
            }

            var centerCell = CrowdSpatialHashKey.WorldToCell3D(selfPos, InvCellSize);
            var closeIdx = new FixedList64Bytes<int>();
            var closeDistSq = new FixedList64Bytes<float>();
            var worstSlot = -1;
            var worstDistSq = CrowdAvoidanceConstants.AirNeighborDistance * CrowdAvoidanceConstants.AirNeighborDistance;

            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var key = CrowdSpatialHashKey.Pack3D(centerCell + new int3(dx, dy, dz));
                        if (!CellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (var si = range.x; si < end; si++)
                        {
                            var otherIdx = SortedEntries[si].LocalAgentIndex;
                            if (otherIdx == index)
                            {
                                continue;
                            }

                            var dSq = math.distancesq(Positions[otherIdx], selfPos);
                            if (dSq >= worstDistSq)
                            {
                                continue;
                            }

                            BurstGroundCrowdAvoidanceJob.InsertClosestNeighbor(
                                otherIdx,
                                dSq,
                                ref closeIdx,
                                ref closeDistSq,
                                ref worstSlot,
                                ref worstDistSq
                            );
                        }
                    }
                }
            }

            if (separationOnly)
            {
                var sep = float3.zero;
                for (var n = 0; n < closeIdx.Length; n++)
                {
                    var o = closeIdx[n];
                    var away = selfPos - Positions[o];
                    var dist = math.length(away);
                    var minDist = selfR + Radii[o];
                    if (dist < minDist * 1.5f)
                    {
                        var dir = dist > 1e-4f ? away / dist : new float3(0f, 1f, 0f);
                        sep += dir * ((minDist * 1.5f - dist) / math.max(0.05f, minDist) * maxSpeed);
                    }
                }

                OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                    selfVel,
                    BurstGroundCrowdAvoidanceJob.ClampSpeed(prefVel + sep, maxSpeed),
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            var selfGoalDist = DistancesToGoal[index];
            var stopDist = StoppingDistances[index];
            var personalScale =
                OpenSpacePersonalSpaceScale > 1.0f
                    ? math.lerp(
                        1.0f,
                        OpenSpacePersonalSpaceScale,
                        math.saturate((selfGoalDist - stopDist - 3.5f) / 3.0f)
                    )
                    : 1.0f;

            var invHorizon = 1f / CrowdAvoidanceConstants.DefaultTimeHorizon;
            var invDt = 1f / math.max(0.01f, DeltaTime);
            var result = prefVel;
            var prefLenSq = math.lengthsq(result);
            if (closeIdx.Length > 0 && prefLenSq > 1e-4f)
            {
                if (selfGoalDist <= stopDist + selfR * 5.8f)
                {
                    var prefDir = math.normalize(result);
                    var yieldFactor = math.lengthsq(selfVel) < 0.16f ? 1.40f : 1.25f;
                    for (var n = 0; n < closeIdx.Length; n++)
                    {
                        var o = closeIdx[n];
                        if (math.lengthsq(Velocities[o]) > 0.04f || DistancesToGoal[o] > selfGoalDist + 0.05f)
                        {
                            continue;
                        }

                        var rel = Positions[o] - selfPos;
                        var yieldDist = (selfR + Radii[o]) * yieldFactor;
                        if (math.dot(rel, prefDir) > -0.15f * yieldDist && math.lengthsq(rel) <= yieldDist * yieldDist)
                        {
                            result = float3.zero;
                            prefLenSq = 0f;
                            break;
                        }
                    }
                }
            }

            if (closeIdx.Length > 0 && prefLenSq > 1e-4f)
            {
                var sideAxis =
                    math.abs(result.y) < 0.9f * math.sqrt(prefLenSq) ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                var lat = math.normalizesafe(math.cross(result, sideAxis), float3.zero);
                result = BurstGroundCrowdAvoidanceJob.ClampSpeed(
                    result + lat * (math.sqrt(prefLenSq) * 0.02f),
                    maxSpeed
                );
            }

            var hasWallNormal = false;
            var wallNormal = float3.zero;
            if (HasVolume != 0 && EnableStaticBoundaryConstraints != 0)
            {
                var v = Volume.WorldToVoxel(selfPos);
                if (Volume.IsVoxelInBounds(v))
                {
                    var cell = Volume.GetCell(v);
                    if (cell.SurfaceMask != 0)
                    {
                        wallNormal = TraversalRules.ComputeNormalFromMask(cell.SurfaceMask);
                        hasWallNormal = true;
                    }
                }
            }

            if (closeIdx.Length == 0 && !hasWallNormal)
            {
                OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                    selfVel,
                    prefVel,
                    VelocitySmoothing,
                    maxSpeed
                );
                return;
            }

            const int iterations = 4;
            for (var iter = 0; iter < iterations; iter++)
            {
                var changed = false;
                for (var n = 0; n < closeIdx.Length; n++)
                {
                    var otherIdx = closeIdx[n];
                    var relPos = Positions[otherIdx] - selfPos;
                    var relVel = selfVel - Velocities[otherIdx];
                    var distSq = math.lengthsq(relPos);
                    var combR = (selfR + Radii[otherIdx]) * personalScale;
                    var combRSq = combR * combR;

                    float3 planeNormal;
                    float3 u;
                    if (distSq > combRSq)
                    {
                        var w = relVel - invHorizon * relPos;
                        var wLenSq = math.lengthsq(w);
                        var dot = math.dot(w, relPos);
                        if (dot < 0f && dot * dot > combRSq * wLenSq)
                        {
                            var wLen = math.sqrt(wLenSq);
                            planeNormal = wLen > OrcaMath.Epsilon ? w / wLen : new float3(0f, 1f, 0f);
                            u = (combR * invHorizon - wLen) * planeNormal;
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
                                var refUp = math.abs(relDir.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                                sideDir = math.normalizesafe(math.cross(relDir, refUp), new float3(0f, 1f, 0f));
                            }

                            planeNormal = math.normalize(sideDir * (leg / dist) - relDir * (combR / dist));
                            u = (-math.dot(relVel, planeNormal)) * planeNormal;
                        }
                    }
                    else
                    {
                        var w = relVel - invDt * relPos;
                        var wLen = math.length(w);
                        planeNormal =
                            wLen > OrcaMath.Epsilon ? w / wLen : new float3(0f, index < otherIdx ? 1f : -1f, 0f);
                        u = (combR * invDt - wLen) * planeNormal;
                    }

                    var resp = OrcaMath.ComputeResponsibility(
                        selfPrio,
                        Priorities[otherIdx],
                        CrowdAvoidanceConstants.DefaultPriorityWeightScale
                    );
                    var violation = math.dot(selfVel + resp * u - result, planeNormal);
                    if (violation > 0f)
                    {
                        result += violation * planeNormal;
                        changed = true;
                    }
                }

                if (hasWallNormal)
                {
                    var towardWall = math.dot(result, wallNormal);
                    if (towardWall < 0f)
                    {
                        result -= towardWall * wallNormal;
                        changed = true;
                    }
                }

                result = BurstGroundCrowdAvoidanceJob.ClampSpeed(result, maxSpeed);
                if (!changed)
                {
                    break;
                }
            }

            OutVelocities[index] = BurstGroundCrowdAvoidanceJob.ApplySinglePassSmoothing(
                selfVel,
                result,
                VelocitySmoothing,
                maxSpeed
            );
        }
    }
}
