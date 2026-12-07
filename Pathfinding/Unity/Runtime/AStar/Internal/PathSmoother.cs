using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal static class PathSmoother
    {
        public static void Smooth(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> rawVoxels,
            in AgentProfile profile,
            ref NativeList<PathWaypoint> output
        )
        {
            output.Clear();
            if (rawVoxels.Length == 0)
            {
                return;
            }

            if (rawVoxels.Length == 1 || profile.Smoothing == PathSmoothingMode.None)
            {
                AppendRawWaypoints(in volume, in rawVoxels, profile.Mode, ref output);
                return;
            }

            switch (profile.Mode)
            {
                case LocomotionMode.Air:
                    SmoothAir(in volume, in rawVoxels, in profile, ref output);
                    break;
                case LocomotionMode.Ground:
                    SmoothGround(in volume, in rawVoxels, in profile, ref output);
                    break;
                case LocomotionMode.Surface:
                    SmoothSurface(in volume, in rawVoxels, in profile, ref output);
                    break;
                default:
                    AppendRawWaypoints(in volume, in rawVoxels, profile.Mode, ref output);
                    break;
            }
        }

        private static void AppendRawWaypoints(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> rawVoxels,
            LocomotionMode mode,
            ref NativeList<PathWaypoint> output
        )
        {
            for (var i = 0; i < rawVoxels.Length; i++)
            {
                var v = rawVoxels[i];
                var cell = volume.GetCell(v);
                output.Add(
                    new PathWaypoint(
                        volume.VoxelCenterToWorld(v).ToNavVec3(),
                        TraversalRules.GetSurfaceNormal(in cell, mode).ToNavVec3(),
                        cell.AreaId
                    )
                );
            }
        }

        private static float ComputeSegmentMaxAreaCost(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> rawVoxels,
            int fromIndex,
            int toIndex,
            in AgentProfile profile
        )
        {
            var maxCost = 0f;
            for (var i = fromIndex; i <= toIndex; i++)
            {
                var c = volume.GetCell(rawVoxels[i]);
                var m = profile.GetAreaCostMultiplier(c.AreaId);
                if (m > maxCost)
                {
                    maxCost = m;
                }
            }

            return maxCost;
        }

        private static void SmoothAir(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> rawVoxels,
            in AgentProfile profile,
            ref NativeList<PathWaypoint> output
        )
        {
            var simplified = new NativeList<int3>(rawVoxels.Length, Allocator.Temp);
            try
            {
                var anchor = 0;
                simplified.Add(rawVoxels[0]);

                while (anchor < rawVoxels.Length - 1)
                {
                    var furthest = anchor + 1;
                    for (var test = rawVoxels.Length - 1; test > anchor + 1; test--)
                    {
                        var maxSegCost = ComputeSegmentMaxAreaCost(in volume, in rawVoxels, anchor, test, in profile);
                        if (HasLineOfSightAir(in volume, rawVoxels[anchor], rawVoxels[test], in profile, maxSegCost))
                        {
                            furthest = test;
                            break;
                        }
                    }

                    simplified.Add(rawVoxels[furthest]);
                    anchor = furthest;
                }

                if (
                    profile.Smoothing == PathSmoothingMode.StringPullAndCurve
                    && simplified.Length >= 3
                    && profile.TurnRadius > 0f
                )
                {
                    AppendCurvedAirWaypoints(in volume, in simplified, in profile, ref output);
                }
                else
                {
                    AppendRawWaypoints(in volume, in simplified, LocomotionMode.Air, ref output);
                }
            }
            finally
            {
                simplified.Dispose();
            }
        }

        private static void AppendCurvedAirWaypoints(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> controlVoxels,
            in AgentProfile profile,
            ref NativeList<PathWaypoint> output
        )
        {
            var firstCell = volume.GetCell(controlVoxels[0]);
            output.Add(
                new PathWaypoint(
                    volume.VoxelCenterToWorld(controlVoxels[0]).ToNavVec3(),
                    NavVec3.Zero,
                    firstCell.AreaId
                )
            );

            for (var i = 1; i < controlVoxels.Length - 1; i++)
            {
                var pPrev = volume.VoxelCenterToWorld(controlVoxels[i - 1]);
                var pCurr = volume.VoxelCenterToWorld(controlVoxels[i]);
                var pNext = volume.VoxelCenterToWorld(controlVoxels[i + 1]);

                var vIn = pCurr - pPrev;
                var vOut = pNext - pCurr;
                var lenIn = math.length(vIn);
                var lenOut = math.length(vOut);

                if (lenIn < 1e-4f || lenOut < 1e-4f)
                {
                    var cell = volume.GetCell(controlVoxels[i]);
                    output.Add(new PathWaypoint(pCurr.ToNavVec3(), NavVec3.Zero, cell.AreaId));
                    continue;
                }

                var maxCornerCost = math.max(
                    profile.GetAreaCostMultiplier(volume.GetCell(controlVoxels[i - 1]).AreaId),
                    math.max(
                        profile.GetAreaCostMultiplier(volume.GetCell(controlVoxels[i]).AreaId),
                        profile.GetAreaCostMultiplier(volume.GetCell(controlVoxels[i + 1]).AreaId)
                    )
                );

                var trim = math.min(profile.TurnRadius, math.min(lenIn, lenOut) * 0.4f);
                var a = pCurr - (vIn / lenIn) * trim;
                var b = pCurr + (vOut / lenOut) * trim;

                const int subSamples = 3;
                var allClear = true;
                for (var s = 0; s <= subSamples; s++)
                {
                    var t = s / (float)subSamples;
                    var omt = 1f - t;
                    var pt = omt * omt * a + 2f * omt * t * pCurr + t * t * b;
                    var vCoord = volume.WorldToVoxel(pt);
                    var c = volume.GetCell(vCoord);
                    if (
                        !TraversalRules.IsAirPassable(in c, in profile, volume.VoxelSize)
                        || profile.GetAreaCostMultiplier(c.AreaId) > maxCornerCost + 1e-4f
                    )
                    {
                        allClear = false;
                        break;
                    }
                }

                if (allClear)
                {
                    for (var s = 0; s <= subSamples; s++)
                    {
                        var t = s / (float)subSamples;
                        var omt = 1f - t;
                        var pt = omt * omt * a + 2f * omt * t * pCurr + t * t * b;
                        var c = volume.GetCell(volume.WorldToVoxel(pt));
                        output.Add(new PathWaypoint(pt.ToNavVec3(), NavVec3.Zero, c.AreaId));
                    }
                }
                else
                {
                    var cell = volume.GetCell(controlVoxels[i]);
                    output.Add(new PathWaypoint(pCurr.ToNavVec3(), NavVec3.Zero, cell.AreaId));
                }
            }

            var lastVoxel = controlVoxels[controlVoxels.Length - 1];
            var lastCell = volume.GetCell(lastVoxel);
            output.Add(
                new PathWaypoint(volume.VoxelCenterToWorld(lastVoxel).ToNavVec3(), NavVec3.Zero, lastCell.AreaId)
            );
        }

        private static void SmoothGround(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> rawVoxels,
            in AgentProfile profile,
            ref NativeList<PathWaypoint> output
        )
        {
            var anchor = 0;
            AddWaypoint(in volume, rawVoxels[0], LocomotionMode.Ground, ref output);

            while (anchor < rawVoxels.Length - 1)
            {
                var furthest = anchor + 1;
                for (var test = rawVoxels.Length - 1; test > anchor + 1; test--)
                {
                    var maxSegCost = ComputeSegmentMaxAreaCost(in volume, in rawVoxels, anchor, test, in profile);
                    if (HasLineOfSightGround(in volume, rawVoxels[anchor], rawVoxels[test], in profile, maxSegCost))
                    {
                        furthest = test;
                        break;
                    }
                }

                AddWaypoint(in volume, rawVoxels[furthest], LocomotionMode.Ground, ref output);
                anchor = furthest;
            }
        }

        private static void SmoothSurface(
            in VoxelVolumeReadOnly volume,
            in NativeList<int3> rawVoxels,
            in AgentProfile profile,
            ref NativeList<PathWaypoint> output
        )
        {
            const float samePlaneDot = 0.96f;
            var segStart = 0;
            AddWaypoint(in volume, rawVoxels[0], LocomotionMode.Surface, ref output);

            while (segStart < rawVoxels.Length - 1)
            {
                var startCell = volume.GetCell(rawVoxels[segStart]);
                var startNormal = TraversalRules.GetSurfaceNormal(in startCell, LocomotionMode.Surface);

                var segEnd = segStart + 1;
                while (segEnd < rawVoxels.Length - 1)
                {
                    var currCell = volume.GetCell(rawVoxels[segEnd]);
                    var currNormal = TraversalRules.GetSurfaceNormal(in currCell, LocomotionMode.Surface);
                    if (math.dot(startNormal, currNormal) < samePlaneDot)
                    {
                        break;
                    }

                    segEnd++;
                }

                var anchor = segStart;
                while (anchor < segEnd)
                {
                    var furthest = anchor + 1;
                    for (var test = segEnd; test > anchor + 1; test--)
                    {
                        var maxSegCost = ComputeSegmentMaxAreaCost(in volume, in rawVoxels, anchor, test, in profile);
                        if (
                            HasLineOfSightSurface(
                                in volume,
                                rawVoxels[anchor],
                                rawVoxels[test],
                                startNormal,
                                samePlaneDot,
                                in profile,
                                maxSegCost
                            )
                        )
                        {
                            furthest = test;
                            break;
                        }
                    }

                    AddWaypoint(in volume, rawVoxels[furthest], LocomotionMode.Surface, ref output);
                    anchor = furthest;
                }

                segStart = segEnd;
            }
        }

        private static void AddWaypoint(
            in VoxelVolumeReadOnly volume,
            int3 coord,
            LocomotionMode mode,
            ref NativeList<PathWaypoint> output
        )
        {
            var cell = volume.GetCell(coord);
            output.Add(
                new PathWaypoint(
                    volume.VoxelCenterToWorld(coord).ToNavVec3(),
                    TraversalRules.GetSurfaceNormal(in cell, mode).ToNavVec3(),
                    cell.AreaId
                )
            );
        }

        public static bool HasLineOfSightAir(
            in VoxelVolumeReadOnly volume,
            int3 start,
            int3 end,
            in AgentProfile profile,
            float maxAllowedAreaCost = float.MaxValue
        )
        {
            var current = start;
            var delta = end - start;
            var step = new int3(delta.x >= 0 ? 1 : -1, delta.y >= 0 ? 1 : -1, delta.z >= 0 ? 1 : -1);

            var absDelta = math.abs(delta);
            var tDelta = new float3(
                absDelta.x > 0 ? 1f / absDelta.x : float.MaxValue,
                absDelta.y > 0 ? 1f / absDelta.y : float.MaxValue,
                absDelta.z > 0 ? 1f / absDelta.z : float.MaxValue
            );
            var tMax = tDelta * 0.5f;

            var maxSteps = absDelta.x + absDelta.y + absDelta.z + 1;
            for (var i = 0; i < maxSteps; i++)
            {
                var cell = volume.GetCell(current);
                if (
                    !TraversalRules.IsAirPassable(in cell, in profile, volume.VoxelSize)
                    || profile.GetAreaCostMultiplier(cell.AreaId) > maxAllowedAreaCost + 1e-4f
                )
                {
                    return false;
                }

                if (math.all(current == end))
                {
                    return true;
                }

                if (tMax.x <= tMax.y && tMax.x <= tMax.z)
                {
                    current.x += step.x;
                    tMax.x += tDelta.x;
                }
                else if (tMax.y <= tMax.z)
                {
                    current.y += step.y;
                    tMax.y += tDelta.y;
                }
                else
                {
                    current.z += step.z;
                    tMax.z += tDelta.z;
                }
            }

            return false;
        }

        private static bool HasLineOfSightGround(
            in VoxelVolumeReadOnly volume,
            int3 start,
            int3 end,
            in AgentProfile profile,
            float maxAllowedAreaCost
        )
        {
            var maxStep = TraversalRules.ComputeMaxStepVoxels(in profile, volume.VoxelSize);
            var maxDrop = TraversalRules.ComputeMaxDropVoxels(in profile, volume.VoxelSize);

            var delta = end - start;
            var steps = math.max(math.abs(delta.x), math.abs(delta.z));
            if (steps <= 1)
            {
                return true;
            }

            var prevY = start.y;
            for (var i = 1; i <= steps; i++)
            {
                var t = i / (float)steps;
                var x = (int)math.round(math.lerp(start.x, end.x, t));
                var z = (int)math.round(math.lerp(start.z, end.z, t));
                var expectedY = (int)math.round(math.lerp(start.y, end.y, t));

                var foundY = false;
                var bestY = expectedY;
                var searchUp = math.min(maxStep, 1);
                var searchDown = math.min(maxDrop, 1);
                for (var dy = 0; dy <= searchUp; dy++)
                {
                    var c = new int3(x, expectedY + dy, z);
                    var cell = volume.GetCell(c);
                    if (
                        profile.AllowsArea(cell.AreaId)
                        && profile.GetAreaCostMultiplier(cell.AreaId) <= maxAllowedAreaCost + 1e-4f
                        && TraversalRules.IsGroundPassable(in volume, c, in cell, in profile)
                    )
                    {
                        bestY = c.y;
                        foundY = true;
                        break;
                    }
                }

                if (!foundY)
                {
                    for (var dy = 1; dy <= searchDown; dy++)
                    {
                        var c = new int3(x, expectedY - dy, z);
                        var cell = volume.GetCell(c);
                        if (
                            profile.AllowsArea(cell.AreaId)
                            && profile.GetAreaCostMultiplier(cell.AreaId) <= maxAllowedAreaCost + 1e-4f
                            && TraversalRules.IsGroundPassable(in volume, c, in cell, in profile)
                        )
                        {
                            bestY = c.y;
                            foundY = true;
                            break;
                        }
                    }
                }

                if (!foundY)
                {
                    return false;
                }

                var yDiff = bestY - prevY;
                if (yDiff > maxStep || -yDiff > maxDrop)
                {
                    return false;
                }

                prevY = bestY;
            }

            return true;
        }

        private static bool HasLineOfSightSurface(
            in VoxelVolumeReadOnly volume,
            int3 start,
            int3 end,
            float3 planeNormal,
            float samePlaneDot,
            in AgentProfile profile,
            float maxAllowedAreaCost
        )
        {
            var delta = end - start;
            var steps = math.max(math.abs(delta.x), math.max(math.abs(delta.y), math.abs(delta.z)));
            if (steps <= 1)
            {
                return true;
            }

            for (var i = 1; i < steps; i++)
            {
                var t = i / (float)steps;
                var c = new int3(
                    (int)math.round(math.lerp(start.x, end.x, t)),
                    (int)math.round(math.lerp(start.y, end.y, t)),
                    (int)math.round(math.lerp(start.z, end.z, t))
                );
                var cell = volume.GetCell(c);
                if (
                    !TraversalRules.IsSurfacePassable(in cell)
                    || !profile.AllowsArea(cell.AreaId)
                    || profile.GetAreaCostMultiplier(cell.AreaId) > maxAllowedAreaCost + 1e-4f
                )
                {
                    return false;
                }

                var n = TraversalRules.GetSurfaceNormal(in cell, LocomotionMode.Surface);
                if (math.dot(planeNormal, n) < samePlaneDot)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
