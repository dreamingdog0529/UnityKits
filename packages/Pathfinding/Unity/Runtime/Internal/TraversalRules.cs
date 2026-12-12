using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal static class TraversalRules
    {
        private const float AirWallClearancePenaltyScale = 0.5f;
        private const float SurfaceWallNormalYThreshold = 0.7f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ComputeRequiredClearance(in AgentProfile profile, float voxelSize)
        {
            if (profile.Radius <= 0f)
            {
                return 1;
            }

            var voxels = (int)math.ceil(profile.Radius / voxelSize + 0.5f - 1e-4f);
            return (byte)math.clamp(voxels, 1, VoxelCell.MaxClearance);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ComputeRequiredHeightVoxels(in AgentProfile profile, float voxelSize) =>
            math.max(1, (int)math.ceil(profile.Height / voxelSize - 1e-4f));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ComputeMaxStepVoxels(in AgentProfile profile, float voxelSize) =>
            math.max(0, (int)math.floor(profile.MaxStepHeight / voxelSize + 1e-4f));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ComputeMaxDropVoxels(in AgentProfile profile, float voxelSize) =>
            math.max(0, (int)math.floor(profile.MaxDropHeight / voxelSize + 1e-4f));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 GetSurfaceNormal(in VoxelCell cell, LocomotionMode mode)
        {
            if (mode == LocomotionMode.Air)
            {
                return float3.zero;
            }

            if (cell.SurfaceMask == 0)
            {
                return new float3(0f, 1f, 0f);
            }

            if (cell.QuantizedNormal != 0)
            {
                return VoxelMathUnity.DecodeNormal(cell.QuantizedNormal);
            }

            return ComputeNormalFromMask(cell.SurfaceMask);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 ComputeNormalFromMask(byte surfaceMask)
        {
            var sum = float3.zero;
            if ((surfaceMask & VoxelCell.SurfacePosX) != 0)
            {
                sum.x -= 1f;
            }

            if ((surfaceMask & VoxelCell.SurfaceNegX) != 0)
            {
                sum.x += 1f;
            }

            if ((surfaceMask & VoxelCell.SurfacePosY) != 0)
            {
                sum.y -= 1f;
            }

            if ((surfaceMask & VoxelCell.SurfaceNegY) != 0)
            {
                sum.y += 1f;
            }

            if ((surfaceMask & VoxelCell.SurfacePosZ) != 0)
            {
                sum.z -= 1f;
            }

            if ((surfaceMask & VoxelCell.SurfaceNegZ) != 0)
            {
                sum.z += 1f;
            }

            return math.normalizesafe(sum, new float3(0f, 1f, 0f));
        }

        public static bool IsPassable(in VoxelVolumeReadOnly volume, int3 coord, in AgentProfile profile)
        {
            if (!volume.IsVoxelInBounds(coord))
            {
                return false;
            }

            var cell = volume.GetCell(coord);
            if (!cell.IsEmpty || !profile.AllowsArea(cell.AreaId))
            {
                return false;
            }

            return profile.Mode switch
            {
                LocomotionMode.Air => IsAirPassable(in cell, in profile, volume.VoxelSize),
                LocomotionMode.Surface => IsSurfacePassable(in cell),
                LocomotionMode.Ground => IsGroundPassable(in volume, coord, in cell, in profile),
                _ => false,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsAirPassable(in VoxelCell cell, in AgentProfile profile, float voxelSize)
        {
            var reqClearance = ComputeRequiredClearance(in profile, voxelSize);
            return cell.IsEmpty && cell.Clearance >= reqClearance && profile.AllowsArea(cell.AreaId);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSurfacePassable(in VoxelCell cell) => cell.IsEmpty && cell.SurfaceMask != 0;

        public static bool IsGroundPassable(
            in VoxelVolumeReadOnly volume,
            int3 coord,
            in VoxelCell cell,
            in AgentProfile profile
        )
        {
            if (!cell.IsEmpty || (cell.SurfaceMask & VoxelCell.SurfaceNegY) == 0)
            {
                return false;
            }

            // Enforce slope angle limit on QuantizedNormal whenever a floor face is adjacent.
            // If adjacent to walls/ceiling and QuantizedNormal is purely the voxel mask synthesis,
            // skip rejecting flat floor voxels whose synthesized normal tilts toward the wall.
            if ((cell.SurfaceMask & VoxelCell.SurfaceNegY) != 0 && cell.QuantizedNormal != 0)
            {
                var isMaskSynthesizedWithWall =
                    cell.SurfaceMask != VoxelCell.SurfaceNegY
                    && cell.QuantizedNormal == VoxelMathUnity.EncodeNormal(ComputeNormalFromMask(cell.SurfaceMask));
                if (!isMaskSynthesizedWithWall)
                {
                    var n = VoxelMathUnity.DecodeNormal(cell.QuantizedNormal);
                    var cosLimit = math.cos(math.radians(profile.MaxSlopeAngleDegrees));
                    if (n.y < cosLimit - 1e-3f)
                    {
                        return false;
                    }
                }
            }

            // Headroom check
            var reqHeight = ComputeRequiredHeightVoxels(in profile, volume.VoxelSize);
            for (var h = 1; h < reqHeight; h++)
            {
                var above = volume.GetCell(coord + new int3(0, h, 0));
                if (!above.IsEmpty)
                {
                    return false;
                }
            }

            // Horizontal clearance check across full agent height when radius exceeds single voxel
            var reqClearance = ComputeRequiredClearance(in profile, volume.VoxelSize);
            if (reqClearance > 1)
            {
                var r = reqClearance - 1;
                for (var h = 0; h < reqHeight; h++)
                {
                    for (var dz = -r; dz <= r; dz++)
                    {
                        for (var dx = -r; dx <= r; dx++)
                        {
                            if (dx == 0 && dz == 0)
                            {
                                continue;
                            }

                            if (!volume.GetCell(coord + new int3(dx, h, dz)).IsEmpty)
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            return true;
        }

        public static bool CanStepAir(
            in VoxelVolumeReadOnly volume,
            int3 from,
            int3 delta,
            in AgentProfile profile,
            out float stepCost
        )
        {
            stepCost = 0f;
            var to = from + delta;
            if (!volume.IsVoxelInBounds(to))
            {
                return false;
            }

            var toCell = volume.GetCell(to);
            if (!IsAirPassable(in toCell, in profile, volume.VoxelSize))
            {
                return false;
            }

            // Prevent diagonal corner cutting through solid blocks
            var manhattan = math.abs(delta.x) + math.abs(delta.y) + math.abs(delta.z);
            if (manhattan > 1)
            {
                if (delta.x != 0 && volume.GetCell(from + new int3(delta.x, 0, 0)).IsSolid)
                {
                    return false;
                }

                if (delta.y != 0 && volume.GetCell(from + new int3(0, delta.y, 0)).IsSolid)
                {
                    return false;
                }

                if (delta.z != 0 && volume.GetCell(from + new int3(0, 0, delta.z)).IsSolid)
                {
                    return false;
                }

                if (manhattan == 3)
                {
                    if (
                        volume.GetCell(from + new int3(delta.x, delta.y, 0)).IsSolid
                        || volume.GetCell(from + new int3(delta.x, 0, delta.z)).IsSolid
                        || volume.GetCell(from + new int3(0, delta.y, delta.z)).IsSolid
                    )
                    {
                        return false;
                    }
                }
            }

            var dist = math.length((float3)delta) * volume.VoxelSize;
            var cost = dist * profile.GetAreaCostMultiplier(toCell.AreaId);
            if (delta.y != 0)
            {
                cost *= profile.VerticalCostMultiplier;
            }

            var prefVoxels = profile.PreferredWallClearance * volume.InvVoxelSize;
            if (prefVoxels > 0f && toCell.Clearance < prefVoxels)
            {
                var deficit = (prefVoxels - toCell.Clearance) / math.max(1f, prefVoxels);
                cost *= 1f + deficit * AirWallClearancePenaltyScale;
            }

            stepCost = cost;
            return true;
        }

        public static bool CanStepSurface(
            in VoxelVolumeReadOnly volume,
            int3 from,
            in VoxelCell fromCell,
            int3 delta,
            in AgentProfile profile,
            out float stepCost
        )
        {
            stepCost = 0f;
            var to = from + delta;
            if (!volume.IsVoxelInBounds(to))
            {
                return false;
            }

            var toCell = volume.GetCell(to);
            if (!IsSurfacePassable(in toCell) || !profile.AllowsArea(toCell.AreaId))
            {
                return false;
            }

            var manhattan = math.abs(delta.x) + math.abs(delta.y) + math.abs(delta.z);
            if (manhattan == 3)
            {
                // Avoid 3-axis diagonal jumps that skip around corners without contact
                return false;
            }

            if (manhattan == 2)
            {
                // For 2-axis diagonal on a surface: either moving diagonally on a flat plane
                // OR wrapping around an outer 90-degree edge (one axis neighbor is solid, the other is empty).
                var a = delta.x != 0 ? new int3(delta.x, 0, 0) : new int3(0, delta.y, 0);
                var b = delta.z != 0 ? new int3(0, 0, delta.z) : new int3(0, delta.y, 0);
                var cellA = volume.GetCell(from + a);
                var cellB = volume.GetCell(from + b);
                if (cellA.IsSolid && cellB.IsSolid)
                {
                    return false;
                }

                // If both intermediate cells are empty, ensure they share a surface or both are surface-adjacent
                // so the spider doesn't leap across open air between disconnected walls.
                if (cellA.IsEmpty && cellB.IsEmpty && (fromCell.SurfaceMask & toCell.SurfaceMask) == 0)
                {
                    return false;
                }
            }

            var nFrom = GetSurfaceNormal(in fromCell, LocomotionMode.Surface);
            var nTo = GetSurfaceNormal(in toCell, LocomotionMode.Surface);
            var minDot = math.cos(math.radians(profile.MaxSurfaceAngleDeltaDegrees));
            if (math.dot(nFrom, nTo) < minDot - 1e-3f)
            {
                return false;
            }

            var dist = math.length((float3)delta) * volume.VoxelSize;
            var cost = dist * profile.GetAreaCostMultiplier(toCell.AreaId);
            if (nTo.y < SurfaceWallNormalYThreshold)
            {
                cost *= profile.WallCostMultiplier;
            }

            stepCost = cost;
            return true;
        }

        public static bool TryFindGroundNeighbor(
            in VoxelVolumeReadOnly volume,
            int3 from,
            int dx,
            int dz,
            in AgentProfile profile,
            out int3 targetCoord,
            out float stepCost
        )
        {
            targetCoord = default;
            stepCost = 0f;

            var maxStep = ComputeMaxStepVoxels(in profile, volume.VoxelSize);
            var maxDrop = ComputeMaxDropVoxels(in profile, volume.VoxelSize);
            var reqHeight = ComputeRequiredHeightVoxels(in profile, volume.VoxelSize);

            // Prevent diagonal corner cutting at current height
            if (dx != 0 && dz != 0)
            {
                if (
                    volume.GetCell(from + new int3(dx, 0, 0)).IsSolid
                    || volume.GetCell(from + new int3(0, 0, dz)).IsSolid
                )
                {
                    return false;
                }
            }

            // Check same level first, then step up (+1..maxStep), then drop (-1..-maxDrop)
            if (TryGroundAtY(in volume, from, dx, 0, dz, in profile, reqHeight, out targetCoord, out stepCost))
            {
                return true;
            }

            for (var dy = 1; dy <= maxStep; dy++)
            {
                // Need headroom above 'from' to step up
                if (!volume.GetCell(from + new int3(0, reqHeight - 1 + dy, 0)).IsEmpty)
                {
                    break;
                }

                if (TryGroundAtY(in volume, from, dx, dy, dz, in profile, reqHeight, out targetCoord, out stepCost))
                {
                    return true;
                }
            }

            for (var dy = -1; dy >= -maxDrop; dy--)
            {
                // Ensure the air column at (from.x + dx, from.y..from.y+dy, from.z + dz) is clear to drop through
                var dropColumn = from + new int3(dx, dy + 1, dz);
                if (!volume.GetCell(dropColumn).IsEmpty)
                {
                    break;
                }

                if (TryGroundAtY(in volume, from, dx, dy, dz, in profile, reqHeight, out targetCoord, out stepCost))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryGroundAtY(
            in VoxelVolumeReadOnly volume,
            int3 from,
            int dx,
            int dy,
            int dz,
            in AgentProfile profile,
            int reqHeight,
            out int3 targetCoord,
            out float stepCost
        )
        {
            targetCoord = from + new int3(dx, dy, dz);
            stepCost = 0f;
            if (!volume.IsVoxelInBounds(targetCoord))
            {
                return false;
            }

            var toCell = volume.GetCell(targetCoord);
            if (!profile.AllowsArea(toCell.AreaId) || !IsGroundPassable(in volume, targetCoord, in toCell, in profile))
            {
                return false;
            }

            // When stepping down, ensure headroom at the drop column up to from.y + reqHeight - 1 is clear
            if (dy < 0)
            {
                var maxY = from.y + reqHeight - 1;
                for (var y = targetCoord.y + reqHeight; y <= maxY; y++)
                {
                    if (!volume.GetCell(new int3(targetCoord.x, y, targetCoord.z)).IsEmpty)
                    {
                        return false;
                    }
                }
            }

            var dist = math.length(new float3(dx, dy, dz)) * volume.VoxelSize;
            stepCost = dist * profile.GetAreaCostMultiplier(toCell.AreaId);
            return true;
        }

        public static bool TrySnapToNearestPassable(
            in VoxelVolumeReadOnly volume,
            int3 startVoxel,
            in AgentProfile profile,
            int maxSearchRadius,
            out int3 snapped
        )
        {
            if (IsPassable(in volume, startVoxel, in profile))
            {
                snapped = startVoxel;
                return true;
            }

            var bestDistSq = int.MaxValue;
            snapped = default;
            var found = false;

            for (var r = 1; r <= maxSearchRadius && !found; r++)
            {
                for (var dz = -r; dz <= r; dz++)
                {
                    for (var dy = -r; dy <= r; dy++)
                    {
                        for (var dx = -r; dx <= r; dx++)
                        {
                            if (math.abs(dx) != r && math.abs(dy) != r && math.abs(dz) != r)
                            {
                                continue;
                            }

                            var c = startVoxel + new int3(dx, dy, dz);
                            if (!IsPassable(in volume, c, in profile))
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
}
