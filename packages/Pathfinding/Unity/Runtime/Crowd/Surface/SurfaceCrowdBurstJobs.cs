using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Surface
{
    // Unmanaged pointer view into an active Surface chunk for zero-allocation Burst foothold + 2D hinge flow sampling.
    internal unsafe struct SurfaceChunkBurstView
    {
        [NativeDisableUnsafePtrRestriction]
        public SurfaceFaceNodeStatic* Nodes;

        [NativeDisableUnsafePtrRestriction]
        public ushort* SlotDistances;

        [NativeDisableUnsafePtrRestriction]
        public byte* Density;

        [NativeDisableUnsafePtrRestriction]
        public SurfaceBorderLink* BorderLinks;

        public int NodeCount;
        public int BorderLinkCount;
        public byte HasDynamic;
        public ushort SlotChunkDist0;
        public ushort SlotChunkDist1;
        public ushort SlotChunkDist2;
        public ushort SlotChunkDist3;
        public ushort SlotChunkDist4;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ushort GetSlotChunkDist(int slot) =>
            slot switch
            {
                0 => SlotChunkDist0,
                1 => SlotChunkDist1,
                2 => SlotChunkDist2,
                3 => SlotChunkDist3,
                _ => SlotChunkDist4,
            };
    }

    // Burst parallel 6-face directed Surface chunk extractor (replaces slow managed 16x16x16x6 extraction on destruction).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstExtractSurfaceChunksBatchJob : IJobParallelFor
    {
        public const int MaxFacesPerChunk = 8192;
        public const int LocalKeyTableSize = 4096 * 6;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<int3> TargetChunks;

        public AgentProfile Profile;
        public float WallNormalYThreshold;

        [NativeDisableParallelForRestriction]
        public NativeArray<SurfaceFaceNodeStatic> OutNodes;

        [NativeDisableParallelForRestriction]
        public NativeArray<ushort> KeyScratch;

        [WriteOnly]
        public NativeArray<int> OutNodeCounts;

        public void Execute(int batchIdx)
        {
            var chunkCoord = TargetChunks[batchIdx];
            var origin = chunkCoord * VoxelGridCoord.ChunkSize;
            var nodeBase = batchIdx * MaxFacesPerChunk;
            var keyBase = batchIdx * LocalKeyTableSize;

            var centerUniformAir = false;
            if (
                !Volume.ChunkMap.TryGetValue(chunkCoord, out var centerSlot)
                || centerSlot.DynamicDataIndex == ChunkSlot.UniformAirIndex
            )
            {
                centerUniformAir = true;
            }
            else if (centerSlot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
            {
                OutNodeCounts[batchIdx] = 0;
                return;
            }

            for (var k = 0; k < LocalKeyTableSize; k++)
            {
                KeyScratch[keyBase + k] = SurfaceFaceMath.InvalidNeighbor;
            }

            var count = 0;
            for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
            {
                var zShell = lz == 0 || lz == VoxelGridCoord.ChunkSize - 1;
                for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                {
                    var yzShell = zShell || ly == 0 || ly == VoxelGridCoord.ChunkSize - 1;
                    for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                    {
                        // Interior voxels of a uniform-air chunk cannot touch any solid neighbor
                        if (centerUniformAir && !yzShell && lx > 0 && lx < VoxelGridCoord.ChunkSize - 1)
                        {
                            continue;
                        }

                        var air = origin + new int3(lx, ly, lz);
                        var cell = centerUniformAir ? VoxelCell.EmptyAir : Volume.GetCell(air);
                        if (!cell.IsEmpty || !Profile.AllowsArea(cell.AreaId))
                        {
                            continue;
                        }

                        var local = new int3(lx, ly, lz);
                        var packedLocal = SurfaceFaceMath.PackLocalCoord(local);
                        var areaMult = Profile.GetAreaCostMultiplier(cell.AreaId);

                        for (byte f = 0; f < SurfaceFaceMath.FaceDirCount; f++)
                        {
                            var n = SurfaceFaceMath.FaceNormalInt(f);
                            var solid = air - n;
                            if (!Volume.IsVoxelInBounds(solid) || !Volume.GetCell(solid).IsSolid)
                            {
                                continue;
                            }

                            if (count >= MaxFacesPerChunk)
                            {
                                break;
                            }

                            var mult = n.y < WallNormalYThreshold ? areaMult * Profile.WallCostMultiplier : areaMult;
                            var quantizedCost = (byte)math.clamp((int)math.round(mult * 10f), 1, 254);

                            OutNodes[nodeBase + count] = new SurfaceFaceNodeStatic
                            {
                                PackedLocalCoord = packedLocal,
                                FaceDir = f,
                                NonConnectedEdgeMask = 0,
                                AreaId = cell.AreaId,
                                BaseCost = quantizedCost,
                                Pad = 0,
                                Neighbor0 = SurfaceFaceMath.InvalidNeighbor,
                                Neighbor1 = SurfaceFaceMath.InvalidNeighbor,
                                Neighbor2 = SurfaceFaceMath.InvalidNeighbor,
                                Neighbor3 = SurfaceFaceMath.InvalidNeighbor,
                            };
                            KeyScratch[keyBase + packedLocal * 6 + f] = (ushort)count;
                            count++;
                        }
                    }
                }
            }

            // Connect intra-chunk planar plus inner and outer 90-degree edges and build NonConnectedEdgeMask
            for (var i = 0; i < count; i++)
            {
                var node = OutNodes[nodeBase + i];
                var local = SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
                var air = origin + local;
                var n = SurfaceFaceMath.FaceNormalInt(node.FaceDir);
                SurfaceFaceMath.GetFaceTangents(node.FaceDir, out var t0, out var t1, out var t2, out var t3);

                for (var e = 0; e < 4; e++)
                {
                    var t = e == 0 ? t0 : (e == 1 ? t1 : (e == 2 ? t2 : t3));
                    if (TryFindEdgeTarget(in Volume, air, n, node.FaceDir, t, out var targetAir, out var targetDir))
                    {
                        var targetChunk = VoxelMathUnity.VoxelToChunk(targetAir);
                        if (math.all(targetChunk == chunkCoord))
                        {
                            var tLocal = VoxelMathUnity.VoxelToLocal(targetAir);
                            var nbIdx = KeyScratch[keyBase + SurfaceFaceMath.PackLocalCoord(tLocal) * 6 + targetDir];
                            if (nbIdx != SurfaceFaceMath.InvalidNeighbor)
                            {
                                node.SetNeighbor(e, nbIdx);
                            }
                        }
                    }
                    else
                    {
                        node.NonConnectedEdgeMask |= (byte)(1 << e);
                    }
                }

                OutNodes[nodeBase + i] = node;
            }

            OutNodeCounts[batchIdx] = count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool TryFindEdgeTarget(
            in VoxelVolumeReadOnly ro,
            int3 air,
            int3 n,
            byte faceDir,
            int3 tangent,
            out int3 targetAir,
            out byte targetFaceDir
        )
        {
            // Type 2: Inner 90-degree corner (tangent neighbor is solid -> wrap onto face facing -tangent inside same air voxel)
            var stepAir = air + tangent;
            if (!ro.IsVoxelInBounds(stepAir))
            {
                targetAir = default;
                targetFaceDir = 0;
                return false;
            }

            if (ro.GetCell(stepAir).IsSolid)
            {
                targetAir = air;
                targetFaceDir = SurfaceFaceMath.DirToFaceDir(-tangent);
                return true;
            }

            // Type 1: Planar step (support solid directly under stepAir)
            var stepSupport = stepAir - n;
            if (ro.IsVoxelInBounds(stepSupport) && ro.GetCell(stepSupport).IsSolid)
            {
                targetAir = stepAir;
                targetFaceDir = faceDir;
                return true;
            }

            // Type 3: Outer 90-degree corner (wrap around corner of current solid voxel onto its +tangent face)
            if (ro.IsVoxelInBounds(stepSupport) && ro.GetCell(stepSupport).IsEmpty)
            {
                var cornerSolid = air - n;
                if (ro.IsVoxelInBounds(cornerSolid) && ro.GetCell(cornerSolid).IsSolid)
                {
                    targetAir = stepSupport;
                    targetFaceDir = SurfaceFaceMath.DirToFaceDir(tangent);
                    return true;
                }
            }

            targetAir = default;
            targetFaceDir = 0;
            return false;
        }
    }

    // Burst parallel Frame-0 live foothold validation + 1.5-voxel re-snap + gravity fall + W0-4c 2D Hinge Unfolding flow sampling.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstSurfaceFootholdAndFlowJob : IJobParallelFor
    {
        private const float DefaultArrivalRadiusMargin = 0.25f;

        public float DeltaTime;
        public byte HasGoals;
        public byte ResampleFlowOnly;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<CrowdGoalRuntime> ActiveGoals;

        [ReadOnly]
        public NativeParallelHashMap<int3, SurfaceChunkBurstView>.ReadOnly ChunkViews;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<int> GoalIds;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        public NativeArray<float3> Positions;
        public NativeArray<float3> Normals;
        public NativeArray<float3> Velocities;
        public NativeArray<byte> FallingFlags;

        public NativeArray<int> AssignedGoalSlots;

        [WriteOnly]
        public NativeArray<byte> NonConnectedMasks;

        [WriteOnly]
        public NativeArray<float3> DesiredVelocities;

        [WriteOnly]
        public NativeArray<float> DistancesToGoal;

        public NativeArray<byte> Statuses;

        public NativeArray<int3> AgentChunks;

        public NativeArray<byte> AgentChunkMissing;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                if (ResampleFlowOnly == 0)
                {
                    AgentChunkMissing[index] = 0;
                }

                return;
            }

            if (ResampleFlowOnly != 0)
            {
                if (AgentChunkMissing[index] == 0 || FallingFlags[index] != 0)
                {
                    return;
                }

                var st = Statuses[index];
                if (st == (byte)CrowdAgentStatus.Unreachable || st == (byte)CrowdAgentStatus.Falling)
                {
                    return;
                }

                var resampleCc = AgentChunks[index];
                var resampleSlot = AssignedGoalSlots[index];
                if (
                    !ChunkViews.TryGetValue(resampleCc, out var resampleView)
                    || resampleView.HasDynamic == 0
                    || resampleView.NodeCount == 0
                )
                {
                    return;
                }

                AgentChunkMissing[index] = 0;
                var resamplePos = Positions[index];
                var resampleNorm = math.normalizesafe(Normals[index], new float3(0f, 1f, 0f));
                if (HasGoals == 0)
                {
                    DesiredVelocities[index] = float3.zero;
                    DistancesToGoal[index] = 0f;
                    Statuses[index] = (byte)CrowdAgentStatus.Arrived;
                    return;
                }

                SampleSurfaceFlowFromView(index, resamplePos, resampleNorm, resampleCc, resampleSlot, in resampleView);
                return;
            }

            var pos = Positions[index];
            var norm = math.normalizesafe(Normals[index], new float3(0f, 1f, 0f));
            var vel = Velocities[index];
            var wasFalling = FallingFlags[index] != 0;

            // 1. Frame-0 live foothold validation against VoxelVolumeReadOnly
            var fh = ValidateFootholdLive(pos, norm, ref vel, wasFalling);
            Positions[index] = fh.Position;
            Normals[index] = fh.Normal;
            Velocities[index] = vel;
            NonConnectedMasks[index] = fh.NonConnectedEdgeMask;
            FallingFlags[index] = fh.IsFalling;

            var cc = VoxelMathUnity.VoxelToChunk(Volume.WorldToVoxel(fh.Position));
            AgentChunks[index] = cc;

            if (fh.IsUnreachable != 0)
            {
                Statuses[index] = (byte)CrowdAgentStatus.Unreachable;
                DesiredVelocities[index] = float3.zero;
                AgentChunkMissing[index] = 0;
                return;
            }

            if (fh.IsFalling != 0)
            {
                Statuses[index] = (byte)CrowdAgentStatus.Falling;
                DesiredVelocities[index] = vel;
                AgentChunkMissing[index] = 0;
                return;
            }

            // Resolve goal slot
            var goalId = GoalIds[index];
            var slot = CrowdGoalSlotManager.AllGoalsSlot;
            if (goalId >= 0)
            {
                for (var g = 0; g < ActiveGoals.Length; g++)
                {
                    if (ActiveGoals[g].GoalId == goalId)
                    {
                        slot = ActiveGoals[g].AssignedSlot;
                        break;
                    }
                }
            }

            AssignedGoalSlots[index] = slot;

            if (!ChunkViews.TryGetValue(cc, out var view) || view.HasDynamic == 0 || view.NodeCount == 0)
            {
                AgentChunkMissing[index] = 1;
                DesiredVelocities[index] = float3.zero;
                DistancesToGoal[index] = float.MaxValue;
                Statuses[index] = (byte)(HasGoals != 0 ? CrowdAgentStatus.WaitingForPath : CrowdAgentStatus.Arrived);
                return;
            }

            AgentChunkMissing[index] = 0;
            if (HasGoals == 0)
            {
                DesiredVelocities[index] = float3.zero;
                Statuses[index] = (byte)CrowdAgentStatus.Arrived;
                return;
            }

            SampleSurfaceFlowFromView(index, fh.Position, fh.Normal, cc, slot, in view);
        }

        private void SampleSurfaceFlowFromView(
            int index,
            float3 currentPos,
            float3 currentNorm,
            int3 cc,
            int slot,
            in SurfaceChunkBurstView view
        )
        {
            var vel = Velocities[index];
            var goalId = GoalIds[index];

            // 2. Sample W0-4c 2D Hinge Unfolding direction directly in Burst (with seamless 90-degree inner/outer corner wrap)
            if (
                !TrySample2DHingeInBurst(
                    in view,
                    cc,
                    ref currentPos,
                    currentNorm,
                    slot,
                    out var tangentDir,
                    out var faceNorm,
                    out var estDist,
                    out var edgeMask
                )
            )
            {
                DesiredVelocities[index] = float3.zero;
                DistancesToGoal[index] = float.MaxValue;
                Statuses[index] = (byte)CrowdAgentStatus.Unreachable;
                return;
            }

            Positions[index] = currentPos;
            Normals[index] = faceNorm;
            NonConnectedMasks[index] = edgeMask;
            if (math.dot(currentNorm, faceNorm) < 0.5f)
            {
                Velocities[index] = tangentDir * math.length(vel);
            }

            ResolveTargetGoal(goalId, currentPos, out var targetGoalPos, out var goalRadius);
            var actualDist = math.distance(currentPos, targetGoalPos);
            var stopRadius = math.max(StoppingDistances[index], goalRadius + DefaultArrivalRadiusMargin);
            var samePlanarNearGoal =
                actualDist <= stopRadius * 3.0f
                && math.abs(math.dot(targetGoalPos - currentPos, faceNorm)) <= Volume.VoxelSize * 1.25f;
            DistancesToGoal[index] = samePlanarNearGoal ? actualDist : math.max(estDist, actualDist);

            if (actualDist <= stopRadius || math.lengthsq(tangentDir) <= 1e-4f)
            {
                DesiredVelocities[index] = float3.zero;
                Statuses[index] = (byte)CrowdAgentStatus.Arrived;
            }
            else
            {
                // On the same planar surface near the goal, steer smoothly along direct radial projection to avoid discrete voxel orbiting
                if (samePlanarNearGoal)
                {
                    var toGoal = targetGoalPos - currentPos;
                    var planar = toGoal - faceNorm * math.dot(toGoal, faceNorm);
                    var midPt = (currentPos + targetGoalPos) * 0.5f + faceNorm * (Volume.VoxelSize * 0.25f);
                    var midV = Volume.WorldToVoxel(midPt);
                    if (math.lengthsq(planar) > 1e-4f && Volume.IsVoxelInBounds(midV) && Volume.GetCell(midV).IsEmpty)
                    {
                        tangentDir = math.normalize(planar);
                    }
                }

                var speed = MaxSpeeds[index];
                var slowScale = math.saturate((actualDist - stopRadius) / math.max(0.5f, stopRadius * 2.5f));
                var targetSpeed = math.max(speed * 0.18f, speed * slowScale);
                DesiredVelocities[index] = tangentDir * targetSpeed;
                Statuses[index] = (byte)CrowdAgentStatus.Moving;
            }
        }

        private void ResolveTargetGoal(int goalId, float3 pos, out float3 goalPos, out float goalRadius)
        {
            if (goalId >= 0)
            {
                for (var g = 0; g < ActiveGoals.Length; g++)
                {
                    if (ActiveGoals[g].GoalId == goalId)
                    {
                        goalPos = ActiveGoals[g].Position;
                        goalRadius = ActiveGoals[g].Radius;
                        return;
                    }
                }
            }

            var bestIdx = 0;
            var bestDistSq = math.distancesq(pos, ActiveGoals[0].Position);
            for (var g = 1; g < ActiveGoals.Length; g++)
            {
                var dSq = math.distancesq(pos, ActiveGoals[g].Position);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = g;
                }
            }

            goalPos = ActiveGoals[bestIdx].Position;
            goalRadius = ActiveGoals[bestIdx].Radius;
        }

        private SurfaceFootholdResult ValidateFootholdLive(
            float3 position,
            float3 norm,
            ref float3 velocity,
            bool currentlyFalling
        )
        {
            if (!currentlyFalling)
            {
                var airVoxel = Volume.WorldToVoxel(position + norm * (Volume.VoxelSize * 0.25f));
                var faceDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(norm));
                var solidVoxel = airVoxel - SurfaceFaceMath.FaceNormalInt(faceDir);
                if (
                    Volume.IsVoxelInBounds(airVoxel)
                    && Volume.GetCell(airVoxel).IsEmpty
                    && Volume.IsVoxelInBounds(solidVoxel)
                    && Volume.GetCell(solidVoxel).IsSolid
                )
                {
                    byte edgeMask = 0;
                    var cc = VoxelMathUnity.VoxelToChunk(airVoxel);
                    if (ChunkViews.TryGetValue(cc, out var view) && view.NodeCount > 0)
                    {
                        var fIdx = BinarySearchFace(
                            in view,
                            SurfaceFaceMath.PackLocalFaceKey(VoxelMathUnity.VoxelToLocal(airVoxel), faceDir)
                        );
                        if (fIdx >= 0)
                        {
                            edgeMask = view.Nodes[fIdx].NonConnectedEdgeMask;
                        }
                    }

                    return new SurfaceFootholdResult
                    {
                        Position = position,
                        Normal = (float3)SurfaceFaceMath.FaceNormalInt(faceDir),
                        HasFoothold = 1,
                        IsFalling = 0,
                        IsUnreachable = 0,
                        NonConnectedEdgeMask = edgeMask,
                    };
                }

                if (TryResnapLiveVoxelFace(position, out var snappedPos, out var snappedNormal))
                {
                    return new SurfaceFootholdResult
                    {
                        Position = snappedPos,
                        Normal = snappedNormal,
                        HasFoothold = 1,
                        IsFalling = 0,
                        IsUnreachable = 0,
                        NonConnectedEdgeMask = 0,
                    };
                }
            }

            // Gravity fall up to 32m downward scan for a +Y floor
            var fallSpeed = math.min(
                SurfaceSparseFlowField.TerminalFallSpeedMetersPerSecond,
                math.max(0f, -velocity.y) + SurfaceSparseFlowField.GravityMetersPerSecondSq * DeltaTime
            );
            velocity = new float3(velocity.x * 0.85f, -fallSpeed, velocity.z * 0.85f);
            var nextPos = position + velocity * DeltaTime;

            var maxScanVoxels = (int)math.ceil(SurfaceSparseFlowField.MaxFallLandingScanMeters * Volume.InvVoxelSize);
            var probeVoxel = Volume.WorldToVoxel(nextPos);
            var foundLanding = false;
            var landingY = probeVoxel.y;
            for (var dy = 0; dy <= maxScanVoxels; dy++)
            {
                var v = new int3(probeVoxel.x, probeVoxel.y - dy, probeVoxel.z);
                if (!Volume.IsVoxelInBounds(v))
                {
                    break;
                }

                var below = v + new int3(0, -1, 0);
                if (Volume.GetCell(v).IsEmpty && Volume.IsVoxelInBounds(below) && Volume.GetCell(below).IsSolid)
                {
                    foundLanding = true;
                    landingY = v.y;
                    break;
                }
            }

            if (!foundLanding)
            {
                velocity = float3.zero;
                return new SurfaceFootholdResult
                {
                    Position = position,
                    Normal = new float3(0f, 1f, 0f),
                    HasFoothold = 0,
                    IsFalling = 0,
                    IsUnreachable = 1,
                    NonConnectedEdgeMask = 0,
                };
            }

            var floorWorldY = Volume.Origin.y + landingY * Volume.VoxelSize;
            if (nextPos.y <= floorWorldY + Volume.VoxelSize * 0.15f)
            {
                velocity = new float3(velocity.x, 0f, velocity.z);
                return new SurfaceFootholdResult
                {
                    Position = new float3(nextPos.x, floorWorldY, nextPos.z),
                    Normal = new float3(0f, 1f, 0f),
                    HasFoothold = 1,
                    IsFalling = 0,
                    IsUnreachable = 0,
                    NonConnectedEdgeMask = 0,
                };
            }

            return new SurfaceFootholdResult
            {
                Position = nextPos,
                Normal = new float3(0f, 1f, 0f),
                HasFoothold = 0,
                IsFalling = 1,
                IsUnreachable = 0,
                NonConnectedEdgeMask = 0,
            };
        }

        private bool TryResnapLiveVoxelFace(float3 worldPos, out float3 snappedPos, out float3 snappedNormal)
        {
            var seedVoxel = Volume.WorldToVoxel(worldPos);
            var maxDistSq =
                SurfaceSparseFlowField.FootholdResnapRadiusVoxels
                * SurfaceSparseFlowField.FootholdResnapRadiusVoxels
                * Volume.VoxelSize
                * Volume.VoxelSize;
            var bestDistSq = maxDistSq;
            var found = false;
            snappedPos = worldPos;
            snappedNormal = new float3(0f, 1f, 0f);

            for (var dz = -2; dz <= 2; dz++)
            {
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        var air = seedVoxel + new int3(dx, dy, dz);
                        if (!Volume.IsVoxelInBounds(air) || !Volume.GetCell(air).IsEmpty)
                        {
                            continue;
                        }

                        for (byte f = 0; f < SurfaceFaceMath.FaceDirCount; f++)
                        {
                            var nInt = SurfaceFaceMath.FaceNormalInt(f);
                            var solid = air - nInt;
                            if (!Volume.IsVoxelInBounds(solid) || !Volume.GetCell(solid).IsSolid)
                            {
                                continue;
                            }

                            var center = SurfaceFaceMath.ComputeFaceWorldCenter(
                                air,
                                f,
                                Volume.Origin,
                                Volume.VoxelSize
                            );
                            var nFloat = (float3)nInt;
                            var offset = worldPos - center;
                            var tangentOffset = offset - nFloat * math.dot(offset, nFloat);
                            var halfSpan = Volume.VoxelSize * 0.45f;
                            var clampedTangent = math.clamp(tangentOffset, -halfSpan, halfSpan);
                            var closestOnFace = center + clampedTangent + nFloat * (Volume.VoxelSize * 0.02f);
                            var dSq = math.distancesq(worldPos, closestOnFace);
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                snappedPos = closestOnFace;
                                snappedNormal = nFloat;
                                found = true;
                            }
                        }
                    }
                }
            }

            return found;
        }

        private bool TrySample2DHingeInBurst(
            in SurfaceChunkBurstView view,
            int3 chunkCoord,
            ref float3 worldPos,
            float3 preferredNormal,
            int goalSlot,
            out float3 tangentDirection,
            out float3 faceNormal,
            out float estimatedDistanceMeters,
            out byte nonConnectedEdgeMask
        )
        {
            tangentDirection = float3.zero;
            faceNormal = preferredNormal;
            estimatedDistanceMeters = float.MaxValue;
            nonConnectedEdgeMask = 0;

            var faceIdx = FindClosestFaceInView(in view, chunkCoord, worldPos, preferredNormal);
            if (faceIdx < 0)
            {
                return false;
            }

            var node = view.Nodes[faceIdx];
            faceNormal = (float3)SurfaceFaceMath.FaceNormalInt(node.FaceDir);
            nonConnectedEdgeMask = node.NonConnectedEdgeMask;

            var clampedSlot = math.clamp(goalSlot, 0, CrowdGoalSlotManager.SlotCount - 1);
            var slotBase = clampedSlot * view.NodeCount;
            var curDist = view.SlotDistances[slotBase + faceIdx];
            if (curDist >= BurstSurfaceChunkIntegrateJob.UnreachableDist)
            {
                return false;
            }

            estimatedDistanceMeters = curDist * 0.1f * Volume.VoxelSize;

            var curAir =
                chunkCoord * VoxelGridCoord.ChunkSize + SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
            var curCenter = SurfaceFaceMath.ComputeFaceWorldCenter(
                curAir,
                node.FaceDir,
                Volume.Origin,
                Volume.VoxelSize
            );

            var bestNbCenter = curCenter;
            var bestNbNormal = faceNormal;
            var bestNbAir = curAir;
            var bestNbEdgeMask = nonConnectedEdgeMask;
            var bestTotalCost = int.MaxValue;
            var foundLower = false;

            var hasForwardSeamFallback = false;
            var seamNbCenter = curCenter;
            var seamNbNormal = faceNormal;
            var seamNbAir = curAir;
            var seamNbEdgeMask = nonConnectedEdgeMask;
            var seamBestChunkDist = ushort.MaxValue;
            var myChunkDist = view.GetSlotChunkDist(clampedSlot);

            for (var e = 0; e < 4; e++)
            {
                var nbRef = node.GetNeighbor(e);
                if (nbRef == SurfaceFaceMath.InvalidNeighbor)
                {
                    continue;
                }

                ushort nbDist;
                int3 nbAir;
                byte nbFaceDir;
                int nbBaseCost;
                byte nbEdgeMask;

                if ((nbRef & SurfaceFaceMath.CrossChunkNeighborFlag) == 0)
                {
                    if (nbRef >= view.NodeCount)
                    {
                        continue;
                    }

                    nbDist = view.SlotDistances[slotBase + nbRef];
                    var nbNode = view.Nodes[nbRef];
                    nbAir =
                        chunkCoord * VoxelGridCoord.ChunkSize
                        + SurfaceFaceMath.UnpackLocalCoord(nbNode.PackedLocalCoord);
                    nbFaceDir = nbNode.FaceDir;
                    nbBaseCost = nbNode.BaseCost;
                    nbEdgeMask = nbNode.NonConnectedEdgeMask;
                }
                else
                {
                    var linkIdx = nbRef & SurfaceFaceMath.CrossChunkIndexMask;
                    if (linkIdx >= view.BorderLinkCount)
                    {
                        continue;
                    }

                    var link = view.BorderLinks[linkIdx];
                    if (
                        !ChunkViews.TryGetValue(link.TargetChunk, out var nbView)
                        || link.TargetLocalFace >= nbView.NodeCount
                    )
                    {
                        continue;
                    }

                    var nbChunkDist = nbView.GetSlotChunkDist(clampedSlot);
                    // Enforce strict inter-chunk monotonicity: never bounce backwards into a farther upstream chunk
                    if (nbChunkDist > myChunkDist)
                    {
                        continue;
                    }

                    var nbNode = nbView.Nodes[link.TargetLocalFace];
                    nbAir =
                        link.TargetChunk * VoxelGridCoord.ChunkSize
                        + SurfaceFaceMath.UnpackLocalCoord(nbNode.PackedLocalCoord);
                    nbFaceDir = nbNode.FaceDir;
                    nbBaseCost = nbNode.BaseCost;
                    nbEdgeMask = nbNode.NonConnectedEdgeMask;

                    if (nbView.HasDynamic == 0)
                    {
                        if (nbChunkDist < myChunkDist && nbChunkDist < seamBestChunkDist)
                        {
                            seamBestChunkDist = nbChunkDist;
                            seamNbAir = nbAir;
                            seamNbNormal = (float3)SurfaceFaceMath.FaceNormalInt(nbFaceDir);
                            seamNbCenter = SurfaceFaceMath.ComputeFaceWorldCenter(
                                nbAir,
                                nbFaceDir,
                                Volume.Origin,
                                Volume.VoxelSize
                            );
                            seamNbEdgeMask = nbEdgeMask;
                            hasForwardSeamFallback = true;
                        }

                        continue;
                    }

                    nbDist = nbView.SlotDistances[clampedSlot * nbView.NodeCount + link.TargetLocalFace];
                    if (nbDist >= curDist)
                    {
                        // Allow crossing forward into a strictly closer downstream chunk even during coarse-to-exact refresh
                        if (
                            nbChunkDist < myChunkDist
                            && nbDist < BurstSurfaceChunkIntegrateJob.UnreachableDist
                            && nbChunkDist < seamBestChunkDist
                        )
                        {
                            seamBestChunkDist = nbChunkDist;
                            seamNbAir = nbAir;
                            seamNbNormal = (float3)SurfaceFaceMath.FaceNormalInt(nbFaceDir);
                            seamNbCenter = SurfaceFaceMath.ComputeFaceWorldCenter(
                                nbAir,
                                nbFaceDir,
                                Volume.Origin,
                                Volume.VoxelSize
                            );
                            seamNbEdgeMask = nbEdgeMask;
                            hasForwardSeamFallback = true;
                        }

                        continue;
                    }
                }

                if (nbDist >= curDist)
                {
                    continue;
                }

                var totalCost = nbBaseCost + nbDist;
                if (totalCost < bestTotalCost)
                {
                    bestTotalCost = totalCost;
                    bestNbAir = nbAir;
                    bestNbNormal = (float3)SurfaceFaceMath.FaceNormalInt(nbFaceDir);
                    bestNbCenter = SurfaceFaceMath.ComputeFaceWorldCenter(
                        nbAir,
                        nbFaceDir,
                        Volume.Origin,
                        Volume.VoxelSize
                    );
                    bestNbEdgeMask = nbEdgeMask;
                    foundLower = true;
                }
            }

            if (!foundLower)
            {
                if (!hasForwardSeamFallback)
                {
                    return true;
                }

                bestNbAir = seamNbAir;
                bestNbNormal = seamNbNormal;
                bestNbCenter = seamNbCenter;
                bestNbEdgeMask = seamNbEdgeMask;
            }

            float3 desiredRaw;
            var isCornerWrap = math.dot(faceNormal, bestNbNormal) < 0.5f;
            if (isCornerWrap)
            {
                var isInner = math.all(curAir == bestNbAir);
                var sign = isInner ? -0.25f : 0.25f;
                var sharedEdgeMid =
                    (curCenter + bestNbCenter) * 0.5f + (faceNormal + bestNbNormal) * (sign * Volume.VoxelSize);
                desiredRaw = sharedEdgeMid - curCenter;
                var projectedCorner = desiredRaw - faceNormal * math.dot(desiredRaw, faceNormal);
                tangentDirection = math.normalizesafe(projectedCorner, float3.zero);

                // Seamlessly wrap onto the perpendicular wall/ceiling/terrace face once reaching the shared hinge edge
                var distToHinge = math.dot(sharedEdgeMid - worldPos, tangentDirection);
                if (distToHinge <= Volume.VoxelSize * 0.45f)
                {
                    var lateralAxis = math.cross(faceNormal, bestNbNormal);
                    var lateralClamp = Volume.VoxelSize * 0.45f;
                    var lateralOffset =
                        lateralAxis
                        * math.clamp(math.dot(worldPos - bestNbCenter, lateralAxis), -lateralClamp, lateralClamp);
                    var oldNormal = faceNormal;
                    faceNormal = bestNbNormal;
                    nonConnectedEdgeMask = bestNbEdgeMask;
                    worldPos = bestNbCenter + lateralOffset + bestNbNormal * (Volume.VoxelSize * 0.05f);
                    tangentDirection = isInner ? oldNormal : -oldNormal;
                    return true;
                }

                return math.lengthsq(tangentDirection) > 1e-4f;
            }
            else
            {
                desiredRaw = bestNbCenter - curCenter;
            }

            var projected = desiredRaw - faceNormal * math.dot(desiredRaw, faceNormal);
            tangentDirection = math.normalizesafe(projected, float3.zero);
            return math.lengthsq(tangentDirection) > 1e-4f;
        }

        private int FindClosestFaceInView(
            in SurfaceChunkBurstView view,
            int3 chunkCoord,
            float3 worldPos,
            float3 preferredNormal
        )
        {
            var probeAir = Volume.WorldToVoxel(worldPos + preferredNormal * (Volume.VoxelSize * 0.25f));
            var faceDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(preferredNormal));
            if (math.all(VoxelMathUnity.VoxelToChunk(probeAir) == chunkCoord))
            {
                var direct = BinarySearchFace(
                    in view,
                    SurfaceFaceMath.PackLocalFaceKey(VoxelMathUnity.VoxelToLocal(probeAir), faceDir)
                );
                if (direct >= 0)
                {
                    return direct;
                }
            }

            // Fallback: 3x3x3 neighborhood binary search inside this chunk
            var origin = chunkCoord * VoxelGridCoord.ChunkSize;
            var bestIdx = -1;
            var bestScore = float.MaxValue;
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var v = probeAir + new int3(dx, dy, dz);
                        var local = v - origin;
                        if (math.any(local < 0) || math.any(local >= VoxelGridCoord.ChunkSize))
                        {
                            continue;
                        }

                        var packedBase = SurfaceFaceMath.PackLocalCoord(local) << 3;
                        for (byte f = 0; f < SurfaceFaceMath.FaceDirCount; f++)
                        {
                            var idx = BinarySearchFace(in view, packedBase | f);
                            if (idx < 0)
                            {
                                continue;
                            }

                            var center = SurfaceFaceMath.ComputeFaceWorldCenter(v, f, Volume.Origin, Volume.VoxelSize);
                            var score =
                                math.distancesq(worldPos, center)
                                + (1f - math.dot((float3)SurfaceFaceMath.FaceNormalInt(f), preferredNormal)) * 0.25f;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestIdx = idx;
                            }
                        }
                    }
                }
            }

            return bestIdx;
        }

        // O(log N) binary search over Nodes sorted by (PackedLocalCoord << 3) | FaceDir (zero extra memory).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int BinarySearchFace(in SurfaceChunkBurstView view, int targetKey)
        {
            var lo = 0;
            var hi = view.NodeCount - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var n = view.Nodes[mid];
                var key = (n.PackedLocalCoord << 3) | n.FaceDir;
                if (key == targetKey)
                {
                    return mid;
                }

                if (key < targetKey)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return -1;
        }
    }

    // Burst parallel Surface position integrator.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstSurfaceIntegrateJob : IJobParallelFor
    {
        public float DeltaTime;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<byte> FallingFlags;

        [ReadOnly]
        public NativeArray<byte> Statuses;

        [ReadOnly]
        public NativeArray<float3> Normals;

        [ReadOnly]
        public NativeArray<float3> SolvedVelocities;

        public NativeArray<float3> Positions;

        [WriteOnly]
        public NativeArray<float3> Velocities;

        public void Execute(int index)
        {
            if (
                ActiveFlags[index] == 0
                || FallingFlags[index] != 0
                || Statuses[index] == (byte)CrowdAgentStatus.Unreachable
            )
            {
                return;
            }

            var vel = SolvedVelocities[index];
            var curPos = Positions[index];
            var normalOffset = Normals[index] * (Volume.VoxelSize * 0.25f);
            var nextPos = curPos + vel * DeltaTime;
            var nextV = Volume.WorldToVoxel(nextPos + normalOffset);
            if (Volume.IsVoxelInBounds(nextV) && Volume.GetCell(nextV).IsEmpty)
            {
                Positions[index] = nextPos;
                Velocities[index] = vel;
                return;
            }

            // Slide along non-blocked axes when diagonal velocity clips a perpendicular wall corner
            var slidePos = curPos;
            var slideVel = float3.zero;
            var tryX = new float3(nextPos.x, slidePos.y, slidePos.z);
            var vx = Volume.WorldToVoxel(tryX + normalOffset);
            if (Volume.IsVoxelInBounds(vx) && Volume.GetCell(vx).IsEmpty)
            {
                slidePos.x = tryX.x;
                slideVel.x = vel.x;
            }

            var tryY = new float3(slidePos.x, nextPos.y, slidePos.z);
            var vy = Volume.WorldToVoxel(tryY + normalOffset);
            if (Volume.IsVoxelInBounds(vy) && Volume.GetCell(vy).IsEmpty)
            {
                slidePos.y = tryY.y;
                slideVel.y = vel.y;
            }

            var tryZ = new float3(slidePos.x, slidePos.y, nextPos.z);
            var vz = Volume.WorldToVoxel(tryZ + normalOffset);
            if (Volume.IsVoxelInBounds(vz) && Volume.GetCell(vz).IsEmpty)
            {
                slidePos.z = tryZ.z;
                slideVel.z = vel.z;
            }

            Positions[index] = slidePos;
            Velocities[index] = slideVel;
        }
    }

    // Burst parallel cross-chunk Surface border edge linker (replaces managed LinkBorderEdgesForChunk during destruction).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstLinkSurfaceBordersJob : IJobParallelFor
    {
        public const int MaxBordersPerChunk = 2048;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<int3> TargetChunks;

        [ReadOnly]
        public NativeParallelHashMap<int3, SurfaceChunkBurstView>.ReadOnly ChunkViews;

        [NativeDisableParallelForRestriction]
        public NativeArray<SurfaceBorderLink> OutBorderLinks;

        [WriteOnly]
        public NativeArray<int> OutBorderCounts;

        public void Execute(int batchIdx)
        {
            var chunkCoord = TargetChunks[batchIdx];
            if (!ChunkViews.TryGetValue(chunkCoord, out var view) || view.NodeCount <= 0)
            {
                OutBorderCounts[batchIdx] = 0;
                return;
            }

            var origin = chunkCoord * VoxelGridCoord.ChunkSize;
            var linkBase = batchIdx * MaxBordersPerChunk;
            var linkCount = 0;

            for (var i = 0; i < view.NodeCount; i++)
            {
                var node = view.Nodes[i];
                var local = SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
                if (local.x > 0 && local.x < 15 && local.y > 0 && local.y < 15 && local.z > 0 && local.z < 15)
                {
                    continue;
                }

                var air = origin + local;
                var n = SurfaceFaceMath.FaceNormalInt(node.FaceDir);
                SurfaceFaceMath.GetFaceTangents(node.FaceDir, out var t0, out var t1, out var t2, out var t3);
                var modified = false;

                for (var e = 0; e < 4; e++)
                {
                    var curNb = node.GetNeighbor(e);
                    if (
                        curNb != SurfaceFaceMath.InvalidNeighbor
                        && (curNb & SurfaceFaceMath.CrossChunkNeighborFlag) == 0
                    )
                    {
                        continue;
                    }

                    var t = e == 0 ? t0 : (e == 1 ? t1 : (e == 2 ? t2 : t3));
                    if (
                        BurstExtractSurfaceChunksBatchJob.TryFindEdgeTarget(
                            in Volume,
                            air,
                            n,
                            node.FaceDir,
                            t,
                            out var targetAir,
                            out var targetDir
                        )
                    )
                    {
                        var targetChunk = VoxelMathUnity.VoxelToChunk(targetAir);
                        if (
                            !math.all(targetChunk == chunkCoord)
                            && ChunkViews.TryGetValue(targetChunk, out var nbView)
                            && nbView.NodeCount > 0
                        )
                        {
                            var tLocal = VoxelMathUnity.VoxelToLocal(targetAir);
                            var nbLocalFace = BurstSurfaceFootholdAndFlowJob.BinarySearchFace(
                                in nbView,
                                SurfaceFaceMath.PackLocalFaceKey(tLocal, targetDir)
                            );
                            if (nbLocalFace >= 0 && linkCount < MaxBordersPerChunk)
                            {
                                var isInner = math.all(targetAir == air);
                                OutBorderLinks[linkBase + linkCount] = new SurfaceBorderLink
                                {
                                    TargetChunk = targetChunk,
                                    SourceLocalFace = (ushort)i,
                                    TargetLocalFace = (ushort)nbLocalFace,
                                    TargetFaceDir = targetDir,
                                    IsInnerCorner = (byte)(isInner ? 1 : 0),
                                };
                                node.SetNeighbor(e, (ushort)(SurfaceFaceMath.CrossChunkNeighborFlag | linkCount));
                                node.NonConnectedEdgeMask &= (byte)~(1 << e);
                                linkCount++;
                                modified = true;
                            }
                        }
                    }
                    else
                    {
                        node.SetNeighbor(e, SurfaceFaceMath.InvalidNeighbor);
                        node.NonConnectedEdgeMask |= (byte)(1 << e);
                        modified = true;
                    }
                }

                if (modified)
                {
                    view.Nodes[i] = node;
                }
            }

            OutBorderCounts[batchIdx] = linkCount;
        }
    }

    internal struct SurfaceChunkIntegrateTask
    {
        public SurfaceChunkBurstView ChunkView;
        public int SlotIndex;
        public int SeedStart;
        public int SeedCount;
        public int ScratchSlotIndex;
    }

    // Parallel multi-slot Surface chunk Dial integration sharing CrowdScratchPool across all CPU cores.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstSurfaceChunkIntegrateBatchJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<SurfaceChunkIntegrateTask> Tasks;

        [ReadOnly]
        public NativeArray<SurfaceChunkSeed> AllSeeds;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> ScratchPoolRaw;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> OutUsedCoarseFlags;

        public void Execute(int taskIndex)
        {
            if (OutUsedCoarseFlags.IsCreated && taskIndex < OutUsedCoarseFlags.Length)
            {
                OutUsedCoarseFlags[taskIndex] = 0;
            }

            var task = Tasks[taskIndex];
            var view = task.ChunkView;
            var faceCount = view.NodeCount;
            if (faceCount <= 0 || view.SlotDistances == null)
            {
                return;
            }

            var slotDistances = view.SlotDistances + task.SlotIndex * faceCount;
            UnsafeUtility.MemSet(slotDistances, 0xFF, (long)faceCount * sizeof(ushort));

            if (task.SeedCount <= 0)
            {
                return;
            }

            var rawPtr = (byte*)ScratchPoolRaw.GetUnsafePtr();
            var scratchPtr = rawPtr + task.ScratchSlotIndex * CrowdScratchPool.BytesPerSlot;
            var queue = CrowdDialQueuePtr.Initialize(scratchPtr, faceCount);
            var minSeed = int.MaxValue;
            var seedEnd = task.SeedStart + task.SeedCount;
            var usedCoarse = false;
            var gotAnyExact = false;
            for (var i = task.SeedStart; i < seedEnd; i++)
            {
                var s = AllSeeds[i];
                if ((uint)s.LocalFaceIndex >= (uint)faceCount)
                {
                    continue;
                }

                var seedDist = s.InitialDistance;
                var gotExactThisSeed = false;
                if (s.HasDynamicNeighbor != 0 && s.NeighborDistPtr != null)
                {
                    var exactNbDist = *s.NeighborDistPtr;
                    if (exactNbDist < BurstSurfaceChunkIntegrateJob.UnreachableDist - s.NeighborNodeCost)
                    {
                        seedDist = (ushort)(exactNbDist + s.NeighborNodeCost);
                        gotExactThisSeed = true;
                    }
                }

                if (s.IsBorderSeed != 0)
                {
                    if (gotExactThisSeed)
                    {
                        gotAnyExact = true;
                    }
                    else
                    {
                        usedCoarse = true;
                    }
                }

                if (seedDist < slotDistances[s.LocalFaceIndex])
                {
                    slotDistances[s.LocalFaceIndex] = seedDist;
                    queue.PushOrDecrease(s.LocalFaceIndex, seedDist);
                    if (seedDist < minSeed)
                    {
                        minSeed = seedDist;
                    }
                }
            }

            if (OutUsedCoarseFlags.IsCreated && taskIndex < OutUsedCoarseFlags.Length)
            {
                OutUsedCoarseFlags[taskIndex] = (byte)(usedCoarse && !gotAnyExact ? 1 : 0);
            }

            if (minSeed < int.MaxValue)
            {
                queue.Cursor = minSeed & CrowdDialQueuePtr.BucketMask;
            }

            var nodes = view.Nodes;
            var density = view.Density;
            while (queue.Count > 0)
            {
                var cur = queue.PopMin();
                if (cur < 0)
                {
                    break;
                }

                var curDist = (int)slotDistances[cur];
                if (curDist >= BurstSurfaceChunkIntegrateJob.UnreachableDist)
                {
                    continue;
                }

                var node = nodes[cur];
                for (var e = 0; e < 4; e++)
                {
                    var nb = node.GetNeighbor(e);
                    if (nb == SurfaceFaceMath.InvalidNeighbor || (nb & SurfaceFaceMath.CrossChunkNeighborFlag) != 0)
                    {
                        continue;
                    }

                    var nbNode = nodes[nb];
                    if (nbNode.BaseCost >= 255)
                    {
                        continue;
                    }

                    var stepCost =
                        math.max(1, (int)nbNode.BaseCost)
                        + (density != null ? density[nb] * BurstSurfaceChunkIntegrateJob.DensityCostScale : 0);
                    var cand = curDist + stepCost;
                    if (cand < slotDistances[nb] && cand < BurstSurfaceChunkIntegrateJob.UnreachableDist)
                    {
                        slotDistances[nb] = (ushort)cand;
                        queue.PushOrDecrease(nb, cand);
                    }
                }
            }
        }
    }

    // Single-slot sequential Surface chunk Dial integration executed asynchronously on one worker thread.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstSurfaceChunkIntegrateSequenceJob : IJob
    {
        [ReadOnly]
        public NativeArray<SurfaceChunkIntegrateTask> Tasks;

        [ReadOnly]
        public NativeArray<SurfaceChunkSeed> AllSeeds;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> ScratchPoolRaw;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> OutUsedCoarseFlags;

        public void Execute()
        {
            var batch = new BurstSurfaceChunkIntegrateBatchJob
            {
                Tasks = Tasks,
                AllSeeds = AllSeeds,
                ScratchPoolRaw = ScratchPoolRaw,
                OutUsedCoarseFlags = OutUsedCoarseFlags,
            };
            for (var i = 0; i < Tasks.Length; i++)
            {
                batch.Execute(i);
            }
        }
    }
}
