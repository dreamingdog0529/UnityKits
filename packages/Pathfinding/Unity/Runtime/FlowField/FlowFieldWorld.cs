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
    public enum FlowFieldGoalResolutionKind
    {
        None = 0,
        Exact = 1,
        NearestReachable = 2,
    }

    public readonly struct FlowFieldGoalResolution
    {
        public FlowFieldGoalResolutionKind Kind { get; }
        public float3 RequestedGoal { get; }
        public float3 PrimaryResolvedGoal { get; }
        public int ResolvedGoalCount { get; }

        public bool IsSuccess => Kind != FlowFieldGoalResolutionKind.None;
        public bool IsNearestFallback => Kind == FlowFieldGoalResolutionKind.NearestReachable;

        public FlowFieldGoalResolution(
            FlowFieldGoalResolutionKind kind,
            float3 requestedGoal,
            float3 primaryResolvedGoal,
            int resolvedGoalCount
        )
        {
            Kind = kind;
            RequestedGoal = requestedGoal;
            PrimaryResolvedGoal = primaryResolvedGoal;
            ResolvedGoalCount = resolvedGoalCount;
        }

        public static FlowFieldGoalResolution Unresolved(float3 requestedGoal) =>
            new(FlowFieldGoalResolutionKind.None, requestedGoal, float3.zero, 0);
    }

    public struct FlowFieldReadOnly
    {
        private const float VerticalTransitionFlowThreshold = 0.1f;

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
                if (math.abs(math.dot(baseDir, normal)) > VerticalTransitionFlowThreshold)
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
                if (
                    Mode == LocomotionMode.Ground
                    && Bounds.Dimensions.y > 1
                    && math.abs(baseDir.y) > VerticalTransitionFlowThreshold
                )
                {
                    direction = baseDir;
                    return true;
                }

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
        public const int DefaultGoalSnapHorizontalRadius = 3;
        private const int GroundDefaultGoalSnapVerticalRadius = 1;
        private const int PreferredVerticalSnapRadius = 1;
        private const int FallbackVerticalSnapRadius = 2;
        private const int AgentStartSnapRadius = 3;
        private const int DefaultParallelBatchSize = 64;
        private const float SurfaceNormalDotEpsilon = 1e-3f;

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

        private NativeArray<int> _bfsVisitedGeneration;
        private NativeArray<byte> _bfsBidirectionalCovered;
        private NativeArray<uint> _bfsQueue;
        private NativeList<int3> _bfsStartCells;
        private NativeHashSet<int> _bfsStartCellSet;
        private NativeList<int3> _bfsUnreachableStartCells;
        private NativeList<int3> _bfsResolvedGoalCells;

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
        internal NativeArray<byte> SurfaceMasksArray => _surfaceMasks;
        internal int MaxStepVoxels => TraversalRules.ComputeMaxStepVoxels(in _profile, Bounds.CellSize);
        internal int MaxDropVoxels => TraversalRules.ComputeMaxDropVoxels(in _profile, Bounds.CellSize);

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

        public float3 GetGoalWorld(int index)
        {
            ThrowIfDisposed();
            CompletePending();
            if ((uint)index >= (uint)_goalWorldPositions.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _goalWorldPositions[index];
        }

        public FlowFieldGoalResolution SetGoalOrNearestReachable(
            float3 requestedGoal,
            ReadOnlySpan<float3> agentPositions,
            int exactSnapHorizontalRadius = DefaultGoalSnapHorizontalRadius,
            int exactSnapVerticalRadius = -1
        )
        {
            ThrowIfDisposed();
            if (!math.all(math.isfinite(requestedGoal)))
            {
                throw new ArgumentException("Goal position must be finite.", nameof(requestedGoal));
            }

            CompletePending();

            var requestedCell = Bounds.WorldToCell(requestedGoal);
            if (!Bounds.IsInBounds(requestedCell))
            {
                return FlowFieldGoalResolution.Unresolved(requestedGoal);
            }

            EnsureCostFieldUpToDate();
            EnsureReachabilityListBuffers();

            _bfsStartCells.Clear();
            CollectUniqueStartCells(agentPositions, _bfsStartCells);
            if (_bfsStartCells.Length == 0)
            {
                return FlowFieldGoalResolution.Unresolved(requestedGoal);
            }

            var horizRadius = math.max(0, exactSnapHorizontalRadius);
            var exactFound = TryFindLayerPreservingPassableCell(
                requestedGoal,
                horizRadius,
                exactSnapVerticalRadius,
                out var exactCell
            );

            _bfsUnreachableStartCells.Clear();
            _bfsResolvedGoalCells.Clear();

            if (exactFound)
            {
                var exactWorld = Bounds.CellToWorldCenter(exactCell);
                SetGoal(exactWorld);
                EnsureIntegrationFieldUpToDate();

                var anyReachable = false;
                for (var i = 0; i < _bfsStartCells.Length; i++)
                {
                    var startCell = _bfsStartCells[i];
                    var startIdx = Bounds.CellToIndex(startCell);
                    if (_integrationField[startIdx] == FlowFieldConstants.UnreachableCost)
                    {
                        _bfsUnreachableStartCells.Add(startCell);
                    }
                    else
                    {
                        anyReachable = true;
                    }
                }

                if (_bfsUnreachableStartCells.Length == 0)
                {
                    Rebuild();
                    return new FlowFieldGoalResolution(FlowFieldGoalResolutionKind.Exact, requestedGoal, exactWorld, 1);
                }

                if (anyReachable)
                {
                    _bfsResolvedGoalCells.Add(exactCell);
                }
            }
            else
            {
                for (var i = 0; i < _bfsStartCells.Length; i++)
                {
                    _bfsUnreachableStartCells.Add(_bfsStartCells[i]);
                }
            }

            EnsureBfsGridBuffers();
            var maxStep = MaxStepVoxels;
            var maxDrop = MaxDropVoxels;
            var minDot = math.cos(math.radians(_profile.MaxSurfaceAngleDeltaDegrees)) - SurfaceNormalDotEpsilon;

            var resolveJob = new ResolveNearestReachableGoalsJob
            {
                CostField = _costField,
                SurfaceNormals = _surfaceNormals,
                SurfaceMasks = _surfaceMasks,
                UnreachableStartCells = _bfsUnreachableStartCells.AsArray(),
                Bounds = Bounds,
                Mode = _profile.Mode,
                MaxStepVoxels = maxStep,
                MaxDropVoxels = maxDrop,
                MinSurfaceNormalDot = minDot,
                RequestedGoal = requestedGoal,
                VisitedGeneration = _bfsVisitedGeneration,
                BidirectionalCovered = _bfsBidirectionalCovered,
                Queue = _bfsQueue,
                OutGoalCells = _bfsResolvedGoalCells,
            };
            resolveJob.Schedule().Complete();

            if (_bfsResolvedGoalCells.Length == 0)
            {
                return FlowFieldGoalResolution.Unresolved(requestedGoal);
            }

            var primarySlot = 0;
            var primaryGoal = Bounds.CellToWorldCenter(_bfsResolvedGoalCells[0]);
            var primaryIdx = Bounds.CellToIndex(_bfsResolvedGoalCells[0]);
            var primaryDistSq = math.distancesq(primaryGoal, requestedGoal);

            for (var i = 1; i < _bfsResolvedGoalCells.Length; i++)
            {
                var cell = _bfsResolvedGoalCells[i];
                var worldPos = Bounds.CellToWorldCenter(cell);
                var idx = Bounds.CellToIndex(cell);
                var distSq = math.distancesq(worldPos, requestedGoal);
                if (distSq < primaryDistSq || (distSq == primaryDistSq && idx < primaryIdx))
                {
                    primarySlot = i;
                    primaryDistSq = distSq;
                    primaryIdx = idx;
                    primaryGoal = worldPos;
                }
            }

            _goalCells.Clear();
            _goalWorldPositions.Clear();
            _goalCells.Add(_bfsResolvedGoalCells[primarySlot]);
            _goalWorldPositions.Add(primaryGoal);
            for (var i = 0; i < _bfsResolvedGoalCells.Length; i++)
            {
                if (i == primarySlot)
                {
                    continue;
                }

                var cell = _bfsResolvedGoalCells[i];
                _goalCells.Add(cell);
                _goalWorldPositions.Add(Bounds.CellToWorldCenter(cell));
            }

            _integrationDirty = true;
            _flowDirty = true;
            Rebuild();

            return new FlowFieldGoalResolution(
                FlowFieldGoalResolutionKind.NearestReachable,
                requestedGoal,
                primaryGoal,
                _goalCells.Length
            );
        }

        private void EnsureCostFieldUpToDate()
        {
            if (!_baseCostDirty && !_costDirty)
            {
                return;
            }

            ScheduleCostFieldUpdate(default).Complete();
        }

        private void EnsureIntegrationFieldUpToDate()
        {
            if (!_baseCostDirty && !_costDirty && !_integrationDirty)
            {
                return;
            }

            var handle = ScheduleCostFieldUpdate(default);
            handle = ScheduleIntegrationUpdate(handle);
            handle.Complete();
        }

        private void EnsureReachabilityListBuffers()
        {
            if (!_bfsStartCells.IsCreated)
            {
                _bfsStartCells = new NativeList<int3>(16, Allocator.Persistent);
            }

            if (!_bfsStartCellSet.IsCreated)
            {
                _bfsStartCellSet = new NativeHashSet<int>(16, Allocator.Persistent);
            }

            if (!_bfsUnreachableStartCells.IsCreated)
            {
                _bfsUnreachableStartCells = new NativeList<int3>(16, Allocator.Persistent);
            }

            if (!_bfsResolvedGoalCells.IsCreated)
            {
                _bfsResolvedGoalCells = new NativeList<int3>(8, Allocator.Persistent);
            }
        }

        private void EnsureBfsGridBuffers()
        {
            var cellCount = Bounds.CellCount;
            if (!_bfsVisitedGeneration.IsCreated)
            {
                _bfsVisitedGeneration = new NativeArray<int>(cellCount, Allocator.Persistent);
            }

            if (!_bfsBidirectionalCovered.IsCreated)
            {
                _bfsBidirectionalCovered = new NativeArray<byte>(cellCount, Allocator.Persistent);
            }

            if (!_bfsQueue.IsCreated)
            {
                _bfsQueue = new NativeArray<uint>(cellCount, Allocator.Persistent);
            }
        }

        private void CollectUniqueStartCells(ReadOnlySpan<float3> agentPositions, NativeList<int3> output)
        {
            _bfsStartCellSet.Clear();
            var startVertRadius =
                _profile.Mode == LocomotionMode.Ground ? GroundDefaultGoalSnapVerticalRadius : AgentStartSnapRadius;

            for (var i = 0; i < agentPositions.Length; i++)
            {
                var pos = agentPositions[i];
                if (!math.all(math.isfinite(pos)))
                {
                    continue;
                }

                if (!TryFindNearestPassableWithinLimits(pos, AgentStartSnapRadius, startVertRadius, out var cell))
                {
                    continue;
                }

                if (_bfsStartCellSet.Add(Bounds.CellToIndex(cell)))
                {
                    output.Add(cell);
                }
            }
        }

        private bool TryFindLayerPreservingPassableCell(
            float3 worldPos,
            int maxHorizontalRadius,
            int explicitVerticalRadius,
            out int3 passableCell
        )
        {
            if (explicitVerticalRadius >= 0)
            {
                return TryFindNearestPassableWithinLimits(
                    worldPos,
                    maxHorizontalRadius,
                    explicitVerticalRadius,
                    out passableCell
                );
            }

            if (_profile.Mode == LocomotionMode.Ground)
            {
                return TryFindNearestPassableWithinLimits(
                    worldPos,
                    maxHorizontalRadius,
                    GroundDefaultGoalSnapVerticalRadius,
                    out passableCell
                );
            }

            if (
                TryFindNearestPassableWithinLimits(
                    worldPos,
                    maxHorizontalRadius,
                    PreferredVerticalSnapRadius,
                    out passableCell
                )
            )
            {
                return true;
            }

            return TryFindNearestPassableWithinLimits(
                worldPos,
                maxHorizontalRadius,
                FallbackVerticalSnapRadius,
                out passableCell
            );
        }

        private bool TryFindNearestPassableWithinLimits(
            float3 worldPos,
            int maxHorizontalRadius,
            int maxVerticalRadius,
            out int3 passableCell
        )
        {
            passableCell = default;
            var maxVert = Bounds.Dimensions.y == 1 ? 0 : math.max(0, maxVerticalRadius);
            var maxHoriz = math.max(0, maxHorizontalRadius);

            var centerCell = Bounds.WorldToCell(worldPos);
            if (
                centerCell.x < -maxHoriz
                || centerCell.x >= Bounds.Dimensions.x + maxHoriz
                || centerCell.y < -maxVert
                || centerCell.y >= Bounds.Dimensions.y + maxVert
                || centerCell.z < -maxHoriz
                || centerCell.z >= Bounds.Dimensions.z + maxHoriz
            )
            {
                return false;
            }

            var clampedCenter = math.clamp(centerCell, int3.zero, Bounds.Dimensions - new int3(1));
            var found = false;
            var bestDistSq = float.MaxValue;
            var bestIdx = int.MaxValue;
            var maxR = math.max(maxHoriz, maxVert);

            for (var r = 0; r <= maxR && !found; r++)
            {
                var dyLimit = math.min(r, maxVert);
                var horizLimit = math.min(r, maxHoriz);
                for (var dy = -dyLimit; dy <= dyLimit; dy++)
                {
                    for (var dz = -horizLimit; dz <= horizLimit; dz++)
                    {
                        for (var dx = -horizLimit; dx <= horizLimit; dx++)
                        {
                            if (math.max(math.abs(dx), math.max(math.abs(dy), math.abs(dz))) != r)
                            {
                                continue;
                            }

                            var cell = clampedCenter + new int3(dx, dy, dz);
                            if (!Bounds.IsInBounds(cell))
                            {
                                continue;
                            }

                            var idx = Bounds.CellToIndex(cell);
                            if (_costField[idx] == FlowFieldConstants.ImpassableCost)
                            {
                                continue;
                            }

                            var distSq = math.distancesq(Bounds.CellToWorldCenter(cell), worldPos);
                            if (distSq < bestDistSq || (distSq == bestDistSq && idx < bestIdx))
                            {
                                bestDistSq = distSq;
                                bestIdx = idx;
                                passableCell = cell;
                                found = true;
                            }
                        }
                    }
                }
            }

            return found;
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
            handle = ScheduleCostFieldUpdate(handle);
            handle = ScheduleIntegrationUpdate(handle);

            if (_flowDirty)
            {
                var maxStep = MaxStepVoxels;
                var maxDrop = MaxDropVoxels;
                var minDot = math.cos(math.radians(_profile.MaxSurfaceAngleDeltaDegrees)) - SurfaceNormalDotEpsilon;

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
                handle = flowJob.Schedule(Bounds.CellCount, DefaultParallelBatchSize, handle);
                _flowDirty = false;
                FlowRebuildCount++;
                Version++;
            }

            _pendingHandle = handle;
            _hasPendingHandle = true;
            return handle;
        }

        private JobHandle ScheduleCostFieldUpdate(JobHandle handle)
        {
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
                handle = baseJob.Schedule(cellCount, DefaultParallelBatchSize, handle);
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
                handle = modJob.Schedule(cellCount, DefaultParallelBatchSize, handle);
                _costDirty = false;
                _integrationDirty = true;
                CostRebuildCount++;
            }

            return handle;
        }

        private JobHandle ScheduleIntegrationUpdate(JobHandle handle)
        {
            if (!_integrationDirty)
            {
                return handle;
            }

            var maxStep = MaxStepVoxels;
            var maxDrop = MaxDropVoxels;
            var minDot = math.cos(math.radians(_profile.MaxSurfaceAngleDeltaDegrees)) - SurfaceNormalDotEpsilon;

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

                if (_bfsVisitedGeneration.IsCreated)
                {
                    _bfsVisitedGeneration.Dispose();
                }

                if (_bfsBidirectionalCovered.IsCreated)
                {
                    _bfsBidirectionalCovered.Dispose();
                }

                if (_bfsQueue.IsCreated)
                {
                    _bfsQueue.Dispose();
                }

                if (_bfsStartCells.IsCreated)
                {
                    _bfsStartCells.Dispose();
                }

                if (_bfsStartCellSet.IsCreated)
                {
                    _bfsStartCellSet.Dispose();
                }

                if (_bfsUnreachableStartCells.IsCreated)
                {
                    _bfsUnreachableStartCells.Dispose();
                }

                if (_bfsResolvedGoalCells.IsCreated)
                {
                    _bfsResolvedGoalCells.Dispose();
                }

                if (_ownsVolume)
                {
                    _volume?.Dispose();
                }
            }
        }
    }
}
