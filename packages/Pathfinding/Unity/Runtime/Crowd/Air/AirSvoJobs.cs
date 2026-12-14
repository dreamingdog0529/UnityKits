using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Crowd.Surface;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Air
{
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstBuildAirSvoJob : IJobParallelFor
    {
        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<int3> TargetChunks;

        [ReadOnly]
        public NativeArray<int> TargetSvoIndices;

        [NativeDisableParallelForRestriction]
        public NativeArray<AirSvoChunkData> SvoChunks;

        [NativeDisableParallelForRestriction]
        public NativeArray<ulong> Level1Masks;

        public void Execute(int jobIndex)
        {
            var coord = TargetChunks[jobIndex];
            var svoIndex = TargetSvoIndices[jobIndex];
            var l1Base = svoIndex * 16;
            for (var w = 0; w < 16; w++)
            {
                Level1Masks[l1Base + w] = 0ul;
            }

            if (!Volume.ChunkMap.TryGetValue(coord, out var slot) || slot.DynamicDataIndex == ChunkSlot.UniformAirIndex)
            {
                SvoChunks[svoIndex] = new AirSvoChunkData
                {
                    Octant8Mask = 0u,
                    Sub4Mask0 = 0u,
                    Sub4Mask1 = 0u,
                    Sub4Mask2 = 0u,
                    Sub4Mask3 = 0u,
                    Level1MaskOffset = -1,
                    ChunkCodeAndMinClearance = (byte)(VoxelCell.MaxClearance << 2),
                    AreaFlagAndMaxClearance = (byte)(VoxelCell.MaxClearance << 1),
                    Pad = 0,
                };
                return;
            }

            if (slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
            {
                SvoChunks[svoIndex] = new AirSvoChunkData
                {
                    Octant8Mask = 0xFFFFu,
                    Sub4Mask0 = uint.MaxValue,
                    Sub4Mask1 = uint.MaxValue,
                    Sub4Mask2 = uint.MaxValue,
                    Sub4Mask3 = uint.MaxValue,
                    Level1MaskOffset = -1,
                    ChunkCodeAndMinClearance = 3,
                    AreaFlagAndMaxClearance = 0,
                    Pad = 0,
                };
                return;
            }

            var dynBase = slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk;
            uint sub4M0 = 0u;
            uint sub4M1 = 0u;
            uint sub4M2 = 0u;
            uint sub4M3 = 0u;
            byte minClear = VoxelCell.MaxClearance;
            byte maxClear = 0;
            var hasArea = false;
            var chunkUniformArea = true;
            var chunkFirstAreaSet = false;
            byte chunkFirstArea = 0;
            var allSolid = true;
            var allEmptySafe = true;
            var allEmpty = true;
            var subAreas = new FixedList128Bytes<byte>();
            for (var i = 0; i < 64; i++)
            {
                subAreas.Add(0);
            }

            for (var sb = 0; sb < 64; sb++)
            {
                var bx = (sb & 3) << 2;
                var by = ((sb >> 2) & 3) << 2;
                var bz = ((sb >> 4) & 3) << 2;
                var sbSolid = true;
                var sbEmpty = true;
                var sbClear2 = true;
                var sbUniformArea = true;
                var sbFirstAreaSet = false;
                byte sbFirstArea = 0;

                for (var oz = 0; oz < 2; oz++)
                {
                    for (var oy = 0; oy < 2; oy++)
                    {
                        for (var ox = 0; ox < 2; ox++)
                        {
                            var b2Empty = true;
                            var b2Clear2 = true;
                            var b2UniformArea = true;
                            var b2FirstAreaSet = false;
                            byte b2FirstArea = 0;
                            var x0 = bx + ox * 2;
                            var y0 = by + oy * 2;
                            var z0 = bz + oz * 2;
                            for (var dz = 0; dz < 2; dz++)
                            {
                                for (var dy = 0; dy < 2; dy++)
                                {
                                    for (var dx = 0; dx < 2; dx++)
                                    {
                                        var m = VoxelMathUnity.EncodeMorton(new int3(x0 + dx, y0 + dy, z0 + dz));
                                        var c = Volume.DynamicVoxels[dynBase + m];
                                        if (c.IsSolid)
                                        {
                                            b2Empty = false;
                                            b2Clear2 = false;
                                            sbEmpty = false;
                                            sbClear2 = false;
                                            allEmpty = false;
                                            allEmptySafe = false;
                                        }
                                        else
                                        {
                                            sbSolid = false;
                                            allSolid = false;
                                            if (c.Clearance < minClear)
                                            {
                                                minClear = c.Clearance;
                                            }

                                            if (c.Clearance > maxClear)
                                            {
                                                maxClear = c.Clearance;
                                            }

                                            if (c.AreaId != 0)
                                            {
                                                hasArea = true;
                                            }

                                            if (!b2FirstAreaSet)
                                            {
                                                b2FirstAreaSet = true;
                                                b2FirstArea = c.AreaId;
                                            }
                                            else if (c.AreaId != b2FirstArea)
                                            {
                                                b2UniformArea = false;
                                            }

                                            if (!sbFirstAreaSet)
                                            {
                                                sbFirstAreaSet = true;
                                                sbFirstArea = c.AreaId;
                                            }
                                            else if (c.AreaId != sbFirstArea)
                                            {
                                                sbUniformArea = false;
                                            }

                                            if (!chunkFirstAreaSet)
                                            {
                                                chunkFirstAreaSet = true;
                                                chunkFirstArea = c.AreaId;
                                            }
                                            else if (c.AreaId != chunkFirstArea)
                                            {
                                                chunkUniformArea = false;
                                            }

                                            if (c.Clearance < 2)
                                            {
                                                b2Clear2 = false;
                                                sbClear2 = false;
                                                allEmptySafe = false;
                                            }
                                        }
                                    }
                                }
                            }

                            if (b2Empty && b2UniformArea)
                            {
                                var l1Idx = ((x0 >> 1) & 7) | (((y0 >> 1) & 7) << 3) | (((z0 >> 1) & 7) << 6);
                                var wordIdx = l1Idx >> 6;
                                var bit = 1ul << (l1Idx & 63);
                                Level1Masks[l1Base + wordIdx] |= bit;
                                if (b2Clear2)
                                {
                                    Level1Masks[l1Base + 8 + wordIdx] |= bit;
                                }
                            }
                        }
                    }
                }

                subAreas[sb] = sbFirstArea;
                uint code = sbSolid ? 3u : (sbEmpty && sbUniformArea ? (sbClear2 ? 0u : 1u) : 2u);
                var word = sb >> 4;
                var shift = (sb & 15) * 2;
                if (word == 0)
                {
                    sub4M0 |= code << shift;
                }
                else if (word == 1)
                {
                    sub4M1 |= code << shift;
                }
                else if (word == 2)
                {
                    sub4M2 |= code << shift;
                }
                else
                {
                    sub4M3 |= code << shift;
                }
            }

            uint oct8Mask = 0u;
            for (var oct = 0; oct < 8; oct++)
            {
                var ox = (oct & 1) << 1;
                var oy = ((oct >> 1) & 1) << 1;
                var oz = ((oct >> 2) & 1) << 1;
                var oSolid = true;
                var oSafe = true;
                var oEmpty = true;
                var oUniformArea = true;
                var oFirstSet = false;
                byte oFirstArea = 0;
                for (var dz = 0; dz < 2; dz++)
                {
                    for (var dy = 0; dy < 2; dy++)
                    {
                        for (var dx = 0; dx < 2; dx++)
                        {
                            var sb = (ox + dx) | ((oy + dy) << 2) | ((oz + dz) << 4);
                            var word = sb >> 4;
                            var shift = (sb & 15) * 2;
                            var bits = word == 0 ? sub4M0 : (word == 1 ? sub4M1 : (word == 2 ? sub4M2 : sub4M3));
                            var c = (bits >> shift) & 3u;
                            if (c != 3u)
                            {
                                oSolid = false;
                            }

                            if (c != 0u)
                            {
                                oSafe = false;
                            }

                            if (c >= 2u)
                            {
                                oEmpty = false;
                            }
                            else
                            {
                                if (!oFirstSet)
                                {
                                    oFirstSet = true;
                                    oFirstArea = subAreas[sb];
                                }
                                else if (subAreas[sb] != oFirstArea)
                                {
                                    oUniformArea = false;
                                }
                            }
                        }
                    }
                }

                uint oc = oSolid ? 3u : (oEmpty && oUniformArea ? (oSafe ? 0u : 1u) : 2u);
                oct8Mask |= oc << (oct * 2);
            }

            byte chunkCode = allSolid
                ? (byte)3
                : (allEmpty && chunkUniformArea ? (allEmptySafe ? (byte)0 : (byte)1) : (byte)2);
            if (allSolid)
            {
                minClear = 0;
            }

            SvoChunks[svoIndex] = new AirSvoChunkData
            {
                Octant8Mask = oct8Mask,
                Sub4Mask0 = sub4M0,
                Sub4Mask1 = sub4M1,
                Sub4Mask2 = sub4M2,
                Sub4Mask3 = sub4M3,
                Level1MaskOffset = l1Base,
                ChunkCodeAndMinClearance = (byte)((chunkCode & 3) | ((minClear & 0x3F) << 2)),
                AreaFlagAndMaxClearance = (byte)((hasArea ? 1 : 0) | ((maxClear & 0x3F) << 1)),
                Pad = 0,
            };
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstAirSvoAStarJob : IJobParallelFor
    {
        private const float HeuristicWeight = 1.50f;
        private const float WallClearancePenaltyScale = 0.5f;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<AirSvoChunkData> SvoChunks;

        [ReadOnly]
        public NativeArray<ulong> Level1Masks;

        [ReadOnly]
        public NativeArray<int> ChunkGrid;

        [ReadOnly]
        public NativeArray<int> ChunkDynBases;

        public int3 GridDims;

        [ReadOnly]
        public NativeArray<AirPathQuery> Queries;

        public AgentProfile Profile;
        public int MaxExpandedNodes;
        public ushort Stamp;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> ScratchPoolRaw;

        [WriteOnly]
        public NativeArray<AirPathResult> Results;

        public void Execute(int queryIndex)
        {
            var q = Queries[queryIndex];
            var profile = Profile;
            var reqClear = q.ReqClearance;
            var prefVoxels = (int)math.ceil(profile.PreferredWallClearance * Volume.InvVoxelSize);
            var startPos = (float3)q.StartVoxel + 0.5f;
            var goalPos = (float3)q.GoalVoxel + 0.5f;

            var result = new AirPathResult();

            if (HasUniformSafeLos(q.StartVoxel, q.GoalVoxel, in profile, reqClear, prefVoxels))
            {
                result.Waypoints.Add(Volume.VoxelCenterToWorld(q.GoalVoxel));
                result.ExpandedNodes = 1;
                result.Found = 1;
                result.IsPartial = 0;
                Results[queryIndex] = result;
                return;
            }

            var startNode = ResolveSvoNode(q.StartVoxel, reqClear, out _);
            var goalNode = ResolveSvoNode(q.GoalVoxel, reqClear, out _);
            if (startNode.w <= 0 || goalNode.w <= 0)
            {
                Results[queryIndex] = result;
                return;
            }

            var rawPtr = (byte*)ScratchPoolRaw.GetUnsafePtr();
            var slotPtr = rawPtr + q.ScratchSlotIndex * CrowdScratchPool.BytesPerSlot;
            var hashTable = (AirHashSlot*)(slotPtr + AirSvoMath.HashByteOffset);
            var heapTable = (AirHeapSlot*)(slotPtr + AirSvoMath.HeapByteOffset);
            var heapCount = 0;
            var stamp = Stamp;

            var startKey = VoxelGridCoord.PackKey(startNode.x, startNode.y, startNode.z);
            var startH = HeuristicPos(startPos, goalPos, in profile);
            var startSlot = HashProbeSlot(hashTable, stamp, startKey, out _);
            hashTable[startSlot] = AirSvoMath.PackHashSlot(startKey, startNode, startPos, 0f, -1, stamp);
            FlatHeapPush(
                heapTable,
                ref heapCount,
                new AirHeapSlot { TableSlot = startSlot, F = startH * HeuristicWeight }
            );

            var expanded = 0;
            var bestSlot = startSlot;
            var bestH = startH;
            var reached = false;
            var maxExp = math.max(64, MaxExpandedNodes);

            while (heapCount > 0 && expanded < maxExp)
            {
                var top = FlatHeapPop(heapTable, ref heapCount);
                var curSlot = top.TableSlot;
                var rec = hashTable[curSlot];
                if (rec.Closed != 0)
                {
                    continue;
                }

                rec.Closed = 1;
                hashTable[curSlot] = rec;

                var cur = AirSvoMath.UnpackNodeFromKey(rec.Key, rec.SizeLog2);
                var curPos = AirSvoMath.UnpackEntryPos(in rec);
                var curG = rec.G;

                expanded++;
                if (
                    ContainsVoxel(cur, q.GoalVoxel)
                    || cur.Equals(goalNode)
                    || (
                        cur.w >= 4
                        && (expanded & 31) == 0
                        && math.cmax(math.abs((int3)math.floor(curPos) - q.GoalVoxel)) <= 96
                        && HasUniformSafeLos((int3)math.floor(curPos), q.GoalVoxel, in profile, reqClear, prefVoxels)
                    )
                )
                {
                    bestSlot = curSlot;
                    reached = true;
                    break;
                }

                var hCur = HeuristicPos(curPos, goalPos, in profile);
                if (hCur < bestH)
                {
                    bestH = hCur;
                    bestSlot = curSlot;
                }

                for (var d = 0; d < 6; d++)
                {
                    ExpandSvoFace(
                        cur,
                        curSlot,
                        curPos,
                        cur.w,
                        curG,
                        SurfaceFaceMath.FaceNormalInt(d),
                        q.GoalVoxel,
                        goalPos,
                        reqClear,
                        stamp,
                        in profile,
                        hashTable,
                        heapTable,
                        ref heapCount
                    );
                }
            }

            var revVoxels = (int3*)(slotPtr + AirSvoMath.RevVoxelsByteOffset);
            var revCount = 0;
            if (reached)
            {
                revVoxels[revCount++] = q.GoalVoxel;
            }

            var traceSlot = bestSlot;
            while (traceSlot >= 0 && traceSlot < AirSvoMath.ScratchHashSize && revCount < AirSvoMath.MaxTraceVoxels)
            {
                var rec = hashTable[traceSlot];
                if (rec.Stamp != stamp || rec.Closed == 2)
                {
                    break;
                }

                rec.Closed = 2;
                hashTable[traceSlot] = rec;
                revVoxels[revCount++] = (int3)math.floor(AirSvoMath.UnpackEntryPos(in rec));
                traceSlot = rec.ParentSlot;
            }

            // O(N) forward greedy Conditional LOS smoothing with hierarchical SVO skipping
            if (revCount > 0)
            {
                var anchor = revCount - 1;
                while (anchor > 0 && result.Waypoints.Length < 40)
                {
                    var next = anchor - 1;
                    if (
                        anchor >= 2
                        && anchor <= 24
                        && HasUniformSafeLos(revVoxels[anchor], revVoxels[0], in profile, reqClear, prefVoxels)
                    )
                    {
                        next = 0;
                    }
                    else
                    {
                        var minCand = math.max(0, anchor - 12);
                        for (var cand = anchor - 2; cand >= minCand; cand--)
                        {
                            if (HasUniformSafeLos(revVoxels[anchor], revVoxels[cand], in profile, reqClear, prefVoxels))
                            {
                                next = cand;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }

                    result.Waypoints.Add(Volume.VoxelCenterToWorld(revVoxels[next]));
                    anchor = next;
                }
            }

            result.ExpandedNodes = expanded;
            result.Found = (byte)(reached ? 1 : 0);
            result.IsPartial = (byte)(!reached && result.Waypoints.Length > 0 ? 1 : 0);
            Results[queryIndex] = result;
        }

        private void ExpandSvoFace(
            int4 cur,
            int curSlot,
            float3 curPos,
            int curSize,
            float curG,
            int3 dir,
            int3 goal,
            float3 goalPos,
            byte reqClear,
            ushort stamp,
            in AgentProfile profile,
            AirHashSlot* hashTable,
            AirHeapSlot* heapTable,
            ref int heapCount
        )
        {
            var origin = new int3(cur.x, cur.y, cur.z);
            var clampedGoal = math.clamp(goal, origin, origin + new int3(curSize - 1));
            var fx = dir.x > 0 ? origin.x + curSize : (dir.x < 0 ? origin.x - 1 : clampedGoal.x);
            var fy = dir.y > 0 ? origin.y + curSize : (dir.y < 0 ? origin.y - 1 : clampedGoal.y);
            var fz = dir.z > 0 ? origin.z + curSize : (dir.z < 0 ? origin.z - 1 : clampedGoal.z);
            var primaryProbe = new int3(fx, fy, fz);

            var primaryNb = ResolveSvoNode(primaryProbe, reqClear, out var primaryArea);
            if (math.abs(primaryNb.w) >= curSize)
            {
                if (primaryNb.w > 0)
                {
                    TryRelaxSvo(
                        cur,
                        curSlot,
                        curPos,
                        curG,
                        primaryNb,
                        primaryArea,
                        dir,
                        goalPos,
                        reqClear,
                        stamp,
                        in profile,
                        hashTable,
                        heapTable,
                        ref heapCount
                    );
                }

                return;
            }

            if (primaryNb.w > 0)
            {
                TryRelaxSvo(
                    cur,
                    curSlot,
                    curPos,
                    curG,
                    primaryNb,
                    primaryArea,
                    dir,
                    goalPos,
                    reqClear,
                    stamp,
                    in profile,
                    hashTable,
                    heapTable,
                    ref heapCount
                );
            }

            if (curSize <= 1)
            {
                return;
            }

            var baseFace =
                origin
                + math.select(int3.zero, new int3(curSize), dir > 0)
                + math.select(int3.zero, new int3(-1), dir < 0);
            SurfaceFaceMath.GetFaceTangents(
                SurfaceFaceMath.DirToFaceDir(dir),
                out var uAxis,
                out _,
                out var vAxis,
                out _
            );
            uAxis = math.abs(uAxis);
            vAxis = math.abs(vAxis);
            var half = curSize >> 1;

            for (var qv = 0; qv < 2; qv++)
            {
                for (var qu = 0; qu < 2; qu++)
                {
                    var quadOrigin = baseFace + uAxis * (qu * half) + vAxis * (qv * half);
                    var qProbe = quadOrigin + uAxis * (half >> 1) + vAxis * (half >> 1);
                    var qNb = ResolveSvoNode(qProbe, reqClear, out var qArea);
                    if (math.abs(qNb.w) >= half)
                    {
                        if (qNb.w > 0 && !qNb.Equals(primaryNb))
                        {
                            TryRelaxSvo(
                                cur,
                                curSlot,
                                curPos,
                                curG,
                                qNb,
                                qArea,
                                dir,
                                goalPos,
                                reqClear,
                                stamp,
                                in profile,
                                hashTable,
                                heapTable,
                                ref heapCount
                            );
                        }

                        continue;
                    }

                    var subHalf = half >> 1;
                    if (subHalf == 0 || curSize >= 8)
                    {
                        if (qNb.w > 0 && !qNb.Equals(primaryNb))
                        {
                            TryRelaxSvo(
                                cur,
                                curSlot,
                                curPos,
                                curG,
                                qNb,
                                qArea,
                                dir,
                                goalPos,
                                reqClear,
                                stamp,
                                in profile,
                                hashTable,
                                heapTable,
                                ref heapCount
                            );
                        }

                        continue;
                    }

                    for (var sv = 0; sv < 2; sv++)
                    {
                        for (var su = 0; su < 2; su++)
                        {
                            var sProbe =
                                quadOrigin
                                + uAxis * (su * subHalf + (subHalf >> 1))
                                + vAxis * (sv * subHalf + (subHalf >> 1));
                            var sNb = ResolveSvoNode(sProbe, reqClear, out var sArea);
                            if (sNb.w > 0 && !sNb.Equals(primaryNb))
                            {
                                TryRelaxSvo(
                                    cur,
                                    curSlot,
                                    curPos,
                                    curG,
                                    sNb,
                                    sArea,
                                    dir,
                                    goalPos,
                                    reqClear,
                                    stamp,
                                    in profile,
                                    hashTable,
                                    heapTable,
                                    ref heapCount
                                );
                            }
                        }
                    }
                }
            }
        }

        private void TryRelaxSvo(
            int4 cur,
            int curSlot,
            float3 curPos,
            float curG,
            int4 neighbor,
            byte areaId,
            int3 dir,
            float3 goalPos,
            byte reqClear,
            ushort stamp,
            in AgentProfile profile,
            AirHashSlot* hashTable,
            AirHeapSlot* heapTable,
            ref int heapCount
        )
        {
            var nextPos = AirSvoMath.ComputePortalEntryPos(cur, curPos, neighbor, dir, goalPos);
            var areaMult = profile.GetAreaCostMultiplier(areaId);
            var clearancePenalty = 1f;
            var prefVoxels = profile.PreferredWallClearance * Volume.InvVoxelSize;

            if (neighbor.w == 1 && prefVoxels > 1f)
            {
                var cell = FastGetCell(new int3(neighbor.x, neighbor.y, neighbor.z));
                if (cell.Clearance < reqClear)
                {
                    return;
                }

                if (cell.Clearance < prefVoxels)
                {
                    var deficit = (prefVoxels - cell.Clearance) / math.max(1f, prefVoxels);
                    clearancePenalty = 1f + deficit * WallClearancePenaltyScale;
                }
            }

            var delta = nextPos - curPos;
            var dist = math.length(delta) * Volume.VoxelSize;
            var sizeBias =
                neighbor.w >= 16
                    ? 0.94f
                    : (neighbor.w >= 8 ? 0.96f : (neighbor.w >= 4 ? 0.98f : (neighbor.w >= 2 ? 0.99f : 1.0f)));
            var stepCost = dist * areaMult * clearancePenalty * sizeBias;
            if (math.abs(delta.y) > 0.1f)
            {
                var horiz = math.length(new float2(delta.x, delta.z));
                var vertFrac = math.abs(delta.y) / math.max(1e-3f, math.abs(delta.y) + horiz);
                stepCost *= 1f + (profile.VerticalCostMultiplier - 1f) * vertFrac;
            }

            var nextKey = VoxelGridCoord.PackKey(neighbor.x, neighbor.y, neighbor.z);
            var tentativeG = curG + stepCost;
            var slot = HashProbeSlot(hashTable, stamp, nextKey, out var found);
            if (slot < 0)
            {
                return;
            }

            if (found && tentativeG >= hashTable[slot].G - 1e-3f)
            {
                return;
            }

            hashTable[slot] = AirSvoMath.PackHashSlot(nextKey, neighbor, nextPos, tentativeG, curSlot, stamp);
            var h = HeuristicPos(nextPos, goalPos, in profile);
            var f = math.max(0f, tentativeG + h * HeuristicWeight - AirSvoMath.CoarsePriorityMeters(neighbor.w));
            FlatHeapPush(heapTable, ref heapCount, new AirHeapSlot { TableSlot = slot, F = f });
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int LookupChunkIndex(int3 chunk)
        {
            var rel = chunk - Volume.MinChunk;
            return ChunkGrid[rel.x + rel.y * GridDims.x + rel.z * GridDims.x * GridDims.y];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private VoxelCell FastGetCell(int3 voxel)
        {
            var chunk = VoxelMathUnity.VoxelToChunk(voxel);
            if (!Volume.IsChunkInBounds(chunk))
            {
                return VoxelCell.SolidStaticCell;
            }

            var rel = chunk - Volume.MinChunk;
            var flat = rel.x + rel.y * GridDims.x + rel.z * GridDims.x * GridDims.y;
            var dynBase = ChunkDynBases[flat];
            if (dynBase == ChunkSlot.UniformAirIndex)
            {
                return VoxelCell.EmptyAir;
            }

            if (dynBase == ChunkSlot.UniformSolidIndex)
            {
                return VoxelCell.SolidStaticCell;
            }

            var local = VoxelMathUnity.VoxelToLocal(voxel);
            return Volume.DynamicVoxels[dynBase + VoxelMathUnity.EncodeMorton(local)];
        }

        private int4 ResolveSvoNode(int3 voxel, byte reqClear, out byte areaId)
        {
            areaId = 0;
            var chunk = VoxelMathUnity.VoxelToChunk(voxel);
            if (!Volume.IsChunkInBounds(chunk))
            {
                return new int4(0, 0, 0, -16);
            }

            var svoIdx = LookupChunkIndex(chunk);
            if (svoIdx < 0)
            {
                var o = chunk * VoxelGridCoord.ChunkSize;
                return new int4(o.x, o.y, o.z, 16);
            }

            var svo = SvoChunks[svoIdx];
            var chunkCode = svo.ChunkCodeAndMinClearance & 3;
            var chunkMinClear = (svo.ChunkCodeAndMinClearance >> 2) & 0x3F;
            var hasArea = (svo.AreaFlagAndMaxClearance & 1) != 0;
            if (chunkCode == 3)
            {
                return new int4(0, 0, 0, -16);
            }

            if ((chunkCode == 0 || chunkCode == 1) && chunkMinClear >= reqClear)
            {
                if (hasArea)
                {
                    areaId = FastGetCell(voxel).AreaId;
                    if (!Profile.AllowsArea(areaId))
                    {
                        return new int4(0, 0, 0, -16);
                    }
                }

                var o = chunk * VoxelGridCoord.ChunkSize;
                return new int4(o.x, o.y, o.z, 16);
            }

            var local = VoxelMathUnity.VoxelToLocal(voxel);
            var oct = (local.x >> 3) | ((local.y >> 3) << 1) | ((local.z >> 3) << 2);
            var octCode = svo.GetOctant8Code(oct);
            if (octCode == 3)
            {
                return new int4(0, 0, 0, -8);
            }

            if ((octCode == 0 && reqClear <= 2) || (octCode == 1 && reqClear == 1))
            {
                if (hasArea)
                {
                    areaId = FastGetCell(voxel).AreaId;
                    if (!Profile.AllowsArea(areaId))
                    {
                        return new int4(0, 0, 0, -8);
                    }
                }

                var o = chunk * VoxelGridCoord.ChunkSize + new int3(local.x & ~7, local.y & ~7, local.z & ~7);
                return new int4(o.x, o.y, o.z, 8);
            }

            var sb = (local.x >> 2) | ((local.y >> 2) << 2) | ((local.z >> 2) << 4);
            var sbCode = svo.GetSub4Code(sb);
            if (sbCode == 3)
            {
                return new int4(0, 0, 0, -4);
            }

            if ((sbCode == 0 && reqClear <= 2) || (sbCode == 1 && reqClear == 1))
            {
                if (hasArea)
                {
                    areaId = FastGetCell(voxel).AreaId;
                    if (!Profile.AllowsArea(areaId))
                    {
                        return new int4(0, 0, 0, -4);
                    }
                }

                var o = chunk * VoxelGridCoord.ChunkSize + new int3(local.x & ~3, local.y & ~3, local.z & ~3);
                return new int4(o.x, o.y, o.z, 4);
            }

            if (svo.Level1MaskOffset >= 0 && reqClear <= 2)
            {
                var l1Idx = (local.x >> 1) | ((local.y >> 1) << 3) | ((local.z >> 1) << 6);
                var maskWordBase = reqClear == 1 ? 0 : 8;
                var word = Level1Masks[svo.Level1MaskOffset + maskWordBase + (l1Idx >> 6)];
                if ((word & (1ul << (l1Idx & 63))) != 0ul)
                {
                    if (hasArea)
                    {
                        areaId = FastGetCell(voxel).AreaId;
                        if (!Profile.AllowsArea(areaId))
                        {
                            return new int4(0, 0, 0, -2);
                        }
                    }

                    var o = chunk * VoxelGridCoord.ChunkSize + new int3(local.x & ~1, local.y & ~1, local.z & ~1);
                    return new int4(o.x, o.y, o.z, 2);
                }
            }

            var cell = FastGetCell(voxel);
            if (!cell.IsEmpty || cell.Clearance < reqClear || !Profile.AllowsArea(cell.AreaId))
            {
                return int4.zero;
            }

            areaId = cell.AreaId;
            return new int4(voxel.x, voxel.y, voxel.z, 1);
        }

        private bool HasUniformSafeLos(int3 a, int3 b, in AgentProfile profile, byte reqClear, int prefVoxels)
        {
            var refArea = FastGetCell(a).AreaId;
            var refAreaMult = profile.GetAreaCostMultiplier(refArea);
            var reqMin = (byte)math.max(reqClear, prefVoxels);
            var diff = b - a;
            var steps = math.max(math.abs(diff.x), math.max(math.abs(diff.y), math.abs(diff.z)));
            if (steps <= 1)
            {
                return true;
            }

            var fa = (float3)a + 0.5f;
            var fb = (float3)b + 0.5f;
            var stepVec = (fb - fa) / steps;
            var s = 1;
            while (s <= steps)
            {
                var p = fa + stepVec * s;
                var v = (int3)math.floor(p);
                var needClear = s < steps ? reqMin : reqClear;
                var node = ResolveSvoNode(v, needClear, out var nodeArea);
                if (
                    node.w <= 0
                    || !profile.AllowsArea(nodeArea)
                    || (nodeArea != refArea && math.abs(profile.GetAreaCostMultiplier(nodeArea) - refAreaMult) > 0.01f)
                )
                {
                    return false;
                }

                if (node.w > 1)
                {
                    var bMin = (float3)new int3(node.x, node.y, node.z);
                    var bMax = bMin + new float3(node.w);
                    var tx =
                        stepVec.x > 1e-5f
                            ? (bMax.x - p.x) / stepVec.x
                            : (stepVec.x < -1e-5f ? (bMin.x - p.x) / stepVec.x : 1e6f);
                    var ty =
                        stepVec.y > 1e-5f
                            ? (bMax.y - p.y) / stepVec.y
                            : (stepVec.y < -1e-5f ? (bMin.y - p.y) / stepVec.y : 1e6f);
                    var tz =
                        stepVec.z > 1e-5f
                            ? (bMax.z - p.z) / stepVec.z
                            : (stepVec.z < -1e-5f ? (bMin.z - p.z) / stepVec.z : 1e6f);
                    var tExit = math.min(tx, math.min(ty, tz));
                    s += math.max(1, (int)math.floor(tExit));
                }
                else
                {
                    s++;
                }
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int HashProbeSlot(AirHashSlot* table, ushort stamp, long key, out bool found)
        {
            var h = (ulong)key * 11400714819323198485ul;
            var slot = (int)((h >> 53) & AirSvoMath.ScratchHashMask);
            for (var probe = 0; probe < 64; probe++)
            {
                var idx = (slot + probe) & AirSvoMath.ScratchHashMask;
                var entry = table[idx];
                if (entry.Stamp != stamp)
                {
                    found = false;
                    return idx;
                }

                if (entry.Key == key)
                {
                    found = true;
                    return idx;
                }
            }

            found = false;
            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void FlatHeapPush(AirHeapSlot* heap, ref int heapCount, AirHeapSlot entry)
        {
            if (heapCount >= AirSvoMath.ScratchHeapCapacity)
            {
                return;
            }

            var idx = heapCount++;
            while (idx > 0)
            {
                var parent = (idx - 1) >> 1;
                var pItem = heap[parent];
                if (pItem.F <= entry.F)
                {
                    break;
                }

                heap[idx] = pItem;
                idx = parent;
            }

            heap[idx] = entry;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static AirHeapSlot FlatHeapPop(AirHeapSlot* heap, ref int heapCount)
        {
            var root = heap[0];
            var lastIdx = --heapCount;
            if (lastIdx > 0)
            {
                var last = heap[lastIdx];
                var idx = 0;
                while (true)
                {
                    var left = (idx << 1) + 1;
                    if (left >= lastIdx)
                    {
                        break;
                    }

                    var right = left + 1;
                    var smallest = right < lastIdx && heap[right].F < heap[left].F ? right : left;
                    var sItem = heap[smallest];
                    if (last.F <= sItem.F)
                    {
                        break;
                    }

                    heap[idx] = sItem;
                    idx = smallest;
                }

                heap[idx] = last;
            }

            return root;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ContainsVoxel(int4 node, int3 v) =>
            v.x >= node.x
            && v.x < node.x + node.w
            && v.y >= node.y
            && v.y < node.y + node.w
            && v.z >= node.z
            && v.z < node.z + node.w;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private float HeuristicPos(float3 pos, float3 goalPos, in AgentProfile profile) =>
            math.length(pos - goalPos) * Volume.VoxelSize * profile.MinAreaCostMultiplier;
    }

    // 2-stage Air confinement escape: Stage 1 uses 26-neighbor local BFS up to 256 cells;
    // Stage 2 = 18-ray (6 cardinal + 12 face-diagonal) scan up to 16 cells to avoid diagonal exit false-negatives.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstAirConfinementEscapeJob : IJobParallelFor
    {
        public const int MaxBfsCells = 256;
        public const int MaxRayCells = 16;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<AirConfinementEscapeRequest> Requests;

        public AgentProfile Profile;

        [WriteOnly]
        public NativeArray<AirConfinementEscapeResult> Results;

        public void Execute(int index)
        {
            var req = Requests[index];
            var start = req.StartVoxel;
            var reqClear = req.ReqClearance;

            // Stage 1: 26-neighbor local BFS up to 256 cells
            var queue = new FixedList4096Bytes<int3>();
            var visited = new FixedList4096Bytes<long>();
            queue.Add(start);
            visited.Add(VoxelGridCoord.PackKey(start.x, start.y, start.z));

            var head = 0;
            while (head < queue.Length && visited.Length < MaxBfsCells)
            {
                var cur = queue[head++];
                if (IsSafeAirCell(cur, reqClear))
                {
                    Results[index] = new AirConfinementEscapeResult
                    {
                        AgentIndex = req.AgentIndex,
                        EscapeVoxel = cur,
                        Escaped = 1,
                        UsedStage = 1,
                    };
                    return;
                }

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

                            var nb = cur + new int3(dx, dy, dz);
                            if (!Volume.IsVoxelInBounds(nb))
                            {
                                continue;
                            }

                            var key = VoxelGridCoord.PackKey(nb.x, nb.y, nb.z);
                            if (ContainsKey(in visited, key))
                            {
                                continue;
                            }

                            if (IsSafeAirCell(nb, reqClear))
                            {
                                Results[index] = new AirConfinementEscapeResult
                                {
                                    AgentIndex = req.AgentIndex,
                                    EscapeVoxel = nb,
                                    Escaped = 1,
                                    UsedStage = 1,
                                };
                                return;
                            }

                            if (visited.Length < MaxBfsCells && queue.Length < MaxBfsCells)
                            {
                                visited.Add(key);
                                queue.Add(nb);
                            }
                        }
                    }
                }
            }

            // Stage 2: 18-ray emergency scan (6 cardinal + 12 face-diagonal) up to 16 cells
            var bestCell = start;
            var bestDistSq = int.MaxValue;
            var foundRay = false;

            for (var r = 0; r < 18; r++)
            {
                var dir = GetRayDirection18(r);
                for (var step = 1; step <= MaxRayCells; step++)
                {
                    var probe = start + dir * step;
                    if (!Volume.IsVoxelInBounds(probe))
                    {
                        break;
                    }

                    if (IsSafeAirCell(probe, reqClear))
                    {
                        var diff = probe - start;
                        var dSq = diff.x * diff.x + diff.y * diff.y + diff.z * diff.z;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestCell = probe;
                            foundRay = true;
                        }

                        break;
                    }
                }
            }

            // Fallback: accept any empty cell along 18 rays (Clearance >= 1) if strict clearance was unreachable
            if (!foundRay && reqClear > 1)
            {
                for (var r = 0; r < 18; r++)
                {
                    var dir = GetRayDirection18(r);
                    for (var step = 1; step <= MaxRayCells; step++)
                    {
                        var probe = start + dir * step;
                        if (!Volume.IsVoxelInBounds(probe))
                        {
                            break;
                        }

                        if (IsSafeAirCell(probe, 1))
                        {
                            var diff = probe - start;
                            var dSq = diff.x * diff.x + diff.y * diff.y + diff.z * diff.z;
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                bestCell = probe;
                                foundRay = true;
                            }

                            break;
                        }
                    }
                }
            }

            Results[index] = new AirConfinementEscapeResult
            {
                AgentIndex = req.AgentIndex,
                EscapeVoxel = bestCell,
                Escaped = (byte)(foundRay ? 1 : 0),
                UsedStage = (byte)(foundRay ? 2 : 0),
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsSafeAirCell(int3 v, byte reqClear)
        {
            if (!Volume.IsVoxelInBounds(v))
            {
                return false;
            }

            var c = Volume.GetCell(v);
            return c.IsEmpty && c.Clearance >= reqClear && Profile.AllowsArea(c.AreaId);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ContainsKey(in FixedList4096Bytes<long> list, long key)
        {
            for (var i = 0; i < list.Length; i++)
            {
                if (list[i] == key)
                {
                    return true;
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int3 GetRayDirection18(int r) =>
            r switch
            {
                0 => new int3(0, 1, 0),
                1 => new int3(1, 0, 0),
                2 => new int3(-1, 0, 0),
                3 => new int3(0, 0, 1),
                4 => new int3(0, 0, -1),
                5 => new int3(0, -1, 0),
                6 => new int3(1, 1, 0),
                7 => new int3(-1, 1, 0),
                8 => new int3(0, 1, 1),
                9 => new int3(0, 1, -1),
                10 => new int3(1, 0, 1),
                11 => new int3(1, 0, -1),
                12 => new int3(-1, 0, 1),
                13 => new int3(-1, 0, -1),
                14 => new int3(1, -1, 0),
                15 => new int3(-1, -1, 0),
                16 => new int3(0, -1, 1),
                _ => new int3(0, -1, -1),
            };
    }

    // Burst parallel Air pre-step: confinement check + target goal resolution + Terminal Direct-LOS check across all Air agents.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstAirPreStepJob : IJobParallelFor
    {
        private const float DefaultArrivalRadiusMargin = 0.25f;
        private const float TerminalAlwaysLosDistanceMeters = 24.0f;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<CrowdGoalRuntime> ActiveGoals;

        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<byte> ReqClearances;

        [ReadOnly]
        public NativeArray<int> GoalIds;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        [ReadOnly]
        public NativeArray<AirAgentPathState> PathStates;

        public AgentProfile Profile;
        public byte HasGoals;
        public int FrameIndex;

        [WriteOnly]
        public NativeArray<byte> OutIsConfined;

        [WriteOnly]
        public NativeArray<byte> OutHasDirectLos;

        [WriteOnly]
        public NativeArray<int> OutAssignedSlots;

        [WriteOnly]
        public NativeArray<int> OutTargetGoalIds;

        [WriteOnly]
        public NativeArray<float3> OutTargetGoalPos;

        [WriteOnly]
        public NativeArray<float> OutTargetGoalRadius;

        [WriteOnly]
        public NativeArray<float3> OutDesiredVelocities;

        [WriteOnly]
        public NativeArray<float> OutDistancesToGoal;

        [WriteOnly]
        public NativeArray<byte> OutStatuses;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                OutIsConfined[index] = 0;
                OutHasDirectLos[index] = 0;
                return;
            }

            var pos = Positions[index];
            var reqClear = ReqClearances[index];
            var startV = Volume.WorldToVoxel(pos);
            var confined = !Volume.IsVoxelInBounds(startV) || !IsSafeAirCell(Volume.GetCell(startV), reqClear);
            OutIsConfined[index] = (byte)(confined ? 1 : 0);
            if (confined)
            {
                OutHasDirectLos[index] = 0;
                OutDesiredVelocities[index] = float3.zero;
                return;
            }

            if (HasGoals == 0 || ActiveGoals.Length == 0)
            {
                OutHasDirectLos[index] = 1;
                OutDesiredVelocities[index] = float3.zero;
                OutStatuses[index] = (byte)CrowdAgentStatus.Arrived;
                return;
            }

            var goalId = GoalIds[index];
            var goalIdx = ResolveGoalIndex(goalId, pos);
            var g = ActiveGoals[goalIdx];
            OutAssignedSlots[index] = goalId >= 0 ? g.AssignedSlot : CrowdGoalSlotManager.AllGoalsSlot;
            OutTargetGoalIds[index] = g.GoalId;
            OutTargetGoalPos[index] = g.Position;
            OutTargetGoalRadius[index] = g.Radius;

            var toGoal = g.Position - pos;
            var dist = math.length(toGoal);
            OutDistancesToGoal[index] = dist;

            var stopRadius = math.max(StoppingDistances[index], g.Radius + DefaultArrivalRadiusMargin);
            if (dist <= stopRadius)
            {
                OutHasDirectLos[index] = 1;
                OutDesiredVelocities[index] = float3.zero;
                OutStatuses[index] = (byte)CrowdAgentStatus.Arrived;
                return;
            }

            // Beyond terminal range, amortize direct-LOS checks for agents already following a cached sector path
            if (
                dist > TerminalAlwaysLosDistanceMeters
                && PathStates[index].HasSector != 0
                && ((index + FrameIndex) & 3) != 0
            )
            {
                OutHasDirectLos[index] = 0;
                return;
            }

            var goalV = Volume.WorldToVoxel(g.Position);
            var prefVoxels = (int)math.ceil(Profile.PreferredWallClearance * Volume.InvVoxelSize);
            if (HasDirectSafeLos(startV, goalV, reqClear, prefVoxels))
            {
                OutHasDirectLos[index] = 1;
                OutDesiredVelocities[index] = (toGoal / dist) * MaxSpeeds[index];
                OutStatuses[index] = (byte)CrowdAgentStatus.Moving;
            }
            else
            {
                OutHasDirectLos[index] = 0;
            }
        }

        private int ResolveGoalIndex(int goalId, float3 pos)
        {
            if (goalId >= 0)
            {
                for (var i = 0; i < ActiveGoals.Length; i++)
                {
                    if (ActiveGoals[i].GoalId == goalId)
                    {
                        return i;
                    }
                }
            }

            var best = 0;
            var bestSq = math.distancesq(pos, ActiveGoals[0].Position);
            for (var i = 1; i < ActiveGoals.Length; i++)
            {
                var dSq = math.distancesq(pos, ActiveGoals[i].Position);
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = i;
                }
            }

            return best;
        }

        private bool HasDirectSafeLos(int3 a, int3 b, byte reqClear, int prefVoxels)
        {
            const int MaxDirectLosSteps = 96;
            var delta = b - a;
            var steps = math.max(math.abs(delta.x), math.max(math.abs(delta.y), math.abs(delta.z)));
            if (steps == 0)
            {
                return true;
            }

            if (steps > MaxDirectLosSteps)
            {
                return false;
            }

            var startCell = Volume.GetCell(a);
            var refArea = startCell.AreaId;
            var refAreaMult = Profile.GetAreaCostMultiplier(refArea);
            var reqMin = (byte)math.max(reqClear, prefVoxels);
            var fa = (float3)a + 0.5f;
            var fb = (float3)b + 0.5f;
            var stepVec = (fb - fa) / steps;
            var s = 1;

            while (s <= steps)
            {
                var p = fa + stepVec * s;
                var v = (int3)math.floor(p);
                var c = VoxelMathUnity.VoxelToChunk(v);
                if (!Volume.IsChunkInBounds(c))
                {
                    return false;
                }

                // Skip entire 16x16x16 uniform-air chunks in O(1) instead of marching voxel-by-voxel
                if (
                    math.abs(refAreaMult - 1.0f) <= 0.01f
                    && (
                        !Volume.ChunkMap.TryGetValue(c, out var slot)
                        || slot.DynamicDataIndex == ChunkSlot.UniformAirIndex
                    )
                )
                {
                    var bMin = (float3)(c * VoxelGridCoord.ChunkSize);
                    var bMax = bMin + new float3(VoxelGridCoord.ChunkSize);
                    var tx =
                        stepVec.x > 1e-5f
                            ? (bMax.x - p.x) / stepVec.x
                            : (stepVec.x < -1e-5f ? (bMin.x - p.x) / stepVec.x : 1e6f);
                    var ty =
                        stepVec.y > 1e-5f
                            ? (bMax.y - p.y) / stepVec.y
                            : (stepVec.y < -1e-5f ? (bMin.y - p.y) / stepVec.y : 1e6f);
                    var tz =
                        stepVec.z > 1e-5f
                            ? (bMax.z - p.z) / stepVec.z
                            : (stepVec.z < -1e-5f ? (bMin.z - p.z) / stepVec.z : 1e6f);
                    s += math.max(1, (int)math.floor(math.min(tx, math.min(ty, tz))));
                    continue;
                }

                var cell = Volume.GetCell(v);
                var needClear = s < steps ? reqMin : reqClear;
                if (
                    !cell.IsEmpty
                    || cell.Clearance < needClear
                    || !Profile.AllowsArea(cell.AreaId)
                    || (
                        cell.AreaId != refArea
                        && math.abs(Profile.GetAreaCostMultiplier(cell.AreaId) - refAreaMult) > 0.01f
                    )
                )
                {
                    return false;
                }

                s++;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsSafeAirCell(VoxelCell c, byte reqClear) =>
            c.IsEmpty && c.Clearance >= reqClear && Profile.AllowsArea(c.AreaId);
    }

    // Burst parallel Air position integrator.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstAirIntegrateJob : IJobParallelFor
    {
        public float DeltaTime;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<float3> SolvedVelocities;

        public NativeArray<float3> Positions;

        [WriteOnly]
        public NativeArray<float3> Velocities;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                return;
            }

            var vel = SolvedVelocities[index];
            var nextPos = Positions[index] + vel * DeltaTime;
            var nextV = Volume.WorldToVoxel(nextPos);
            if (Volume.IsVoxelInBounds(nextV) && Volume.GetCell(nextV).IsEmpty)
            {
                Positions[index] = nextPos;
                Velocities[index] = vel;
            }
            else
            {
                Velocities[index] = float3.zero;
            }
        }
    }

    // Applies completed confinement escape results directly into Air SoA without a main-thread Complete() barrier.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstAirApplyConfinementEscapeJob : IJob
    {
        public VoxelVolumeReadOnly Volume;
        public float BlendAlpha;

        [ReadOnly]
        public NativeArray<AirConfinementEscapeResult> EscapeResults;

        public NativeArray<float3> Positions;
        public NativeArray<float3> DesiredVelocities;
        public NativeArray<byte> Statuses;

        public void Execute()
        {
            for (var e = 0; e < EscapeResults.Length; e++)
            {
                var res = EscapeResults[e];
                var idx = res.AgentIndex;
                if ((uint)idx >= (uint)Positions.Length)
                {
                    continue;
                }

                if (res.Escaped != 0)
                {
                    var targetWorld = Volume.VoxelCenterToWorld(res.EscapeVoxel);
                    Positions[idx] = math.lerp(Positions[idx], targetWorld, BlendAlpha);
                    Statuses[idx] = (byte)CrowdAgentStatus.EscapingConfinement;
                    DesiredVelocities[idx] = float3.zero;
                }
                else
                {
                    Statuses[idx] = (byte)CrowdAgentStatus.Unreachable;
                    DesiredVelocities[idx] = float3.zero;
                }
            }
        }
    }
}
