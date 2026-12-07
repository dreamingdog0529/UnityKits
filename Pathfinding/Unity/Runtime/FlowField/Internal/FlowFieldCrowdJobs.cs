using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.FlowField.Internal
{
    internal struct CellAgentPair : IComparable<CellAgentPair>
    {
        public ulong CellKey;
        public int AgentIndex;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int CompareTo(CellAgentPair other) => CellKey.CompareTo(other.CellKey);
    }

    internal struct CellKeyComparer : IComparer<CellAgentPair>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(CellAgentPair x, CellAgentPair y) => x.CellKey.CompareTo(y.CellKey);
    }

    internal static class SpatialHashHelper
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 WorldToSpatialCell(float3 pos, float invCellSize, bool flattenY)
        {
            var c = (int3)math.floor(pos * invCellSize);
            if (flattenY)
            {
                c.y = 0;
            }

            return c;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong HashCell(int3 cell) => unchecked((ulong)VoxelMathUnity.PackKey(cell));
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct AssignSpatialCellsJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        public float InvCellSize;
        public byte FlattenY;

        [WriteOnly]
        public NativeArray<CellAgentPair> CellAgentPairs;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                CellAgentPairs[index] = new CellAgentPair { CellKey = ulong.MaxValue, AgentIndex = index };
                return;
            }

            var cell = SpatialHashHelper.WorldToSpatialCell(Positions[index], InvCellSize, FlattenY != 0);
            CellAgentPairs[index] = new CellAgentPair
            {
                CellKey = SpatialHashHelper.HashCell(cell),
                AgentIndex = index,
            };
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct BuildSpatialCellRangesJob : IJob
    {
        [ReadOnly]
        public NativeArray<CellAgentPair> SortedPairs;

        public NativeParallelHashMap<ulong, int2> CellRanges;

        public void Execute()
        {
            CellRanges.Clear();
            var count = SortedPairs.Length;
            if (count == 0)
            {
                return;
            }

            var start = 0;
            var currentKey = SortedPairs[0].CellKey;

            for (var i = 1; i < count; i++)
            {
                var key = SortedPairs[i].CellKey;
                if (key == currentKey)
                {
                    continue;
                }

                if (currentKey != ulong.MaxValue)
                {
                    CellRanges.TryAdd(currentKey, new int2(start, i - start));
                }

                start = i;
                currentKey = key;
            }

            if (currentKey != ulong.MaxValue)
            {
                CellRanges.TryAdd(currentKey, new int2(start, count - start));
            }
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    internal struct ComputeSeparationAndSteerJob : IJobParallelFor
    {
        [ReadOnly]
        public FlowFieldReadOnly Field;

        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> Radii;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        [ReadOnly]
        public NativeArray<float> FlankWeights;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<CellAgentPair> SortedPairs;

        [ReadOnly]
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

        public float InvSpatialCellSize;
        public float DefaultSeparationRadius;
        public float SeparationWeight;
        public float FlowWeight;
        public float DeltaTime;
        public byte UseInterpolation;
        public byte IntegratePositions;

        [WriteOnly]
        public NativeArray<float3> NextPositions;

        [WriteOnly]
        public NativeArray<float3> Velocities;

        [WriteOnly]
        public NativeArray<float3> DesiredDirections;

        [WriteOnly]
        public NativeArray<float3> SeparationForces;

        public NativeArray<float3> SurfaceNormals;

        public void Execute(int index)
        {
            var myPos = Positions[index];
            if (ActiveFlags[index] == 0)
            {
                NextPositions[index] = myPos;
                Velocities[index] = float3.zero;
                DesiredDirections[index] = float3.zero;
                SeparationForces[index] = float3.zero;
                return;
            }

            var mode = Field.Mode;
            var isGround2D = mode == LocomotionMode.Ground && Field.Bounds.Dimensions.y == 1;
            var myRadius = math.max(0.05f, Radii[index]);
            var sepRadius = math.max(DefaultSeparationRadius, myRadius * 2f);

            // 1. Sample Flow Field in O(1) (with Bilinear/Trilinear interpolation), or recover if pushed into a wall.
            var hasFlow = Field.TrySampleDirection(myPos, out var flowDir, UseInterpolation != 0);
            var hasCost = Field.TrySampleCost(myPos, out var integrationCost);
            var isRecovering = false;
            if (!hasFlow && Field.TrySampleEscapeDirection(myPos, out var escapeDir))
            {
                hasFlow = true;
                flowDir = escapeDir;
                isRecovering = true;
            }

            var surfaceNormal = SurfaceNormals[index];
            if (mode == LocomotionMode.Surface && Field.TrySampleSurfaceNormal(myPos, out var sampledNormal))
            {
                surfaceNormal = math.normalizesafe(
                    math.lerp(surfaceNormal, sampledNormal, math.saturate(DeltaTime * 15f + 0.35f)),
                    sampledNormal
                );
                SurfaceNormals[index] = surfaceNormal;
            }
            else if (mode == LocomotionMode.Ground && Field.TrySampleSurfaceNormal(myPos, out var groundNormal))
            {
                surfaceNormal = groundNormal;
                SurfaceNormals[index] = surfaceNormal;
            }

            // 2. Spatial-hashed O(N) separation steering (3x3 for Ground, 3x3x3 for Surface/Air).
            var myCell = SpatialHashHelper.WorldToSpatialCell(myPos, InvSpatialCellSize, isGround2D);
            var minDy = isGround2D ? 0 : -1;
            var maxDy = isGround2D ? 0 : 1;
            var sepForce = float3.zero;

            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = minDy; dy <= maxDy; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var key = SpatialHashHelper.HashCell(myCell + new int3(dx, dy, dz));
                        if (!CellRanges.TryGetValue(key, out var range))
                        {
                            continue;
                        }

                        var end = range.x + range.y;
                        for (var k = range.x; k < end; k++)
                        {
                            var otherIdx = SortedPairs[k].AgentIndex;
                            if (otherIdx == index || ActiveFlags[otherIdx] == 0)
                            {
                                continue;
                            }

                            var diff = myPos - Positions[otherIdx];
                            if (isGround2D)
                            {
                                diff.y = 0f;
                            }

                            var combinedRadius = math.max(sepRadius, myRadius + Radii[otherIdx]);
                            var distSq = math.lengthsq(diff);
                            if (distSq >= combinedRadius * combinedRadius)
                            {
                                continue;
                            }

                            float3 pushDir;
                            float dist;
                            if (distSq <= 1e-8f)
                            {
                                // Deterministic tie-breaker when two agents occupy the exact same coordinate.
                                var angle =
                                    ((index * 1664525u + (uint)otherIdx * 1013904223u) & 1023u)
                                    * (math.PI * 2f / 1024f);
                                pushDir = new float3(math.cos(angle), 0f, math.sin(angle));
                                dist = 0f;
                            }
                            else
                            {
                                dist = math.sqrt(distSq);
                                pushDir = diff / dist;
                            }

                            // Quadratic falloff: stronger push at close range.
                            var strength = 1f - dist / combinedRadius;
                            strength *= strength;
                            sepForce += pushDir * strength;
                        }
                    }
                }
            }

            // Project separation force onto the locomotion manifold.
            if (mode == LocomotionMode.Surface && math.lengthsq(surfaceNormal) > 1e-4f)
            {
                sepForce -= surfaceNormal * math.dot(sepForce, surfaceNormal);
            }
            else if (isGround2D)
            {
                sepForce.y = 0f;
            }

            // 3. Standoff / encirclement blending near goals.
            var stopDist = StoppingDistances[index];
            var flankWeight = FlankWeights[index];
            var approxDistToGoal = hasCost
                ? (integrationCost / (float)FlowFieldConstants.StraightCostScale) * Field.Bounds.CellSize
                : float.MaxValue;

            var effectiveFlow = hasFlow ? flowDir : float3.zero;
            var speedScale = 1f;

            if (stopDist > 0f && approxDistToGoal <= stopDist)
            {
                if (flankWeight > 1e-4f && math.lengthsq(effectiveFlow) > 1e-4f)
                {
                    // Tangential encirclement around goal while maintaining standoff distance.
                    var upAxis =
                        mode == LocomotionMode.Surface && math.lengthsq(surfaceNormal) > 1e-4f
                            ? surfaceNormal
                            : new float3(0f, 1f, 0f);
                    var sign = (index & 1) == 0 ? 1f : -1f;
                    var tangent = math.normalizesafe(math.cross(upAxis, effectiveFlow), float3.zero) * sign;
                    effectiveFlow = tangent * flankWeight;
                }
                else
                {
                    effectiveFlow = float3.zero;
                    speedScale = 0f;
                }
            }
            else if (flankWeight > 1e-4f && math.lengthsq(effectiveFlow) > 1e-4f)
            {
                var upAxis =
                    mode == LocomotionMode.Surface && math.lengthsq(surfaceNormal) > 1e-4f
                        ? surfaceNormal
                        : new float3(0f, 1f, 0f);
                var sign = (index & 1) == 0 ? 1f : -1f;
                var tangent = math.normalizesafe(math.cross(upAxis, effectiveFlow), float3.zero) * sign;
                effectiveFlow = math.normalizesafe(effectiveFlow + tangent * (flankWeight * 0.35f), effectiveFlow);
            }

            var combined = effectiveFlow * FlowWeight + sepForce * SeparationWeight;
            var isSurfaceCornerWrap =
                mode == LocomotionMode.Surface
                && math.lengthsq(surfaceNormal) > 1e-4f
                && math.abs(math.dot(effectiveFlow, surfaceNormal)) > 0.1f;
            if (mode == LocomotionMode.Surface && !isSurfaceCornerWrap && math.lengthsq(surfaceNormal) > 1e-4f)
            {
                combined -= surfaceNormal * math.dot(combined, surfaceNormal);
            }
            else if (isGround2D)
            {
                combined.y = 0f;
            }

            var maxSpeed = math.max(0f, MaxSpeeds[index]);
            var combinedLen = math.length(combined);
            float3 vel;
            if (combinedLen > 1e-4f)
            {
                var targetSpeed = speedScale > 0f ? maxSpeed : maxSpeed * math.saturate(combinedLen);
                vel = (combined / combinedLen) * math.min(maxSpeed, targetSpeed);
            }
            else
            {
                vel = float3.zero;
            }

            DesiredDirections[index] = effectiveFlow;
            SeparationForces[index] = sepForce;
            Velocities[index] = vel;

            if (IntegratePositions == 0)
            {
                NextPositions[index] = myPos;
                return;
            }

            var candidate = myPos + vel * DeltaTime;
            if (isRecovering || Field.IsPassable(candidate))
            {
                NextPositions[index] = candidate;
                return;
            }

            // Surface 外角回り込み（例: 垂直壁の上端から屋上へ斜め45°遷移）で境界の空中/固体セルをかすめた場合、
            // 遷移先の通行可能セル中心へ向かって確実に角を跨ぐ。
            if (mode == LocomotionMode.Surface && hasFlow)
            {
                var gridCell = Field.Bounds.WorldToCell(myPos);
                var stepCell = gridCell + (int3)math.round(flowDir);
                if (Field.Bounds.IsInBounds(stepCell))
                {
                    var stepCenter = Field.Bounds.CellToWorldCenter(stepCell);
                    if (Field.IsPassable(stepCenter))
                    {
                        var toCenter = stepCenter - myPos;
                        var distToCenter = math.length(toCenter);
                        if (distToCenter > 1e-4f)
                        {
                            var dirToCenter = toCenter / distToCenter;
                            var moveDist = maxSpeed * DeltaTime;
                            var cornerCandidate =
                                moveDist >= distToCenter ? stepCenter : myPos + dirToCenter * moveDist;
                            if (Field.IsPassable(cornerCandidate))
                            {
                                NextPositions[index] = cornerCandidate;
                                Velocities[index] = dirToCenter * maxSpeed;
                                return;
                            }

                            var bridgeDist = math.min(
                                distToCenter,
                                math.max(moveDist * 2f, Field.Bounds.CellSize * 0.65f)
                            );
                            var bridgePos = myPos + dirToCenter * bridgeDist;
                            if (Field.IsPassable(bridgePos))
                            {
                                NextPositions[index] = bridgePos;
                                Velocities[index] = dirToCenter * maxSpeed;
                                return;
                            }
                        }
                    }
                }
            }

            // Wall-sliding: project step onto passable axes so agents glide around corners without penetrating walls.
            if (!isGround2D)
            {
                var slideYZ = new float3(myPos.x, myPos.y + vel.y * DeltaTime, myPos.z + vel.z * DeltaTime);
                if (Field.IsPassable(slideYZ))
                {
                    NextPositions[index] = slideYZ;
                    Velocities[index] = new float3(0f, vel.y, vel.z);
                    return;
                }

                var slideXY = new float3(myPos.x + vel.x * DeltaTime, myPos.y + vel.y * DeltaTime, myPos.z);
                if (Field.IsPassable(slideXY))
                {
                    NextPositions[index] = slideXY;
                    Velocities[index] = new float3(vel.x, vel.y, 0f);
                    return;
                }

                var slideXZ = new float3(myPos.x + vel.x * DeltaTime, myPos.y, myPos.z + vel.z * DeltaTime);
                if (Field.IsPassable(slideXZ))
                {
                    NextPositions[index] = slideXZ;
                    Velocities[index] = new float3(vel.x, 0f, vel.z);
                    return;
                }
            }

            var slideX = new float3(myPos.x + vel.x * DeltaTime, myPos.y, myPos.z);
            var slideZ = new float3(myPos.x, myPos.y, myPos.z + vel.z * DeltaTime);
            var okX = Field.IsPassable(slideX);
            var okZ = Field.IsPassable(slideZ);

            if (okX && !okZ)
            {
                NextPositions[index] = slideX;
                Velocities[index] = new float3(vel.x, 0f, 0f);
                return;
            }

            if (okZ && !okX)
            {
                NextPositions[index] = slideZ;
                Velocities[index] = new float3(0f, 0f, vel.z);
                return;
            }

            if (!isGround2D)
            {
                var slideY = new float3(myPos.x, myPos.y + vel.y * DeltaTime, myPos.z);
                if (Field.IsPassable(slideY))
                {
                    NextPositions[index] = slideY;
                    Velocities[index] = new float3(0f, vel.y, 0f);
                    return;
                }
            }

            // Fallback: follow pure flow direction without separation push into the wall.
            var flowOnly = myPos + effectiveFlow * (maxSpeed * DeltaTime);
            NextPositions[index] = Field.IsPassable(flowOnly) ? flowOnly : myPos;
        }
    }
}
