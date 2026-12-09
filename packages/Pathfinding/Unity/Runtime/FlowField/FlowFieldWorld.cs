using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.FlowField.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.FlowField
{
    public struct FlowFieldReadOnly
    {
        [ReadOnly]
        public NativeArray<byte> CostField;

        [ReadOnly]
        public NativeArray<uint> IntegrationField;

        [ReadOnly]
        public NativeArray<float3> FlowVectors;

        [ReadOnly]
        public NativeArray<float3> SurfaceNormals;

        [ReadOnly]
        public NativeArray<int> GoalOwners;

        public FlowFieldGridBounds Bounds;
        public LocomotionMode Mode;

        public readonly bool IsCreated => CostField.IsCreated && IntegrationField.IsCreated && FlowVectors.IsCreated;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool IsPassable(float3 worldPosition)
        {
            if (!IsCreated)
            {
                return false;
            }

            var cell = Bounds.WorldToCell(worldPosition);
            if (!Bounds.IsInBounds(cell))
            {
                return false;
            }

            var idx = Bounds.CellToIndex(cell);
            return CostField[idx] != FlowFieldConstants.ImpassableCost
                && IntegrationField[idx] != FlowFieldConstants.UnreachableCost;
        }

        /// <summary>
        /// エージェントが通行不可セルや領域外へ押し出された場合、最寄りの通行可能セルへ向かう脱出方向を返す。
        /// </summary>
        public readonly bool TrySampleEscapeDirection(
            float3 worldPosition,
            out float3 direction,
            int maxSearchRadius = 3
        )
        {
            direction = float3.zero;
            if (!IsCreated || !math.all(math.isfinite(worldPosition)))
            {
                return false;
            }

            var rawCell = Bounds.WorldToCell(worldPosition);
            var clamped = math.clamp(rawCell, int3.zero, Bounds.Dimensions - new int3(1));
            var bestScore = float.MaxValue;
            var found = false;
            var bestCenter = float3.zero;

            var maxR = math.max(0, maxSearchRadius);
            var maxDy = Bounds.Dimensions.y == 1 ? 0 : maxR;
            for (var r = 0; r <= maxR && !found; r++)
            {
                var rY = math.min(r, maxDy);
                for (var dz = -r; dz <= r; dz++)
                {
                    for (var dy = -rY; dy <= rY; dy++)
                    {
                        for (var dx = -r; dx <= r; dx++)
                        {
                            if (math.abs(dx) != r && math.abs(dy) != r && math.abs(dz) != r)
                            {
                                continue;
                            }

                            var c = clamped + new int3(dx, dy, dz);
                            if (!Bounds.IsInBounds(c))
                            {
                                continue;
                            }

                            var idx = Bounds.CellToIndex(c);
                            var integ = IntegrationField[idx];
                            if (
                                CostField[idx] == FlowFieldConstants.ImpassableCost
                                || integ == FlowFieldConstants.UnreachableCost
                            )
                            {
                                continue;
                            }

                            var center = Bounds.CellToWorldCenter(c);
                            var score = math.distancesq(worldPosition, center) + integ * 0.0001f;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestCenter = center;
                                found = true;
                            }
                        }
                    }
                }
            }

            if (!found)
            {
                return false;
            }

            direction = math.normalizesafe(bestCenter - worldPosition, float3.zero);
            return math.lengthsq(direction) > 1e-6f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool TrySampleDirection(float3 worldPosition, out float3 direction, bool interpolate = true)
        {
            if (!IsCreated)
            {
                direction = float3.zero;
                return false;
            }

            var cell = Bounds.WorldToCell(worldPosition);
            if (!Bounds.IsInBounds(cell))
            {
                direction = float3.zero;
                return false;
            }

            var idx = Bounds.CellToIndex(cell);
            if (IntegrationField[idx] == FlowFieldConstants.UnreachableCost)
            {
                direction = float3.zero;
                return false;
            }

            if (IntegrationField[idx] == 0u)
            {
                direction = float3.zero;
                return true;
            }

            var baseDir = FlowVectors[idx];
            if (!interpolate)
            {
                direction = baseDir;
                return true;
            }

            if (Mode == LocomotionMode.Surface)
            {
                var normal = SurfaceNormals[idx];
                // 外角回り込みや内角遷移（床→壁・壁→屋上・壁→天井）時は法線成分を保持するため baseDir を直接返す。
                if (math.abs(math.dot(baseDir, normal)) > 0.1f)
                {
                    direction = baseDir;
                    return true;
                }

                var blended = SampleTrilinear(worldPosition, baseDir, filterByNormal: true, refNormal: normal);
                var tangent = blended - normal * math.dot(blended, normal);
                direction = math.normalizesafe(tangent, baseDir);
                return true;
            }

            if (Mode == LocomotionMode.Ground || Bounds.Dimensions.y == 1)
            {
                direction = SampleBilinearXZ(worldPosition, cell.y, baseDir);
                return true;
            }

            direction = SampleTrilinear(worldPosition, baseDir);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool TrySampleCost(float3 worldPosition, out uint cost)
        {
            if (!IsCreated)
            {
                cost = FlowFieldConstants.UnreachableCost;
                return false;
            }

            var cell = Bounds.WorldToCell(worldPosition);
            if (!Bounds.IsInBounds(cell))
            {
                cost = FlowFieldConstants.UnreachableCost;
                return false;
            }

            cost = IntegrationField[Bounds.CellToIndex(cell)];
            return cost != FlowFieldConstants.UnreachableCost;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool TrySampleSurfaceNormal(float3 worldPosition, out float3 normal)
        {
            if (!IsCreated)
            {
                normal = new float3(0f, 1f, 0f);
                return false;
            }

            var cell = Bounds.WorldToCell(worldPosition);
            if (!Bounds.IsInBounds(cell))
            {
                normal = new float3(0f, 1f, 0f);
                return false;
            }

            normal = SurfaceNormals[Bounds.CellToIndex(cell)];
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool TrySampleGoalIndex(float3 worldPosition, out int goalIndex)
        {
            if (!IsCreated)
            {
                goalIndex = -1;
                return false;
            }

            var cell = Bounds.WorldToCell(worldPosition);
            if (!Bounds.IsInBounds(cell))
            {
                goalIndex = -1;
                return false;
            }

            goalIndex = GoalOwners[Bounds.CellToIndex(cell)];
            return goalIndex >= 0;
        }

        private readonly float3 SampleBilinearXZ(float3 worldPos, int y, float3 fallback)
        {
            var gridPos = (worldPos - Bounds.Origin) * Bounds.InvCellSize - new float3(0.5f);
            var x0 = (int)math.floor(gridPos.x);
            var z0 = (int)math.floor(gridPos.z);
            var tx = math.saturate(gridPos.x - x0);
            var tz = math.saturate(gridPos.z - z0);

            var sum = float3.zero;
            var wSum = 0f;

            AccumulateCell(x0, y, z0, (1f - tx) * (1f - tz), ref sum, ref wSum);
            AccumulateCell(x0 + 1, y, z0, tx * (1f - tz), ref sum, ref wSum);
            AccumulateCell(x0, y, z0 + 1, (1f - tx) * tz, ref sum, ref wSum);
            AccumulateCell(x0 + 1, y, z0 + 1, tx * tz, ref sum, ref wSum);

            return wSum > 1e-4f ? math.normalizesafe(sum, fallback) : fallback;
        }

        private readonly float3 SampleTrilinear(
            float3 worldPos,
            float3 fallback,
            bool filterByNormal = false,
            float3 refNormal = default
        )
        {
            var gridPos = (worldPos - Bounds.Origin) * Bounds.InvCellSize - new float3(0.5f);
            var x0 = (int)math.floor(gridPos.x);
            var y0 = (int)math.floor(gridPos.y);
            var z0 = (int)math.floor(gridPos.z);
            var tx = math.saturate(gridPos.x - x0);
            var ty = math.saturate(gridPos.y - y0);
            var tz = math.saturate(gridPos.z - z0);

            var sum = float3.zero;
            var wSum = 0f;

            for (var dz = 0; dz <= 1; dz++)
            {
                var wz = dz == 0 ? 1f - tz : tz;
                for (var dy = 0; dy <= 1; dy++)
                {
                    var wy = dy == 0 ? 1f - ty : ty;
                    for (var dx = 0; dx <= 1; dx++)
                    {
                        var wx = dx == 0 ? 1f - tx : tx;
                        AccumulateCell(
                            x0 + dx,
                            y0 + dy,
                            z0 + dz,
                            wx * wy * wz,
                            ref sum,
                            ref wSum,
                            filterByNormal,
                            refNormal
                        );
                    }
                }
            }

            return wSum > 1e-4f ? math.normalizesafe(sum, fallback) : fallback;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly void AccumulateCell(
            int x,
            int y,
            int z,
            float weight,
            ref float3 sum,
            ref float wSum,
            bool filterByNormal = false,
            float3 refNormal = default
        )
        {
            if (weight <= 1e-5f)
            {
                return;
            }

            var c = new int3(x, y, z);
            if (!Bounds.IsInBounds(c))
            {
                return;
            }

            var idx = Bounds.CellToIndex(c);
            if (
                CostField[idx] == FlowFieldConstants.ImpassableCost
                || IntegrationField[idx] == FlowFieldConstants.UnreachableCost
            )
            {
                return;
            }

            if (filterByNormal && math.dot(refNormal, SurfaceNormals[idx]) < 0.5f)
            {
                return;
            }

            var v = FlowVectors[idx];
            if (math.lengthsq(v) <= 1e-6f)
            {
                return;
            }

            sum += v * weight;
            wSum += weight;
        }
    }

    public sealed class FlowFieldWorld : IFlowField
    {
        private struct ObstacleEntry
        {
            public uint Generation;
            public bool InUse;
            public ObstacleDescriptor Descriptor;
        }

        private struct AreaVolumeEntry
        {
            public uint Generation;
            public bool InUse;
            public AreaVolumeDescriptor Descriptor;
        }

        private readonly VoxelVolumeData? _volume;
        private readonly bool _ownsVolume;
        private readonly int3 _volumeMinVoxel;
        private readonly AgentProfile _profile;
        private readonly FlowFieldSettings _settings;

        private NativeArray<byte> _baseCostField;
        private NativeArray<byte> _costField;
        private NativeArray<uint> _integrationField;
        private NativeArray<float3> _flowVectors;
        private NativeArray<float3> _surfaceNormals;
        private NativeArray<byte> _surfaceMasks;
        private NativeArray<int> _goalOwners;

        // Reusable Dial's Algorithm circular bucket buffers.
        private NativeArray<int> _bucketHeads;
        private NativeArray<int> _cellBucket;
        private NativeArray<int> _prevInBucket;
        private NativeArray<int> _nextInBucket;

        private NativeList<int3> _goalCells;
        private NativeList<float3> _goalWorldPositions;
        private NativeList<PreparedObstacle> _activeObstacles;
        private NativeList<PreparedAreaVolume> _activeAreaVolumes;

        private ObstacleEntry[] _obstacleSlots = new ObstacleEntry[16];
        private readonly Queue<int> _freeObstacleSlots = new();
        private AreaVolumeEntry[] _areaVolumeSlots = new AreaVolumeEntry[16];
        private readonly Queue<int> _freeAreaVolumeSlots = new();
        private uint _nextGeneration = 1u;

        private bool _baseCostDirty;
        private bool _costDirty;
        private bool _integrationDirty;
        private bool _flowDirty;
        private JobHandle _pendingHandle;
        private bool _hasPendingHandle;
        private bool _disposed;

        internal bool IsDisposed => _disposed;
        internal NativeArray<float3> GoalPositionsArray => _goalWorldPositions.AsArray();
        internal NativeArray<int> GoalOwnersArray => _goalOwners;

        public FlowFieldGridBounds Bounds { get; }
        public AgentProfile Profile => _profile;
        public FlowFieldSettings Settings => _settings;
        public LocomotionMode Mode => _profile.Mode;
        public uint Version { get; private set; }
        public int CostRebuildCount { get; private set; }
        public int IntegrationRebuildCount { get; private set; }
        public int FlowRebuildCount { get; private set; }
        public bool IsDirty => _baseCostDirty || _costDirty || _integrationDirty || _flowDirty;
        public int GoalCount => _goalWorldPositions.IsCreated ? _goalWorldPositions.Length : 0;

        public float3 GoalWorld =>
            _goalWorldPositions.IsCreated && _goalWorldPositions.Length > 0 ? _goalWorldPositions[0] : float3.zero;

        NavVec3 IFlowField.GoalWorld => GoalWorld.ToNavVec3();

        public int CoveredVoxelCount
        {
            get
            {
                if (_disposed || !_integrationField.IsCreated)
                {
                    return 0;
                }

                CompletePending();
                var count = 0;
                for (var i = 0; i < _integrationField.Length; i++)
                {
                    if (_integrationField[i] != FlowFieldConstants.UnreachableCost)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public FlowFieldWorld(NavigationVolumeAsset asset, in AgentProfile profile, FlowFieldSettings? settings = null)
            : this(
                asset != null ? asset.CreateRuntimeVolume() : throw new ArgumentNullException(nameof(asset)),
                ownsVolume: true,
                in profile,
                settings
            ) { }

        internal FlowFieldWorld(VoxelVolumeData volume, in AgentProfile profile, FlowFieldSettings? settings = null)
            : this(volume ?? throw new ArgumentNullException(nameof(volume)), ownsVolume: false, in profile, settings)
        { }

        public FlowFieldWorld(
            float3 origin,
            int3 dimensions,
            float cellSize,
            in AgentProfile profile,
            FlowFieldSettings? settings = null
        )
        {
            _volume = null;
            _ownsVolume = false;
            _volumeMinVoxel = int3.zero;
            _profile = profile;
            _settings = (settings ?? FlowFieldSettings.Default).Sanitize();
            Bounds = new FlowFieldGridBounds(origin, dimensions, cellSize);

            try
            {
                AllocateBuffers();
                for (var i = 0; i < Bounds.CellCount; i++)
                {
                    _baseCostField[i] = FlowFieldConstants.BaseCost;
                    _costField[i] = FlowFieldConstants.BaseCost;
                    _surfaceNormals[i] = new float3(0f, 1f, 0f);
                    _surfaceMasks[i] = profile.Mode == LocomotionMode.Air ? (byte)0 : VoxelCell.SurfaceNegY;
                }
            }
            catch
            {
                Dispose();
                throw;
            }

            _baseCostDirty = false;
            _costDirty = false;
            _integrationDirty = true;
            _flowDirty = true;
        }

        private FlowFieldWorld(
            VoxelVolumeData volume,
            bool ownsVolume,
            in AgentProfile profile,
            FlowFieldSettings? settings
        )
        {
            _volume = volume;
            _ownsVolume = ownsVolume;
            _profile = profile;
            _settings = (settings ?? FlowFieldSettings.Default).Sanitize();

            try
            {
                var minVoxel = volume.MinChunk * VoxelGridCoord.ChunkSize;
                var maxVoxelExclusive = (volume.MaxChunk + new int3(1)) * VoxelGridCoord.ChunkSize;
                var dims = maxVoxelExclusive - minVoxel;
                _volumeMinVoxel = minVoxel;
                var gridOrigin = volume.Origin + (float3)minVoxel * volume.VoxelSize;

                Bounds = new FlowFieldGridBounds(gridOrigin, dims, volume.VoxelSize);
                AllocateBuffers();
            }
            catch
            {
                Dispose();
                throw;
            }

            _baseCostDirty = true;
            _costDirty = true;
            _integrationDirty = true;
            _flowDirty = true;
        }

        private void AllocateBuffers()
        {
            var cellCount = Bounds.CellCount;
            _baseCostField = new NativeArray<byte>(cellCount, Allocator.Persistent);
            _costField = new NativeArray<byte>(cellCount, Allocator.Persistent);
            _integrationField = new NativeArray<uint>(cellCount, Allocator.Persistent);
            _flowVectors = new NativeArray<float3>(cellCount, Allocator.Persistent);
            _surfaceNormals = new NativeArray<float3>(cellCount, Allocator.Persistent);
            _surfaceMasks = new NativeArray<byte>(cellCount, Allocator.Persistent);
            _goalOwners = new NativeArray<int>(cellCount, Allocator.Persistent);

            for (var i = 0; i < cellCount; i++)
            {
                _integrationField[i] = FlowFieldConstants.UnreachableCost;
                _goalOwners[i] = -1;
            }

            _bucketHeads = new NativeArray<int>(FlowFieldConstants.DialBucketCount, Allocator.Persistent);
            _cellBucket = new NativeArray<int>(cellCount, Allocator.Persistent);
            _prevInBucket = new NativeArray<int>(cellCount, Allocator.Persistent);
            _nextInBucket = new NativeArray<int>(cellCount, Allocator.Persistent);

            _goalCells = new NativeList<int3>(8, Allocator.Persistent);
            _goalWorldPositions = new NativeList<float3>(8, Allocator.Persistent);
            _activeObstacles = new NativeList<PreparedObstacle>(16, Allocator.Persistent);
            _activeAreaVolumes = new NativeList<PreparedAreaVolume>(16, Allocator.Persistent);
        }

        public void SetGoal(float3 worldGoal)
        {
            ThrowIfDisposed();
            if (!math.all(math.isfinite(worldGoal)))
            {
                throw new ArgumentException("Goal position must be finite.", nameof(worldGoal));
            }

            CompletePending();

            var cell = math.clamp(Bounds.WorldToCell(worldGoal), int3.zero, Bounds.Dimensions - new int3(1));
            if (_goalCells.Length == 1 && _goalCells[0].Equals(cell))
            {
                _goalWorldPositions[0] = worldGoal;
                return;
            }

            _goalCells.Clear();
            _goalWorldPositions.Clear();
            _goalCells.Add(cell);
            _goalWorldPositions.Add(worldGoal);
            _integrationDirty = true;
            _flowDirty = true;
        }

        public void SetGoals(ReadOnlySpan<float3> worldGoals)
        {
            ThrowIfDisposed();
            CompletePending();

            var validCount = 0;
            for (var i = 0; i < worldGoals.Length; i++)
            {
                if (math.all(math.isfinite(worldGoals[i])))
                {
                    validCount++;
                }
            }

            var changed = validCount != _goalCells.Length;
            if (!changed)
            {
                var idx = 0;
                for (var i = 0; i < worldGoals.Length; i++)
                {
                    if (!math.all(math.isfinite(worldGoals[i])))
                    {
                        continue;
                    }

                    var cell = math.clamp(
                        Bounds.WorldToCell(worldGoals[i]),
                        int3.zero,
                        Bounds.Dimensions - new int3(1)
                    );
                    if (!_goalCells[idx].Equals(cell))
                    {
                        changed = true;
                        break;
                    }

                    idx++;
                }
            }

            if (!changed)
            {
                var idx = 0;
                for (var i = 0; i < worldGoals.Length; i++)
                {
                    if (!math.all(math.isfinite(worldGoals[i])))
                    {
                        continue;
                    }

                    _goalWorldPositions[idx++] = worldGoals[i];
                }

                return;
            }

            _goalCells.Clear();
            _goalWorldPositions.Clear();
            for (var i = 0; i < worldGoals.Length; i++)
            {
                if (!math.all(math.isfinite(worldGoals[i])))
                {
                    continue;
                }

                var cell = math.clamp(Bounds.WorldToCell(worldGoals[i]), int3.zero, Bounds.Dimensions - new int3(1));
                _goalCells.Add(cell);
                _goalWorldPositions.Add(worldGoals[i]);
            }

            _integrationDirty = true;
            _flowDirty = true;
        }

        public void ClearGoals()
        {
            ThrowIfDisposed();
            CompletePending();

            if (_goalCells.Length == 0 && _goalWorldPositions.Length == 0)
            {
                return;
            }

            _goalCells.Clear();
            _goalWorldPositions.Clear();
            _integrationDirty = true;
            _flowDirty = true;
        }

        public void SetCellCost(int3 cell, byte cost)
        {
            ThrowIfDisposed();
            CompletePending();
            if (!Bounds.IsInBounds(cell))
            {
                return;
            }

            var idx = Bounds.CellToIndex(cell);
            var sanitized = cost == 0 ? FlowFieldConstants.BaseCost : cost;
            if (_baseCostField[idx] == sanitized)
            {
                return;
            }

            _baseCostField[idx] = sanitized;
            _costDirty = true;
            _integrationDirty = true;
            _flowDirty = true;
        }

        public void SetCostBox(int3 minCell, int3 maxCellInclusive, byte cost)
        {
            ThrowIfDisposed();
            CompletePending();

            var min = math.max(int3.zero, minCell);
            var max = math.min(Bounds.Dimensions - new int3(1), maxCellInclusive);
            var sanitized = cost == 0 ? FlowFieldConstants.BaseCost : cost;
            var changed = false;

            for (var y = min.y; y <= max.y; y++)
            {
                for (var z = min.z; z <= max.z; z++)
                {
                    for (var x = min.x; x <= max.x; x++)
                    {
                        var idx = Bounds.CellToIndex(new int3(x, y, z));
                        if (_baseCostField[idx] != sanitized)
                        {
                            _baseCostField[idx] = sanitized;
                            changed = true;
                        }
                    }
                }
            }

            if (changed)
            {
                _costDirty = true;
                _integrationDirty = true;
                _flowDirty = true;
            }
        }

        public void BuildFromHeights(NativeArray<float> heights)
        {
            ThrowIfDisposed();
            if (!heights.IsCreated || heights.Length != Bounds.CellCount)
            {
                throw new ArgumentException(
                    $"Heights array length must match grid cell count ({Bounds.CellCount}).",
                    nameof(heights)
                );
            }

            CompletePending();
            var job = new BuildCostFieldFromHeightsJob
            {
                Heights = heights,
                Bounds = Bounds,
                MaxSlopeRatio = math.tan(math.radians(_profile.MaxSlopeAngleDegrees)),
                BaseCostField = _baseCostField,
                SurfaceNormals = _surfaceNormals,
                SurfaceMasks = _surfaceMasks,
            };
            job.Schedule(Bounds.CellCount, 64).Complete();

            _baseCostDirty = false;
            _costDirty = true;
            _integrationDirty = true;
            _flowDirty = true;
        }

        public void MarkVolumeDirty()
        {
            ThrowIfDisposed();
            if (_volume is not null)
            {
                _baseCostDirty = true;
                _costDirty = true;
                _integrationDirty = true;
                _flowDirty = true;
            }
        }

        public ObstacleHandle AddObstacle(in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            CompletePending();
            var idx = AllocateObstacleSlot();
            var gen = AllocateGeneration();
            _obstacleSlots[idx] = new ObstacleEntry
            {
                Generation = gen,
                InUse = true,
                Descriptor = descriptor,
            };
            MarkCostDirty();
            return new ObstacleHandle(idx, gen);
        }

        public void UpdateObstacle(ObstacleHandle handle, in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            CompletePending();
            if (!IsValidObstacle(handle))
            {
                return;
            }

            _obstacleSlots[handle._index].Descriptor = descriptor;
            MarkCostDirty();
        }

        public void RemoveObstacle(ObstacleHandle handle)
        {
            ThrowIfDisposed();
            CompletePending();
            if (!IsValidObstacle(handle))
            {
                return;
            }

            _obstacleSlots[handle._index].InUse = false;
            _freeObstacleSlots.Enqueue(handle._index);
            MarkCostDirty();
        }

        public AreaVolumeHandle AddAreaVolume(in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            CompletePending();
            var idx = AllocateAreaVolumeSlot();
            var gen = AllocateGeneration();
            _areaVolumeSlots[idx] = new AreaVolumeEntry
            {
                Generation = gen,
                InUse = true,
                Descriptor = descriptor,
            };
            MarkCostDirty();
            return new AreaVolumeHandle(idx, gen);
        }

        public void UpdateAreaVolume(AreaVolumeHandle handle, in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            CompletePending();
            if (!IsValidAreaVolume(handle))
            {
                return;
            }

            _areaVolumeSlots[handle._index].Descriptor = descriptor;
            MarkCostDirty();
        }

        public void RemoveAreaVolume(AreaVolumeHandle handle)
        {
            ThrowIfDisposed();
            CompletePending();
            if (!IsValidAreaVolume(handle))
            {
                return;
            }

            _areaVolumeSlots[handle._index].InUse = false;
            _freeAreaVolumeSlots.Enqueue(handle._index);
            MarkCostDirty();
        }

        public JobHandle ScheduleRebuild(JobHandle dependency = default)
        {
            ThrowIfDisposed();

            if (!IsDirty)
            {
                return _hasPendingHandle ? JobHandle.CombineDependencies(dependency, _pendingHandle) : dependency;
            }

            var handle = _hasPendingHandle ? JobHandle.CombineDependencies(dependency, _pendingHandle) : dependency;
            var cellCount = Bounds.CellCount;

            if (_baseCostDirty && _volume is not null)
            {
                var baseJob = new BuildCostFieldFromVolumeJob
                {
                    Volume = _volume.AsReadOnly(),
                    Bounds = Bounds,
                    VolumeMinVoxel = _volumeMinVoxel,
                    Profile = _profile,
                    BaseCostField = _baseCostField,
                    SurfaceNormals = _surfaceNormals,
                    SurfaceMasks = _surfaceMasks,
                };
                handle = baseJob.Schedule(cellCount, 64, handle);
                _baseCostDirty = false;
                _costDirty = true;
            }

            if (_costDirty)
            {
                SyncDynamicModifierLists();
                var modJob = new ApplyDynamicCostModifiersJob
                {
                    BaseCostField = _baseCostField,
                    Obstacles = _activeObstacles.AsArray(),
                    AreaVolumes = _activeAreaVolumes.AsArray(),
                    Bounds = Bounds,
                    Profile = _profile,
                    CostField = _costField,
                };
                handle = modJob.Schedule(cellCount, 64, handle);
                _costDirty = false;
                _integrationDirty = true;
                CostRebuildCount++;
            }

            if (_integrationDirty)
            {
                var maxStep = TraversalRules.ComputeMaxStepVoxels(in _profile, Bounds.CellSize);
                var maxDrop = TraversalRules.ComputeMaxDropVoxels(in _profile, Bounds.CellSize);
                var minDot = math.cos(math.radians(_profile.MaxSurfaceAngleDeltaDegrees)) - 1e-3f;

                var dialJob = new DialIntegrationFieldJob
                {
                    CostField = _costField,
                    SurfaceNormals = _surfaceNormals,
                    SurfaceMasks = _surfaceMasks,
                    Goals = _goalCells.AsArray(),
                    Bounds = Bounds,
                    Profile = _profile,
                    MaxStepVoxels = maxStep,
                    MaxDropVoxels = maxDrop,
                    MinSurfaceNormalDot = minDot,
                    VerticalCostMultiplier = _profile.VerticalCostMultiplier,
                    IntegrationField = _integrationField,
                    GoalOwners = _goalOwners,
                    BucketHeads = _bucketHeads,
                    CellBucket = _cellBucket,
                    PrevInBucket = _prevInBucket,
                    NextInBucket = _nextInBucket,
                };
                handle = dialJob.Schedule(handle);
                _integrationDirty = false;
                _flowDirty = true;
                IntegrationRebuildCount++;
            }

            if (_flowDirty)
            {
                var maxStep = TraversalRules.ComputeMaxStepVoxels(in _profile, Bounds.CellSize);
                var maxDrop = TraversalRules.ComputeMaxDropVoxels(in _profile, Bounds.CellSize);
                var minDot = math.cos(math.radians(_profile.MaxSurfaceAngleDeltaDegrees)) - 1e-3f;

                var flowJob = new BuildFlowVectorsJob
                {
                    CostField = _costField,
                    IntegrationField = _integrationField,
                    SurfaceNormals = _surfaceNormals,
                    SurfaceMasks = _surfaceMasks,
                    Bounds = Bounds,
                    Mode = _profile.Mode,
                    MaxStepVoxels = maxStep,
                    MaxDropVoxels = maxDrop,
                    MinSurfaceNormalDot = minDot,
                    FlowVectors = _flowVectors,
                };
                handle = flowJob.Schedule(cellCount, 64, handle);
                _flowDirty = false;
                FlowRebuildCount++;
                Version++;
            }

            _pendingHandle = handle;
            _hasPendingHandle = true;
            return handle;
        }

        public void Rebuild()
        {
            if (!IsDirty && !_hasPendingHandle)
            {
                return;
            }

            ScheduleRebuild().Complete();
            _hasPendingHandle = false;
        }

        public void CompletePending()
        {
            if (_hasPendingHandle)
            {
                _pendingHandle.Complete();
                _hasPendingHandle = false;
            }
        }

        public FlowFieldReadOnly AsReadOnly()
        {
            ThrowIfDisposed();
            return new FlowFieldReadOnly
            {
                CostField = _costField,
                IntegrationField = _integrationField,
                FlowVectors = _flowVectors,
                SurfaceNormals = _surfaceNormals,
                GoalOwners = _goalOwners,
                Bounds = Bounds,
                Mode = _profile.Mode,
            };
        }

        public byte GetCellCost(int3 cell)
        {
            ThrowIfDisposed();
            CompletePending();
            return Bounds.IsInBounds(cell) ? _costField[Bounds.CellToIndex(cell)] : FlowFieldConstants.ImpassableCost;
        }

        bool IFlowField.TrySampleDirection(NavVec3 worldPosition, out NavVec3 direction)
        {
            if (TrySampleDirection(worldPosition.ToFloat3(), out var dir, _settings.UseInterpolation))
            {
                direction = dir.ToNavVec3();
                return true;
            }

            direction = NavVec3.Zero;
            return false;
        }

        bool IFlowField.TrySampleCost(NavVec3 worldPosition, out float cost)
        {
            if (TrySampleCost(worldPosition.ToFloat3(), out var rawCost))
            {
                cost = rawCost / (float)FlowFieldConstants.StraightCostScale;
                return true;
            }

            cost = float.MaxValue;
            return false;
        }

        public bool TrySampleDirection(float3 worldPosition, out float3 direction, bool? interpolate = null)
        {
            if (_disposed)
            {
                direction = float3.zero;
                return false;
            }

            CompletePending();
            return AsReadOnly()
                .TrySampleDirection(worldPosition, out direction, interpolate ?? _settings.UseInterpolation);
        }

        public bool TrySampleCost(float3 worldPosition, out uint cost)
        {
            if (_disposed)
            {
                cost = FlowFieldConstants.UnreachableCost;
                return false;
            }

            CompletePending();
            return AsReadOnly().TrySampleCost(worldPosition, out cost);
        }

        public bool TrySampleSurfaceNormal(float3 worldPosition, out float3 normal)
        {
            if (_disposed)
            {
                normal = new float3(0f, 1f, 0f);
                return false;
            }

            CompletePending();
            return AsReadOnly().TrySampleSurfaceNormal(worldPosition, out normal);
        }

        public bool TrySampleGoalIndex(float3 worldPosition, out int goalIndex)
        {
            if (_disposed)
            {
                goalIndex = -1;
                return false;
            }

            CompletePending();
            return AsReadOnly().TrySampleGoalIndex(worldPosition, out goalIndex);
        }

        private void MarkCostDirty()
        {
            _costDirty = true;
            _integrationDirty = true;
            _flowDirty = true;
        }

        private void SyncDynamicModifierLists()
        {
            _activeObstacles.Clear();
            for (var i = 0; i < _obstacleSlots.Length; i++)
            {
                if (
                    _obstacleSlots[i].InUse
                    && PreparedObstacle.TryCreate(in _obstacleSlots[i].Descriptor, out var prepared)
                )
                {
                    _activeObstacles.Add(prepared);
                }
            }

            _activeAreaVolumes.Clear();
            for (var i = 0; i < _areaVolumeSlots.Length; i++)
            {
                if (
                    _areaVolumeSlots[i].InUse
                    && PreparedAreaVolume.TryCreate(in _areaVolumeSlots[i].Descriptor, out var prepared)
                )
                {
                    _activeAreaVolumes.Add(prepared);
                }
            }
        }

        private uint AllocateGeneration()
        {
            var gen = _nextGeneration++;
            if (_nextGeneration == 0u)
            {
                _nextGeneration = 1u;
            }

            return gen;
        }

        private int AllocateObstacleSlot()
        {
            if (_freeObstacleSlots.Count > 0)
            {
                return _freeObstacleSlots.Dequeue();
            }

            for (var i = 0; i < _obstacleSlots.Length; i++)
            {
                if (!_obstacleSlots[i].InUse)
                {
                    return i;
                }
            }

            var oldLen = _obstacleSlots.Length;
            Array.Resize(ref _obstacleSlots, oldLen * 2);
            return oldLen;
        }

        private int AllocateAreaVolumeSlot()
        {
            if (_freeAreaVolumeSlots.Count > 0)
            {
                return _freeAreaVolumeSlots.Dequeue();
            }

            for (var i = 0; i < _areaVolumeSlots.Length; i++)
            {
                if (!_areaVolumeSlots[i].InUse)
                {
                    return i;
                }
            }

            var oldLen = _areaVolumeSlots.Length;
            Array.Resize(ref _areaVolumeSlots, oldLen * 2);
            return oldLen;
        }

        private bool IsValidObstacle(ObstacleHandle handle) =>
            handle.IsValid
            && (uint)handle._index < (uint)_obstacleSlots.Length
            && _obstacleSlots[handle._index].InUse
            && _obstacleSlots[handle._index].Generation == handle._generation;

        private bool IsValidAreaVolume(AreaVolumeHandle handle) =>
            handle.IsValid
            && (uint)handle._index < (uint)_areaVolumeSlots.Length
            && _areaVolumeSlots[handle._index].InUse
            && _areaVolumeSlots[handle._index].Generation == handle._generation;

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(FlowFieldWorld));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                CompletePending();
            }
            finally
            {
                _disposed = true;
                FlowFieldWorldRegistry.UnregisterByInstance(this);

                if (_baseCostField.IsCreated)
                {
                    _baseCostField.Dispose();
                }

                if (_costField.IsCreated)
                {
                    _costField.Dispose();
                }

                if (_integrationField.IsCreated)
                {
                    _integrationField.Dispose();
                }

                if (_flowVectors.IsCreated)
                {
                    _flowVectors.Dispose();
                }

                if (_surfaceNormals.IsCreated)
                {
                    _surfaceNormals.Dispose();
                }

                if (_surfaceMasks.IsCreated)
                {
                    _surfaceMasks.Dispose();
                }

                if (_goalOwners.IsCreated)
                {
                    _goalOwners.Dispose();
                }

                if (_bucketHeads.IsCreated)
                {
                    _bucketHeads.Dispose();
                }

                if (_cellBucket.IsCreated)
                {
                    _cellBucket.Dispose();
                }

                if (_prevInBucket.IsCreated)
                {
                    _prevInBucket.Dispose();
                }

                if (_nextInBucket.IsCreated)
                {
                    _nextInBucket.Dispose();
                }

                if (_goalCells.IsCreated)
                {
                    _goalCells.Dispose();
                }

                if (_goalWorldPositions.IsCreated)
                {
                    _goalWorldPositions.Dispose();
                }

                if (_activeObstacles.IsCreated)
                {
                    _activeObstacles.Dispose();
                }

                if (_activeAreaVolumes.IsCreated)
                {
                    _activeAreaVolumes.Dispose();
                }

                if (_ownsVolume)
                {
                    _volume?.Dispose();
                }
            }
        }
    }
}
