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

                    // Diagonal corner-cutting prevention at current elevation.
                    var isDiag = dx != 0 && dz != 0;
                    if (isDiag)
                    {
                        var cA = CostField[Bounds.CellToIndex(new int3(nx, current.y, current.z))];
                        var cB = CostField[Bounds.CellToIndex(new int3(current.x, current.y, nz))];
                        if (cA == FlowFieldConstants.ImpassableCost || cB == FlowFieldConstants.ImpassableCost)
                        {
                            continue;
                        }
                    }

                    var baseScale = isDiag
                        ? FlowFieldConstants.Diagonal2DCostScale
                        : FlowFieldConstants.StraightCostScale;

                    if (is2D)
                    {
                        var nextIdx = Bounds.CellToIndex(new int3(nx, 0, nz));
                        var cellCost = CostField[nextIdx];
                        if (cellCost != FlowFieldConstants.ImpassableCost)
                        {
                            Relax(nextIdx, currentCost, (uint)(cellCost * baseScale), owner, ref queuedCount);
                        }

                        continue;
                    }

                    // Backward expansion from current (closer to goal) to next (farther from goal):
                    // next.y == current.y: flat
                    // next.y < current.y (dy < 0): agent steps UP from next -> current (limit: MaxStepVoxels)
                    // next.y > current.y (dy > 0): agent drops DOWN from next -> current (limit: MaxDropVoxels)
                    var minDy = -MaxStepVoxels;
                    var maxDy = MaxDropVoxels;
                    for (var dy = minDy; dy <= maxDy; dy++)
                    {
                        var ny = current.y + dy;
                        if (ny < 0 || ny >= Bounds.Dimensions.y)
                        {
                            continue;
                        }

                        var nextCell = new int3(nx, ny, nz);
                        var nextIdx = Bounds.CellToIndex(nextCell);
                        var cellCost = CostField[nextIdx];
                        if (cellCost == FlowFieldConstants.ImpassableCost)
                        {
                            continue;
                        }

                        if (
                            dy != 0
                            && !FlowFieldStepValidation.HasVerticalClearanceForStep(
                                in SurfaceMasks,
                                in Bounds,
                                nextCell,
                                current
                            )
                        )
                        {
                            continue;
                        }

                        var scale = dy == 0 ? baseScale : baseScale + math.abs(dy) * 4;
                        Relax(nextIdx, currentCost, (uint)(cellCost * scale), owner, ref queuedCount);
                    }
                }
            }
        }

        private void ExpandSurface(int3 current, int currentIdx, uint currentCost, int owner, ref int queuedCount)
        {
            var nFrom = SurfaceNormals[currentIdx];
            var maskFrom = SurfaceMasks[currentIdx];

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
                        var cellCost = CostField[nextIdx];
                        if (cellCost == FlowFieldConstants.ImpassableCost)
                        {
                            continue;
                        }

                        if (manhattan == 2)
                        {
                            var a = dx != 0 ? new int3(dx, 0, 0) : new int3(0, dy, 0);
                            var b = dz != 0 ? new int3(0, 0, dz) : new int3(0, dy, 0);
                            var solidA =
                                (SurfaceMasks[Bounds.CellToIndex(current + a)] & SurfaceMaskFlags.SolidBit) != 0;
                            var solidB =
                                (SurfaceMasks[Bounds.CellToIndex(current + b)] & SurfaceMaskFlags.SolidBit) != 0;

                            if (solidA && solidB)
                            {
                                continue;
                            }

                            var toFaceMask = SurfaceMasks[nextIdx] & SurfaceMaskFlags.FaceMask;
                            if (!solidA && !solidB && ((maskFrom & SurfaceMaskFlags.FaceMask) & toFaceMask) == 0)
                            {
                                continue;
                            }
                        }

                        var nTo = SurfaceNormals[nextIdx];
                        if (math.dot(nFrom, nTo) < MinSurfaceNormalDot)
                        {
                            continue;
                        }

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

                        var nextIdx = Bounds.CellToIndex(next);
                        var cellCost = CostField[nextIdx];
                        if (cellCost == FlowFieldConstants.ImpassableCost)
                        {
                            continue;
                        }

                        if (manhattan > 1)
                        {
                            if (dx != 0)
                            {
                                var fx = Bounds.CellToIndex(current + new int3(dx, 0, 0));
                                if (
                                    CostField[fx] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[fx] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }

                            if (dy != 0)
                            {
                                var fy = Bounds.CellToIndex(current + new int3(0, dy, 0));
                                if (
                                    CostField[fy] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[fy] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }

                            if (dz != 0)
                            {
                                var fz = Bounds.CellToIndex(current + new int3(0, 0, dz));
                                if (
                                    CostField[fz] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[fz] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }

                            if (manhattan == 3)
                            {
                                var eXY = Bounds.CellToIndex(current + new int3(dx, dy, 0));
                                var eXZ = Bounds.CellToIndex(current + new int3(dx, 0, dz));
                                var eYZ = Bounds.CellToIndex(current + new int3(0, dy, dz));
                                if (
                                    CostField[eXY] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[eXY] & SurfaceMaskFlags.SolidBit) != 0
                                    || CostField[eXZ] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[eXZ] & SurfaceMaskFlags.SolidBit) != 0
                                    || CostField[eYZ] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[eYZ] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }
                        }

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

                    if (dx != 0 && dz != 0)
                    {
                        var cA = CostField[Bounds.CellToIndex(new int3(nx, cell.y, cell.z))];
                        var cB = CostField[Bounds.CellToIndex(new int3(cell.x, cell.y, nz))];
                        if (cA == FlowFieldConstants.ImpassableCost || cB == FlowFieldConstants.ImpassableCost)
                        {
                            continue;
                        }
                    }

                    if (is2D)
                    {
                        var nIdx = Bounds.CellToIndex(new int3(nx, 0, nz));
                        var nCost = IntegrationField[nIdx];
                        if (nCost < bestCost)
                        {
                            bestCost = nCost;
                            bestDelta = new int3(dx, 0, dz);
                        }

                        continue;
                    }

                    // Forward move from cell -> neighbor:
                    // dy > 0: step UP (limit MaxStepVoxels)
                    // dy < 0: drop DOWN (limit MaxDropVoxels)
                    for (var dy = -MaxDropVoxels; dy <= MaxStepVoxels; dy++)
                    {
                        var ny = cell.y + dy;
                        if (ny < 0 || ny >= Bounds.Dimensions.y)
                        {
                            continue;
                        }

                        var neighbor = new int3(nx, ny, nz);
                        var nIdx = Bounds.CellToIndex(neighbor);
                        var nCost = IntegrationField[nIdx];
                        if (nCost >= bestCost)
                        {
                            continue;
                        }

                        if (
                            dy != 0
                            && !FlowFieldStepValidation.HasVerticalClearanceForStep(
                                in SurfaceMasks,
                                in Bounds,
                                cell,
                                neighbor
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

        private void FindBestSurfaceNeighbor(int3 cell, int cellIdx, ref uint bestCost, ref int3 bestDelta)
        {
            var nFrom = SurfaceNormals[cellIdx];
            var maskFrom = SurfaceMasks[cellIdx];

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

                        if (manhattan == 2)
                        {
                            var a = dx != 0 ? new int3(dx, 0, 0) : new int3(0, dy, 0);
                            var b = dz != 0 ? new int3(0, 0, dz) : new int3(0, dy, 0);
                            var solidA = (SurfaceMasks[Bounds.CellToIndex(cell + a)] & SurfaceMaskFlags.SolidBit) != 0;
                            var solidB = (SurfaceMasks[Bounds.CellToIndex(cell + b)] & SurfaceMaskFlags.SolidBit) != 0;

                            if (solidA && solidB)
                            {
                                continue;
                            }

                            var toFaceMask = SurfaceMasks[nIdx] & SurfaceMaskFlags.FaceMask;
                            if (!solidA && !solidB && ((maskFrom & SurfaceMaskFlags.FaceMask) & toFaceMask) == 0)
                            {
                                continue;
                            }
                        }

                        if (math.dot(nFrom, SurfaceNormals[nIdx]) < MinSurfaceNormalDot)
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
                        var manhattan = math.abs(dx) + math.abs(dy) + math.abs(dz);
                        if (manhattan == 0)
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

                        if (manhattan > 1)
                        {
                            if (dx != 0)
                            {
                                var fx = Bounds.CellToIndex(cell + new int3(dx, 0, 0));
                                if (
                                    CostField[fx] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[fx] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }

                            if (dy != 0)
                            {
                                var fy = Bounds.CellToIndex(cell + new int3(0, dy, 0));
                                if (
                                    CostField[fy] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[fy] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }

                            if (dz != 0)
                            {
                                var fz = Bounds.CellToIndex(cell + new int3(0, 0, dz));
                                if (
                                    CostField[fz] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[fz] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }

                            if (manhattan == 3)
                            {
                                var eXY = Bounds.CellToIndex(cell + new int3(dx, dy, 0));
                                var eXZ = Bounds.CellToIndex(cell + new int3(dx, 0, dz));
                                var eYZ = Bounds.CellToIndex(cell + new int3(0, dy, dz));
                                if (
                                    CostField[eXY] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[eXY] & SurfaceMaskFlags.SolidBit) != 0
                                    || CostField[eXZ] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[eXZ] & SurfaceMaskFlags.SolidBit) != 0
                                    || CostField[eYZ] == FlowFieldConstants.ImpassableCost
                                    || (SurfaceMasks[eYZ] & SurfaceMaskFlags.SolidBit) != 0
                                )
                                {
                                    continue;
                                }
                            }
                        }

                        bestCost = nCost;
                        bestDelta = new int3(dx, dy, dz);
                    }
                }
            }
        }
    }
}
