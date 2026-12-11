using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.FlowField.Internal
{
    internal static class SurfaceMaskFlags
    {
        public const byte FaceMask = 0x3F;
        public const byte SolidBit = 1 << 7;
    }

    internal static class FlowFieldNeighborRules
    {
        public const int GroundElevationCostPenaltyPerVoxel = 4;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CanTransitionGround(
            in NativeArray<byte> costField,
            in NativeArray<byte> surfaceMasks,
            in FlowFieldGridBounds bounds,
            int3 fromCell,
            int3 toCell,
            int maxStepVoxels,
            int maxDropVoxels
        )
        {
            var dx = toCell.x - fromCell.x;
            var dy = toCell.y - fromCell.y;
            var dz = toCell.z - fromCell.z;
            if ((dx == 0 && dz == 0) || math.abs(dx) > 1 || math.abs(dz) > 1)
            {
                return false;
            }

            if (dy > maxStepVoxels || dy < -maxDropVoxels)
            {
                return false;
            }

            if (!bounds.IsInBounds(toCell))
            {
                return false;
            }

            if (costField[bounds.CellToIndex(toCell)] == FlowFieldConstants.ImpassableCost)
            {
                return false;
            }

            if (
                dy != 0
                && !FlowFieldStepValidation.HasVerticalClearanceForStep(in surfaceMasks, in bounds, fromCell, toCell)
            )
            {
                return false;
            }

            if (dx != 0 && dz != 0)
            {
                if (dy == 0)
                {
                    var cA = costField[bounds.CellToIndex(new int3(toCell.x, fromCell.y, fromCell.z))];
                    var cB = costField[bounds.CellToIndex(new int3(fromCell.x, fromCell.y, toCell.z))];
                    if (cA == FlowFieldConstants.ImpassableCost || cB == FlowFieldConstants.ImpassableCost)
                    {
                        return false;
                    }
                }
                else
                {
                    var highY = math.max(fromCell.y, toCell.y);
                    var highA = bounds.CellToIndex(new int3(toCell.x, highY, fromCell.z));
                    var highB = bounds.CellToIndex(new int3(fromCell.x, highY, toCell.z));
                    if (
                        (surfaceMasks[highA] & SurfaceMaskFlags.SolidBit) != 0
                        || (surfaceMasks[highB] & SurfaceMaskFlags.SolidBit) != 0
                    )
                    {
                        return false;
                    }

                    // 逆展開と順方向展開で斜め角抜け判定が非対称になるのを防ぐため両端の高さで対称判定する
                    var colAPassable =
                        costField[bounds.CellToIndex(new int3(toCell.x, fromCell.y, fromCell.z))]
                            != FlowFieldConstants.ImpassableCost
                        || costField[bounds.CellToIndex(new int3(toCell.x, toCell.y, fromCell.z))]
                            != FlowFieldConstants.ImpassableCost;
                    var colBPassable =
                        costField[bounds.CellToIndex(new int3(fromCell.x, fromCell.y, toCell.z))]
                            != FlowFieldConstants.ImpassableCost
                        || costField[bounds.CellToIndex(new int3(fromCell.x, toCell.y, toCell.z))]
                            != FlowFieldConstants.ImpassableCost;
                    if (!colAPassable || !colBPassable)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CanTransitionSurface(
            in NativeArray<byte> costField,
            in NativeArray<byte> surfaceMasks,
            in NativeArray<float3> surfaceNormals,
            in FlowFieldGridBounds bounds,
            int3 fromCell,
            int fromIdx,
            int3 toCell,
            int toIdx,
            float minSurfaceNormalDot
        )
        {
            if (costField[toIdx] == FlowFieldConstants.ImpassableCost)
            {
                return false;
            }

            var delta = toCell - fromCell;
            var manhattan = math.abs(delta.x) + math.abs(delta.y) + math.abs(delta.z);
            if (manhattan == 0 || manhattan == 3)
            {
                return false;
            }

            if (manhattan == 2)
            {
                var a = delta.x != 0 ? new int3(delta.x, 0, 0) : new int3(0, delta.y, 0);
                var b = delta.z != 0 ? new int3(0, 0, delta.z) : new int3(0, delta.y, 0);
                var solidA = (surfaceMasks[bounds.CellToIndex(fromCell + a)] & SurfaceMaskFlags.SolidBit) != 0;
                var solidB = (surfaceMasks[bounds.CellToIndex(fromCell + b)] & SurfaceMaskFlags.SolidBit) != 0;

                if (solidA && solidB)
                {
                    return false;
                }

                var maskFrom = surfaceMasks[fromIdx];
                var toFaceMask = surfaceMasks[toIdx] & SurfaceMaskFlags.FaceMask;
                if (!solidA && !solidB && ((maskFrom & SurfaceMaskFlags.FaceMask) & toFaceMask) == 0)
                {
                    return false;
                }
            }

            return math.dot(surfaceNormals[fromIdx], surfaceNormals[toIdx]) >= minSurfaceNormalDot;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CanTransitionAir(
            in NativeArray<byte> costField,
            in NativeArray<byte> surfaceMasks,
            in FlowFieldGridBounds bounds,
            int3 fromCell,
            int3 toCell
        )
        {
            var toIdx = bounds.CellToIndex(toCell);
            if (costField[toIdx] == FlowFieldConstants.ImpassableCost)
            {
                return false;
            }

            var delta = toCell - fromCell;
            var manhattan = math.abs(delta.x) + math.abs(delta.y) + math.abs(delta.z);
            if (manhattan == 0)
            {
                return false;
            }

            if (manhattan > 1)
            {
                if (delta.x != 0)
                {
                    var fx = bounds.CellToIndex(fromCell + new int3(delta.x, 0, 0));
                    if (
                        costField[fx] == FlowFieldConstants.ImpassableCost
                        || (surfaceMasks[fx] & SurfaceMaskFlags.SolidBit) != 0
                    )
                    {
                        return false;
                    }
                }

                if (delta.y != 0)
                {
                    var fy = bounds.CellToIndex(fromCell + new int3(0, delta.y, 0));
                    if (
                        costField[fy] == FlowFieldConstants.ImpassableCost
                        || (surfaceMasks[fy] & SurfaceMaskFlags.SolidBit) != 0
                    )
                    {
                        return false;
                    }
                }

                if (delta.z != 0)
                {
                    var fz = bounds.CellToIndex(fromCell + new int3(0, 0, delta.z));
                    if (
                        costField[fz] == FlowFieldConstants.ImpassableCost
                        || (surfaceMasks[fz] & SurfaceMaskFlags.SolidBit) != 0
                    )
                    {
                        return false;
                    }
                }

                if (manhattan == 3)
                {
                    var eXY = bounds.CellToIndex(fromCell + new int3(delta.x, delta.y, 0));
                    var eXZ = bounds.CellToIndex(fromCell + new int3(delta.x, 0, delta.z));
                    var eYZ = bounds.CellToIndex(fromCell + new int3(0, delta.y, delta.z));
                    if (
                        costField[eXY] == FlowFieldConstants.ImpassableCost
                        || (surfaceMasks[eXY] & SurfaceMaskFlags.SolidBit) != 0
                        || costField[eXZ] == FlowFieldConstants.ImpassableCost
                        || (surfaceMasks[eXZ] & SurfaceMaskFlags.SolidBit) != 0
                        || costField[eYZ] == FlowFieldConstants.ImpassableCost
                        || (surfaceMasks[eYZ] & SurfaceMaskFlags.SolidBit) != 0
                    )
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    internal static class FlowFieldStepValidation
    {
        /// <summary>
        /// Ground 3D ステップアップ／ドロップ時に床スラブや天井を突き抜ける上下階ワープを防止するため、
        /// 低い側のセル列の上空 (lowY + 1 .. highY) に固体ボクセルが無いことを検証する。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasVerticalClearanceForStep(
            in NativeArray<byte> surfaceMasks,
            in FlowFieldGridBounds bounds,
            int3 fromCell,
            int3 toCell
        )
        {
            int colX;
            int colZ;
            int lowY;
            int highY;
            if (fromCell.y < toCell.y)
            {
                // Stepping up: verify headroom above source cell up to target elevation.
                colX = fromCell.x;
                colZ = fromCell.z;
                lowY = fromCell.y;
                highY = toCell.y;
            }
            else
            {
                // Dropping down: verify vertical air column above landing cell up to source elevation.
                colX = toCell.x;
                colZ = toCell.z;
                lowY = toCell.y;
                highY = fromCell.y;
            }

            for (var y = lowY + 1; y <= highY; y++)
            {
                if (y >= bounds.Dimensions.y)
                {
                    return false;
                }

                var idx = bounds.CellToIndex(new int3(colX, y, colZ));
                if ((surfaceMasks[idx] & SurfaceMaskFlags.SolidBit) != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal struct PreparedObstacle
    {
        public ObstacleShape Shape;
        public float3 Center;
        public float3x3 InvRotation;
        public float3 HalfExtents;
        public float RadiusSq;
        public float HalfSegment;
        public byte AreaId;
        public byte IsBlocking;

        public static bool TryCreate(in ObstacleDescriptor desc, out PreparedObstacle prepared)
        {
            var center = desc.Center.ToFloat3();
            if (!math.all(math.isfinite(center)))
            {
                prepared = default;
                return false;
            }

            var rawQ = new float4(desc.Rotation.X, desc.Rotation.Y, desc.Rotation.Z, desc.Rotation.W);
            var q =
                math.all(math.isfinite(rawQ)) && math.lengthsq(rawQ) > 1e-8f
                    ? math.normalize(new quaternion(rawQ))
                    : quaternion.identity;

            var halfExtents = desc.HalfExtents.ToFloat3();
            if (!math.all(math.isfinite(halfExtents)))
            {
                halfExtents = float3.zero;
            }
            else
            {
                halfExtents = math.max(float3.zero, halfExtents);
            }

            var radius = math.isfinite(desc.Radius) ? math.max(0f, desc.Radius) : 0f;
            var height = math.isfinite(desc.Height) ? math.max(0f, desc.Height) : 0f;

            prepared = new PreparedObstacle
            {
                Shape = desc.Shape,
                Center = center,
                InvRotation = new float3x3(math.conjugate(q)),
                HalfExtents = halfExtents,
                RadiusSq = radius * radius,
                HalfSegment = math.max(0f, height * 0.5f - radius),
                AreaId = desc.AreaId,
                IsBlocking = desc.IsBlocking ? (byte)1 : (byte)0,
            };
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool ContainsPoint(float3 worldPoint)
        {
            var local = math.mul(InvRotation, worldPoint - Center);
            switch (Shape)
            {
                case ObstacleShape.Sphere:
                    return math.lengthsq(local) <= RadiusSq;
                case ObstacleShape.Capsule:
                {
                    var clampedY = math.clamp(local.y, -HalfSegment, HalfSegment);
                    var diff = new float3(local.x, local.y - clampedY, local.z);
                    return math.lengthsq(diff) <= RadiusSq;
                }
                default:
                    return math.abs(local.x) <= HalfExtents.x
                        && math.abs(local.y) <= HalfExtents.y
                        && math.abs(local.z) <= HalfExtents.z;
            }
        }
    }

    internal struct PreparedAreaVolume
    {
        public ObstacleShape Shape;
        public float3 Center;
        public float3x3 InvRotation;
        public float3 HalfExtents;
        public float RadiusSq;
        public float HalfSegment;
        public byte AreaId;
        public int Priority;

        public static bool TryCreate(in AreaVolumeDescriptor desc, out PreparedAreaVolume prepared)
        {
            var center = desc.Center.ToFloat3();
            if (!math.all(math.isfinite(center)))
            {
                prepared = default;
                return false;
            }

            var rawQ = new float4(desc.Rotation.X, desc.Rotation.Y, desc.Rotation.Z, desc.Rotation.W);
            var q =
                math.all(math.isfinite(rawQ)) && math.lengthsq(rawQ) > 1e-8f
                    ? math.normalize(new quaternion(rawQ))
                    : quaternion.identity;

            var halfExtents = desc.HalfExtents.ToFloat3();
            if (!math.all(math.isfinite(halfExtents)))
            {
                halfExtents = float3.zero;
            }
            else
            {
                halfExtents = math.max(float3.zero, halfExtents);
            }

            var radius = math.isfinite(desc.Radius) ? math.max(0f, desc.Radius) : 0f;
            var height = math.isfinite(desc.Height) ? math.max(0f, desc.Height) : 0f;

            prepared = new PreparedAreaVolume
            {
                Shape = desc.Shape,
                Center = center,
                InvRotation = new float3x3(math.conjugate(q)),
                HalfExtents = halfExtents,
                RadiusSq = radius * radius,
                HalfSegment = math.max(0f, height * 0.5f - radius),
                AreaId = desc.AreaId,
                Priority = desc.Priority,
            };
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool ContainsPoint(float3 worldPoint)
        {
            var local = math.mul(InvRotation, worldPoint - Center);
            switch (Shape)
            {
                case ObstacleShape.Sphere:
                    return math.lengthsq(local) <= RadiusSq;
                case ObstacleShape.Capsule:
                {
                    var clampedY = math.clamp(local.y, -HalfSegment, HalfSegment);
                    var diff = new float3(local.x, local.y - clampedY, local.z);
                    return math.lengthsq(diff) <= RadiusSq;
                }
                default:
                    return math.abs(local.x) <= HalfExtents.x
                        && math.abs(local.y) <= HalfExtents.y
                        && math.abs(local.z) <= HalfExtents.z;
            }
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct BuildCostFieldFromVolumeJob : IJobParallelFor
    {
        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        public FlowFieldGridBounds Bounds;
        public int3 VolumeMinVoxel;
        public AgentProfile Profile;

        [WriteOnly]
        public NativeArray<byte> BaseCostField;

        [WriteOnly]
        public NativeArray<float3> SurfaceNormals;

        [WriteOnly]
        public NativeArray<byte> SurfaceMasks;

        public void Execute(int index)
        {
            var local = Bounds.IndexToCell(index);
            var voxel = VolumeMinVoxel + local;

            if (!Volume.IsVoxelInBounds(voxel))
            {
                BaseCostField[index] = FlowFieldConstants.ImpassableCost;
                SurfaceNormals[index] = new float3(0f, 1f, 0f);
                SurfaceMasks[index] = SurfaceMaskFlags.SolidBit;
                return;
            }

            var cell = Volume.GetCell(voxel);
            SurfaceMasks[index] = cell.IsSolid
                ? (byte)(cell.SurfaceMask | SurfaceMaskFlags.SolidBit)
                : (byte)(cell.SurfaceMask & SurfaceMaskFlags.FaceMask);

            if (!TraversalRules.IsPassable(in Volume, voxel, in Profile))
            {
                BaseCostField[index] = FlowFieldConstants.ImpassableCost;
                SurfaceNormals[index] = new float3(0f, 1f, 0f);
                return;
            }

            var normal = TraversalRules.GetSurfaceNormal(in cell, Profile.Mode);
            SurfaceNormals[index] = normal;

            var costF = math.max(1f, Profile.GetAreaCostMultiplier(cell.AreaId));

            if (Profile.Mode == LocomotionMode.Ground)
            {
                // Add slope cost smoothly as normal tilts away from vertical up.
                var ny = math.clamp(normal.y, 0.01f, 1f);
                var slope = math.sqrt(math.max(0f, 1f - ny * ny)) / ny;
                if (slope >= 0.6f)
                {
                    costF += 8f;
                }
                else if (slope >= 0.3f)
                {
                    costF += 3f;
                }
            }
            else if (Profile.Mode == LocomotionMode.Surface)
            {
                if (normal.y < 0.7f)
                {
                    costF *= Profile.WallCostMultiplier;
                }
            }
            else if (Profile.Mode == LocomotionMode.Air)
            {
                var prefVoxels = Profile.PreferredWallClearance * Volume.InvVoxelSize;
                if (prefVoxels > 0f && cell.Clearance < prefVoxels)
                {
                    var deficit = (prefVoxels - cell.Clearance) / math.max(1f, prefVoxels);
                    costF += deficit * 4f;
                }
            }

            var quantized = (int)math.round(costF);
            BaseCostField[index] = (byte)
                math.clamp(quantized, FlowFieldConstants.BaseCost, FlowFieldConstants.MaxTraversableCost);
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct BuildCostFieldFromHeightsJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float> Heights;

        public FlowFieldGridBounds Bounds;
        public float MaxSlopeRatio;

        [WriteOnly]
        public NativeArray<byte> BaseCostField;

        [WriteOnly]
        public NativeArray<float3> SurfaceNormals;

        [WriteOnly]
        public NativeArray<byte> SurfaceMasks;

        public void Execute(int index)
        {
            var cell = Bounds.IndexToCell(index);
            var h = Heights[index];
            if (!math.isfinite(h))
            {
                BaseCostField[index] = FlowFieldConstants.ImpassableCost;
                SurfaceNormals[index] = new float3(0f, 1f, 0f);
                SurfaceMasks[index] = SurfaceMaskFlags.SolidBit;
                return;
            }

            var rawL = cell.x > 0 ? Heights[Bounds.CellToIndex(new int3(cell.x - 1, cell.y, cell.z))] : h;
            var rawR =
                cell.x < Bounds.Dimensions.x - 1
                    ? Heights[Bounds.CellToIndex(new int3(cell.x + 1, cell.y, cell.z))]
                    : h;
            var rawD = cell.z > 0 ? Heights[Bounds.CellToIndex(new int3(cell.x, cell.y, cell.z - 1))] : h;
            var rawU =
                cell.z < Bounds.Dimensions.z - 1
                    ? Heights[Bounds.CellToIndex(new int3(cell.x, cell.y, cell.z + 1))]
                    : h;

            var hL = math.isfinite(rawL) ? rawL : h;
            var hR = math.isfinite(rawR) ? rawR : h;
            var hD = math.isfinite(rawD) ? rawD : h;
            var hU = math.isfinite(rawU) ? rawU : h;

            var maxSlope = 0f;
            maxSlope = math.max(maxSlope, math.abs(hR - h) * Bounds.InvCellSize);
            maxSlope = math.max(maxSlope, math.abs(hL - h) * Bounds.InvCellSize);
            maxSlope = math.max(maxSlope, math.abs(hU - h) * Bounds.InvCellSize);
            maxSlope = math.max(maxSlope, math.abs(hD - h) * Bounds.InvCellSize);

            var dx = (hR - hL) * 0.5f * Bounds.InvCellSize;
            var dz = (hU - hD) * 0.5f * Bounds.InvCellSize;
            SurfaceNormals[index] = math.normalizesafe(new float3(-dx, 1f, -dz), new float3(0f, 1f, 0f));
            SurfaceMasks[index] = VoxelCell.SurfaceNegY;

            var slopeLimit = math.isfinite(MaxSlopeRatio) && MaxSlopeRatio > 1e-4f ? MaxSlopeRatio : 1.0f;
            if (!math.isfinite(maxSlope) || maxSlope >= slopeLimit)
            {
                BaseCostField[index] = FlowFieldConstants.ImpassableCost;
            }
            else if (maxSlope >= slopeLimit * 0.6f)
            {
                BaseCostField[index] = FlowFieldConstants.BaseCost + 8;
            }
            else if (maxSlope >= slopeLimit * 0.3f)
            {
                BaseCostField[index] = FlowFieldConstants.BaseCost + 3;
            }
            else
            {
                BaseCostField[index] = FlowFieldConstants.BaseCost;
            }
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct ApplyDynamicCostModifiersJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<byte> BaseCostField;

        [ReadOnly]
        public NativeArray<PreparedObstacle> Obstacles;

        [ReadOnly]
        public NativeArray<PreparedAreaVolume> AreaVolumes;

        public FlowFieldGridBounds Bounds;
        public AgentProfile Profile;

        [WriteOnly]
        public NativeArray<byte> CostField;

        public void Execute(int index)
        {
            var cost = BaseCostField[index];
            if (cost == FlowFieldConstants.ImpassableCost)
            {
                CostField[index] = FlowFieldConstants.ImpassableCost;
                return;
            }

            var cell = Bounds.IndexToCell(index);
            var worldPos = Bounds.CellToWorldCenter(cell);

            // Dynamic blocking obstacles take highest priority.
            for (var i = 0; i < Obstacles.Length; i++)
            {
                var obs = Obstacles[i];
                if (!obs.ContainsPoint(worldPos))
                {
                    continue;
                }

                if (obs.IsBlocking != 0 || !Profile.AllowsArea(obs.AreaId))
                {
                    CostField[index] = FlowFieldConstants.ImpassableCost;
                    return;
                }

                var mult = Profile.GetAreaCostMultiplier(obs.AreaId);
                if (math.isfinite(mult) && mult > 0f)
                {
                    var scaledF = math.round(cost * mult);
                    if (math.isfinite(scaledF))
                    {
                        var clamped = (int)
                            math.clamp(scaledF, FlowFieldConstants.BaseCost, FlowFieldConstants.MaxTraversableCost);
                        cost = (byte)clamped;
                    }
                }
            }

            // Highest-priority overlapping area volume overrides terrain cost.
            var hasArea = false;
            var bestPriority = int.MinValue;
            byte bestAreaId = 0;

            for (var i = 0; i < AreaVolumes.Length; i++)
            {
                var av = AreaVolumes[i];
                if (av.Priority >= bestPriority && av.ContainsPoint(worldPos))
                {
                    hasArea = true;
                    bestPriority = av.Priority;
                    bestAreaId = av.AreaId;
                }
            }

            if (hasArea)
            {
                if (!Profile.AllowsArea(bestAreaId))
                {
                    CostField[index] = FlowFieldConstants.ImpassableCost;
                    return;
                }

                var mult = Profile.GetAreaCostMultiplier(bestAreaId);
                if (math.isfinite(mult) && mult > 0f)
                {
                    var scaledF = math.round(cost * mult);
                    if (math.isfinite(scaledF))
                    {
                        var clamped = (int)
                            math.clamp(scaledF, FlowFieldConstants.BaseCost, FlowFieldConstants.MaxTraversableCost);
                        cost = (byte)clamped;
                    }
                }
            }

            CostField[index] = cost;
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct DialIntegrationFieldJob : IJob
    {
        [ReadOnly]
        public NativeArray<byte> CostField;

        [ReadOnly]
        public NativeArray<float3> SurfaceNormals;

        [ReadOnly]
        public NativeArray<byte> SurfaceMasks;

        [ReadOnly]
        public NativeArray<int3> Goals;

        public FlowFieldGridBounds Bounds;
        public AgentProfile Profile;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public float MinSurfaceNormalDot;
        public float VerticalCostMultiplier;

        public NativeArray<uint> IntegrationField;
        public NativeArray<int> GoalOwners;

        // Reusable zero-allocation doubly-linked circular bucket queue buffers.
        public NativeArray<int> BucketHeads;
        public NativeArray<int> CellBucket;
        public NativeArray<int> PrevInBucket;
        public NativeArray<int> NextInBucket;

        public void Execute()
        {
            var cellCount = Bounds.CellCount;
            var bucketCount = BucketHeads.Length;

            for (var i = 0; i < cellCount; i++)
            {
                IntegrationField[i] = FlowFieldConstants.UnreachableCost;
                GoalOwners[i] = -1;
                CellBucket[i] = -1;
                PrevInBucket[i] = -1;
                NextInBucket[i] = -1;
            }

            for (var b = 0; b < bucketCount; b++)
            {
                BucketHeads[b] = -1;
            }

            var queuedCount = 0;

            // Multi-source seeding: insert all valid goal cells into bucket 0.
            for (var g = 0; g < Goals.Length; g++)
            {
                if (!TrySnapGoal(Goals[g], out var goalCell))
                {
                    continue;
                }

                var goalIdx = Bounds.CellToIndex(goalCell);
                if (IntegrationField[goalIdx] == 0u)
                {
                    continue;
                }

                IntegrationField[goalIdx] = 0u;
                GoalOwners[goalIdx] = g;
                PushOrUpdateBucket(goalIdx, 0, ref queuedCount);
            }

            if (queuedCount == 0)
            {
                return;
            }

            var currentBucket = 0;
            var bucketMask = bucketCount - 1;
            while (queuedCount > 0)
            {
                while (BucketHeads[currentBucket] == -1)
                {
                    currentBucket = (currentBucket + 1) & bucketMask;
                }

                var currentIdx = PopBucketHead(currentBucket, ref queuedCount);
                var currentCost = IntegrationField[currentIdx];
                var currentOwner = GoalOwners[currentIdx];
                var currentCell = Bounds.IndexToCell(currentIdx);

                switch (Profile.Mode)
                {
                    case LocomotionMode.Ground:
                        ExpandGround(currentCell, currentCost, currentOwner, ref queuedCount);
                        break;
                    case LocomotionMode.Surface:
                        ExpandSurface(currentCell, currentIdx, currentCost, currentOwner, ref queuedCount);
                        break;
                    case LocomotionMode.Air:
                        ExpandAir(currentCell, currentCost, currentOwner, ref queuedCount);
                        break;
                }
            }
        }

        private void ExpandGround(int3 current, uint currentCost, int owner, ref int queuedCount)
        {
            var is2D = Bounds.Dimensions.y == 1;

            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    var nx = current.x + dx;
                    var nz = current.z + dz;
                    if (nx < 0 || nx >= Bounds.Dimensions.x || nz < 0 || nz >= Bounds.Dimensions.z)
                    {
                        continue;
                    }

                    var isDiag = dx != 0 && dz != 0;
                    var baseScale = isDiag
                        ? FlowFieldConstants.Diagonal2DCostScale
                        : FlowFieldConstants.StraightCostScale;

                    if (is2D)
                    {
                        var nextCell = new int3(nx, 0, nz);
                        if (
                            !FlowFieldNeighborRules.CanTransitionGround(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                nextCell,
                                current,
                                MaxStepVoxels,
                                MaxDropVoxels
                            )
                        )
                        {
                            continue;
                        }

                        var nextIdx = Bounds.CellToIndex(nextCell);
                        var cellCost = CostField[nextIdx];
                        if (cellCost != FlowFieldConstants.ImpassableCost)
                        {
                            Relax(nextIdx, currentCost, (uint)(cellCost * baseScale), owner, ref queuedCount);
                        }

                        continue;
                    }

                    var minNy = math.max(0, current.y - MaxStepVoxels);
                    var maxNy = math.min(Bounds.Dimensions.y - 1, current.y + MaxDropVoxels);
                    for (var ny = minNy; ny <= maxNy; ny++)
                    {
                        var dy = ny - current.y;
                        var nextCell = new int3(nx, ny, nz);
                        var nextIdx = Bounds.CellToIndex(nextCell);
                        var cellCost = CostField[nextIdx];
                        if (cellCost == FlowFieldConstants.ImpassableCost)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionGround(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                nextCell,
                                current,
                                MaxStepVoxels,
                                MaxDropVoxels
                            )
                        )
                        {
                            continue;
                        }

                        var scale =
                            dy == 0
                                ? baseScale
                                : baseScale + math.abs(dy) * FlowFieldNeighborRules.GroundElevationCostPenaltyPerVoxel;
                        Relax(nextIdx, currentCost, (uint)(cellCost * scale), owner, ref queuedCount);
                    }
                }
            }
        }

        private void ExpandSurface(int3 current, int currentIdx, uint currentCost, int owner, ref int queuedCount)
        {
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

                        var next = current + new int3(dx, dy, dz);
                        if (!Bounds.IsInBounds(next))
                        {
                            continue;
                        }

                        var nextIdx = Bounds.CellToIndex(next);
                        if (
                            !FlowFieldNeighborRules.CanTransitionSurface(
                                in CostField,
                                in SurfaceMasks,
                                in SurfaceNormals,
                                in Bounds,
                                current,
                                currentIdx,
                                next,
                                nextIdx,
                                MinSurfaceNormalDot
                            )
                        )
                        {
                            continue;
                        }

                        var cellCost = CostField[nextIdx];
                        var scale =
                            manhattan == 2
                                ? FlowFieldConstants.Diagonal2DCostScale
                                : FlowFieldConstants.StraightCostScale;
                        Relax(nextIdx, currentCost, (uint)(cellCost * scale), owner, ref queuedCount);
                    }
                }
            }
        }

        private void ExpandAir(int3 current, uint currentCost, int owner, ref int queuedCount)
        {
            var maxStepCost = (uint)(BucketHeads.Length - 1);

            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var manhattan = math.abs(dx) + math.abs(dy) + math.abs(dz);
                        if (manhattan == 0)
                        {
                            continue;
                        }

                        var next = current + new int3(dx, dy, dz);
                        if (!Bounds.IsInBounds(next))
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionAir(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                current,
                                next
                            )
                        )
                        {
                            continue;
                        }

                        var nextIdx = Bounds.CellToIndex(next);
                        var cellCost = CostField[nextIdx];
                        var scale = manhattan switch
                        {
                            1 => FlowFieldConstants.StraightCostScale,
                            2 => FlowFieldConstants.Diagonal2DCostScale,
                            _ => FlowFieldConstants.Diagonal3DCostScale,
                        };

                        uint stepCost;
                        if (dy != 0)
                        {
                            var scaled = math.round(cellCost * (float)scale * VerticalCostMultiplier);
                            stepCost =
                                math.isfinite(scaled) && scaled > 0f ? (uint)math.min(scaled, (float)maxStepCost) : 1u;
                        }
                        else
                        {
                            stepCost = (uint)(cellCost * scale);
                        }

                        Relax(nextIdx, currentCost, stepCost, owner, ref queuedCount);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Relax(int nextIdx, uint currentCost, uint stepCost, int owner, ref int queuedCount)
        {
            var bucketMask = (uint)(BucketHeads.Length - 1);
            var clampedStep = math.clamp(stepCost, 1u, bucketMask);
            if (clampedStep >= FlowFieldConstants.UnreachableCost - currentCost)
            {
                return;
            }

            var newCost = currentCost + clampedStep;
            if (newCost >= IntegrationField[nextIdx])
            {
                return;
            }

            IntegrationField[nextIdx] = newCost;
            GoalOwners[nextIdx] = owner;
            var bucket = (int)(newCost & bucketMask);
            PushOrUpdateBucket(nextIdx, bucket, ref queuedCount);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void PushOrUpdateBucket(int cellIdx, int newBucket, ref int queuedCount)
        {
            var oldBucket = CellBucket[cellIdx];
            if (oldBucket != -1)
            {
                if (oldBucket == newBucket)
                {
                    return;
                }

                // O(1) unlink from old bucket.
                var prev = PrevInBucket[cellIdx];
                var next = NextInBucket[cellIdx];
                if (prev != -1)
                {
                    NextInBucket[prev] = next;
                }
                else
                {
                    BucketHeads[oldBucket] = next;
                }

                if (next != -1)
                {
                    PrevInBucket[next] = prev;
                }

                queuedCount--;
            }

            // O(1) push to head of newBucket.
            var head = BucketHeads[newBucket];
            PrevInBucket[cellIdx] = -1;
            NextInBucket[cellIdx] = head;
            if (head != -1)
            {
                PrevInBucket[head] = cellIdx;
            }

            BucketHeads[newBucket] = cellIdx;
            CellBucket[cellIdx] = newBucket;
            queuedCount++;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int PopBucketHead(int bucket, ref int queuedCount)
        {
            var head = BucketHeads[bucket];
            var next = NextInBucket[head];
            BucketHeads[bucket] = next;
            if (next != -1)
            {
                PrevInBucket[next] = -1;
            }

            PrevInBucket[head] = -1;
            NextInBucket[head] = -1;
            CellBucket[head] = -1;
            queuedCount--;
            return head;
        }

        private bool TrySnapGoal(int3 rawGoal, out int3 snapped)
        {
            var clamped = math.clamp(rawGoal, int3.zero, Bounds.Dimensions - new int3(1));
            if (CostField[Bounds.CellToIndex(clamped)] != FlowFieldConstants.ImpassableCost)
            {
                snapped = clamped;
                return true;
            }

            var bestDistSq = int.MaxValue;
            snapped = default;
            var found = false;

            for (var r = 1; r <= 3 && !found; r++)
            {
                for (var dz = -r; dz <= r; dz++)
                {
                    for (var dy = -r; dy <= r; dy++)
                    {
                        for (var dx = -r; dx <= r; dx++)
                        {
                            var c = clamped + new int3(dx, dy, dz);
                            if (!Bounds.IsInBounds(c))
                            {
                                continue;
                            }

                            if (CostField[Bounds.CellToIndex(c)] == FlowFieldConstants.ImpassableCost)
                            {
                                continue;
                            }

                            var dSq = dx * dx + dy * dy + dz * dz;
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                snapped = c;
                                found = true;
                            }
                        }
                    }
                }
            }

            return found;
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct BuildFlowVectorsJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<byte> CostField;

        [ReadOnly]
        public NativeArray<uint> IntegrationField;

        [ReadOnly]
        public NativeArray<float3> SurfaceNormals;

        [ReadOnly]
        public NativeArray<byte> SurfaceMasks;

        public FlowFieldGridBounds Bounds;
        public LocomotionMode Mode;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public float MinSurfaceNormalDot;

        [WriteOnly]
        public NativeArray<float3> FlowVectors;

        public void Execute(int index)
        {
            var myCost = IntegrationField[index];
            if (
                CostField[index] == FlowFieldConstants.ImpassableCost
                || myCost == FlowFieldConstants.UnreachableCost
                || myCost == 0u
            )
            {
                FlowVectors[index] = float3.zero;
                return;
            }

            var cell = Bounds.IndexToCell(index);
            var bestCost = myCost;
            var bestDelta = int3.zero;

            switch (Mode)
            {
                case LocomotionMode.Ground:
                    FindBestGroundNeighbor(cell, ref bestCost, ref bestDelta);
                    break;
                case LocomotionMode.Surface:
                    FindBestSurfaceNeighbor(cell, index, ref bestCost, ref bestDelta);
                    break;
                case LocomotionMode.Air:
                    FindBestAirNeighbor(cell, ref bestCost, ref bestDelta);
                    break;
            }

            FlowVectors[index] = math.normalizesafe((float3)bestDelta, float3.zero);
        }

        private void FindBestGroundNeighbor(int3 cell, ref uint bestCost, ref int3 bestDelta)
        {
            var is2D = Bounds.Dimensions.y == 1;

            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    var nx = cell.x + dx;
                    var nz = cell.z + dz;
                    if (nx < 0 || nx >= Bounds.Dimensions.x || nz < 0 || nz >= Bounds.Dimensions.z)
                    {
                        continue;
                    }

                    if (is2D)
                    {
                        var neighbor = new int3(nx, 0, nz);
                        var nIdx = Bounds.CellToIndex(neighbor);
                        var nCost = IntegrationField[nIdx];
                        if (
                            nCost < bestCost
                            && FlowFieldNeighborRules.CanTransitionGround(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                cell,
                                neighbor,
                                MaxStepVoxels,
                                MaxDropVoxels
                            )
                        )
                        {
                            bestCost = nCost;
                            bestDelta = new int3(dx, 0, dz);
                        }

                        continue;
                    }

                    var minY = math.max(0, cell.y - MaxDropVoxels);
                    var maxY = math.min(Bounds.Dimensions.y - 1, cell.y + MaxStepVoxels);
                    for (var ny = minY; ny <= maxY; ny++)
                    {
                        var neighbor = new int3(nx, ny, nz);
                        var nIdx = Bounds.CellToIndex(neighbor);
                        var nCost = IntegrationField[nIdx];
                        if (nCost >= bestCost)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionGround(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                cell,
                                neighbor,
                                MaxStepVoxels,
                                MaxDropVoxels
                            )
                        )
                        {
                            continue;
                        }

                        bestCost = nCost;
                        bestDelta = new int3(dx, ny - cell.y, dz);
                    }
                }
            }
        }

        private void FindBestSurfaceNeighbor(int3 cell, int cellIdx, ref uint bestCost, ref int3 bestDelta)
        {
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

                        var next = cell + new int3(dx, dy, dz);
                        if (!Bounds.IsInBounds(next))
                        {
                            continue;
                        }

                        var nIdx = Bounds.CellToIndex(next);
                        var nCost = IntegrationField[nIdx];
                        if (nCost >= bestCost)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionSurface(
                                in CostField,
                                in SurfaceMasks,
                                in SurfaceNormals,
                                in Bounds,
                                cell,
                                cellIdx,
                                next,
                                nIdx,
                                MinSurfaceNormalDot
                            )
                        )
                        {
                            continue;
                        }

                        bestCost = nCost;
                        bestDelta = new int3(dx, dy, dz);
                    }
                }
            }
        }

        private void FindBestAirNeighbor(int3 cell, ref uint bestCost, ref int3 bestDelta)
        {
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0 && dz == 0)
                        {
                            continue;
                        }

                        var next = cell + new int3(dx, dy, dz);
                        if (!Bounds.IsInBounds(next))
                        {
                            continue;
                        }

                        var nIdx = Bounds.CellToIndex(next);
                        var nCost = IntegrationField[nIdx];
                        if (nCost >= bestCost)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionAir(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                cell,
                                next
                            )
                        )
                        {
                            continue;
                        }

                        bestCost = nCost;
                        bestDelta = new int3(dx, dy, dz);
                    }
                }
            }
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct ResolveNearestReachableGoalsJob : IJob
    {
        private const uint BidirectionalQueueFlag = 0x80000000u;
        private const uint QueueIndexMask = 0x7FFFFFFFu;

        [ReadOnly]
        public NativeArray<byte> CostField;

        [ReadOnly]
        public NativeArray<float3> SurfaceNormals;

        [ReadOnly]
        public NativeArray<byte> SurfaceMasks;

        [ReadOnly]
        public NativeArray<int3> UnreachableStartCells;

        public FlowFieldGridBounds Bounds;
        public LocomotionMode Mode;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public float MinSurfaceNormalDot;
        public float3 RequestedGoal;

        public NativeArray<int> VisitedGeneration;
        public NativeArray<byte> BidirectionalCovered;
        public NativeArray<uint> Queue;

        public NativeList<int3> OutGoalCells;

        public void Execute()
        {
            var cellCount = Bounds.CellCount;
            for (var i = 0; i < cellCount; i++)
            {
                VisitedGeneration[i] = 0;
                BidirectionalCovered[i] = 0;
            }

            var maxBidiDy = math.min(MaxStepVoxels, MaxDropVoxels);
            var is2D = Bounds.Dimensions.y == 1;

            for (var s = 0; s < UnreachableStartCells.Length; s++)
            {
                var startCell = UnreachableStartCells[s];
                if (!Bounds.IsInBounds(startCell))
                {
                    continue;
                }

                var startIdx = Bounds.CellToIndex(startCell);
                if (CostField[startIdx] == FlowFieldConstants.ImpassableCost)
                {
                    continue;
                }

                if (BidirectionalCovered[startIdx] != 0)
                {
                    continue;
                }

                var gen = s + 1;
                var head = 0;
                var tail = 0;

                VisitedGeneration[startIdx] = gen;
                BidirectionalCovered[startIdx] = 1;
                Queue[tail++] = (uint)startIdx | BidirectionalQueueFlag;

                var bestCell = startCell;
                var bestIdx = startIdx;
                var bestDistSq = math.distancesq(Bounds.CellToWorldCenter(startCell), RequestedGoal);

                while (head < tail)
                {
                    var entry = Queue[head++];
                    var currentBidi = (entry & BidirectionalQueueFlag) != 0u;
                    var currentIdx = (int)(entry & QueueIndexMask);
                    var currentCell = Bounds.IndexToCell(currentIdx);

                    var distSq = math.distancesq(Bounds.CellToWorldCenter(currentCell), RequestedGoal);
                    if (distSq < bestDistSq || (distSq == bestDistSq && currentIdx < bestIdx))
                    {
                        bestDistSq = distSq;
                        bestIdx = currentIdx;
                        bestCell = currentCell;
                    }

                    switch (Mode)
                    {
                        case LocomotionMode.Ground:
                            ExpandForwardGround(currentCell, currentBidi, is2D, maxBidiDy, gen, ref tail);
                            break;
                        case LocomotionMode.Surface:
                            ExpandForwardSurface(currentCell, currentIdx, currentBidi, gen, ref tail);
                            break;
                        case LocomotionMode.Air:
                            ExpandForwardAir(currentCell, currentBidi, gen, ref tail);
                            break;
                    }
                }

                AddUniqueGoalCell(bestCell);
            }
        }

        private void ExpandForwardGround(
            int3 currentCell,
            bool currentBidi,
            bool is2D,
            int maxBidiDy,
            int gen,
            ref int tail
        )
        {
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    var nx = currentCell.x + dx;
                    var nz = currentCell.z + dz;
                    if (nx < 0 || nx >= Bounds.Dimensions.x || nz < 0 || nz >= Bounds.Dimensions.z)
                    {
                        continue;
                    }

                    var minY = is2D ? 0 : math.max(0, currentCell.y - MaxDropVoxels);
                    var maxY = is2D ? 0 : math.min(Bounds.Dimensions.y - 1, currentCell.y + MaxStepVoxels);
                    for (var ny = minY; ny <= maxY; ny++)
                    {
                        var nextCell = new int3(nx, ny, nz);
                        var nextIdx = Bounds.CellToIndex(nextCell);
                        if (VisitedGeneration[nextIdx] == gen)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionGround(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                currentCell,
                                nextCell,
                                MaxStepVoxels,
                                MaxDropVoxels
                            )
                        )
                        {
                            continue;
                        }

                        VisitedGeneration[nextIdx] = gen;
                        var nextBidi = currentBidi && math.abs(ny - currentCell.y) <= maxBidiDy;
                        if (nextBidi)
                        {
                            BidirectionalCovered[nextIdx] = 1;
                        }

                        Queue[tail++] = nextBidi ? ((uint)nextIdx | BidirectionalQueueFlag) : (uint)nextIdx;
                    }
                }
            }
        }

        private void ExpandForwardSurface(int3 currentCell, int currentIdx, bool currentBidi, int gen, ref int tail)
        {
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

                        var nextCell = currentCell + new int3(dx, dy, dz);
                        if (!Bounds.IsInBounds(nextCell))
                        {
                            continue;
                        }

                        var nextIdx = Bounds.CellToIndex(nextCell);
                        if (VisitedGeneration[nextIdx] == gen)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionSurface(
                                in CostField,
                                in SurfaceMasks,
                                in SurfaceNormals,
                                in Bounds,
                                currentCell,
                                currentIdx,
                                nextCell,
                                nextIdx,
                                MinSurfaceNormalDot
                            )
                        )
                        {
                            continue;
                        }

                        VisitedGeneration[nextIdx] = gen;
                        if (currentBidi)
                        {
                            BidirectionalCovered[nextIdx] = 1;
                        }

                        Queue[tail++] = currentBidi ? ((uint)nextIdx | BidirectionalQueueFlag) : (uint)nextIdx;
                    }
                }
            }
        }

        private void ExpandForwardAir(int3 currentCell, bool currentBidi, int gen, ref int tail)
        {
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0 && dz == 0)
                        {
                            continue;
                        }

                        var nextCell = currentCell + new int3(dx, dy, dz);
                        if (!Bounds.IsInBounds(nextCell))
                        {
                            continue;
                        }

                        var nextIdx = Bounds.CellToIndex(nextCell);
                        if (VisitedGeneration[nextIdx] == gen)
                        {
                            continue;
                        }

                        if (
                            !FlowFieldNeighborRules.CanTransitionAir(
                                in CostField,
                                in SurfaceMasks,
                                in Bounds,
                                currentCell,
                                nextCell
                            )
                        )
                        {
                            continue;
                        }

                        VisitedGeneration[nextIdx] = gen;
                        if (currentBidi)
                        {
                            BidirectionalCovered[nextIdx] = 1;
                        }

                        Queue[tail++] = currentBidi ? ((uint)nextIdx | BidirectionalQueueFlag) : (uint)nextIdx;
                    }
                }
            }
        }

        private void AddUniqueGoalCell(int3 cell)
        {
            for (var i = 0; i < OutGoalCells.Length; i++)
            {
                if (OutGoalCells[i].Equals(cell))
                {
                    return;
                }
            }

            OutGoalCells.Add(cell);
        }
    }
}
