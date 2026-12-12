using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class LocalAvoidanceSimulation : ILocalAvoidanceSimulation
    {
        private readonly AvoidanceSettings _settings;
        private NativeList<AvoidanceAgentState> _agents;
        private NativeList<uint> _generations;
        private NativeList<float3> _outputVelocities;
        private readonly Queue<int> _freeSlots;

        // Pre-allocated scratch buffers for zero-GC steady-state stepping
        private NativeArray<SpatialEntry> _spatialEntries;
        private NativeArray<AvoidanceAgentState> _reorderedAgents;
        private NativeArray<int> _sortedToOriginal;
        private NativeParallelHashMap<ulong, int2> _cellRanges;
        private NativeParallelHashMap<int3, ChunkSlot> _dummyChunkMap;
        private NativeArray<VoxelCell> _dummyVoxels;

        private uint _nextGeneration = 1u;
        private int _activeAgentCount;
        private int _frameIndex;
        private float3 _focusPosition;
        private bool _hasFocusPosition;
        private bool _disposed;

        public AvoidanceSettings Settings => _settings;
        public int ActiveAgentCount => _activeAgentCount;
        public int SlotCount => _agents.IsCreated ? _agents.Length : 0;

        public float3 FocusPosition
        {
            get => _focusPosition;
            set
            {
                _focusPosition = value;
                _hasFocusPosition = true;
            }
        }

        NavVec3 ILocalAvoidanceSimulation.FocusPosition
        {
            get => _focusPosition.ToNavVec3();
            set
            {
                _focusPosition = value.ToFloat3();
                _hasFocusPosition = true;
            }
        }

        public bool HasFocusPosition
        {
            get => _hasFocusPosition;
            set => _hasFocusPosition = value;
        }

        public LocalAvoidanceSimulation(AvoidanceSettings? settings = null)
        {
            _settings = (settings?.Clone() ?? new AvoidanceSettings()).Validate();

            var cap = _settings.InitialCapacity;
            var cellMapCap = math.ceilpow2(math.max(16, cap * 2));
            _freeSlots = new Queue<int>(cap);

            try
            {
                _agents = new NativeList<AvoidanceAgentState>(cap, Allocator.Persistent);
                _generations = new NativeList<uint>(cap, Allocator.Persistent);
                _outputVelocities = new NativeList<float3>(cap, Allocator.Persistent);

                _spatialEntries = new NativeArray<SpatialEntry>(cap, Allocator.Persistent);
                _reorderedAgents = new NativeArray<AvoidanceAgentState>(cap, Allocator.Persistent);
                _sortedToOriginal = new NativeArray<int>(cap, Allocator.Persistent);
                _cellRanges = new NativeParallelHashMap<ulong, int2>(cellMapCap, Allocator.Persistent);
                _dummyChunkMap = new NativeParallelHashMap<int3, ChunkSlot>(1, Allocator.Persistent);
                _dummyVoxels = new NativeArray<VoxelCell>(1, Allocator.Persistent);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public AvoidanceAgentHandle AddAgent(in AvoidanceAgentDescriptor descriptor)
        {
            ThrowIfDisposed();
            var gen = NextGeneration();
            var state = ToState(in descriptor, active: 1);

            if (_freeSlots.Count > 0)
            {
                var idx = _freeSlots.Dequeue();
                _agents[idx] = state;
                _generations[idx] = gen;
                _outputVelocities[idx] = descriptor.PreferredVelocity.ToFloat3();
                _activeAgentCount++;
                return new AvoidanceAgentHandle(idx, gen);
            }

            var newIdx = _agents.Length;
            _agents.Add(state);
            _generations.Add(gen);
            _outputVelocities.Add(descriptor.PreferredVelocity.ToFloat3());
            _activeAgentCount++;
            EnsureScratchCapacity(_agents.Length);
            return new AvoidanceAgentHandle(newIdx, gen);
        }

        public bool RemoveAgent(AvoidanceAgentHandle handle)
        {
            ThrowIfDisposed();
            if (!IsValid(handle))
            {
                return false;
            }

            var state = _agents[handle._index];
            state.Active = 0;
            _agents[handle._index] = state;
            _generations[handle._index] = 0u;
            _outputVelocities[handle._index] = float3.zero;
            _freeSlots.Enqueue(handle._index);
            _activeAgentCount--;
            return true;
        }

        public bool UpdateAgentDescriptor(AvoidanceAgentHandle handle, in AvoidanceAgentDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (!IsValid(handle))
            {
                return false;
            }

            _agents[handle._index] = ToState(in descriptor, active: 1);
            return true;
        }

        public bool UpdateAgentState(
            AvoidanceAgentHandle handle,
            NavVec3 position,
            NavVec3 currentVelocity,
            NavVec3 preferredVelocity,
            NavVec3 surfaceNormal = default
        ) =>
            UpdateAgentState(
                handle,
                position.ToFloat3(),
                currentVelocity.ToFloat3(),
                preferredVelocity.ToFloat3(),
                surfaceNormal.ToFloat3()
            );

        public bool UpdateAgentState(
            AvoidanceAgentHandle handle,
            float3 position,
            float3 currentVelocity,
            float3 preferredVelocity,
            float3 surfaceNormal = default
        )
        {
            ThrowIfDisposed();
            if (!IsValid(handle))
            {
                return false;
            }

            var state = _agents[handle._index];
            state.Position = position;
            state.CurrentVelocity = currentVelocity;
            state.PreferredVelocity = preferredVelocity;
            if (math.lengthsq(surfaceNormal) > 1e-4f)
            {
                state.SurfaceNormal = math.normalize(surfaceNormal);
            }

            _agents[handle._index] = state;
            return true;
        }

        bool ILocalAvoidanceSimulation.TryGetSafeVelocity(AvoidanceAgentHandle handle, out NavVec3 safeVelocity)
        {
            if (TryGetSafeVelocity(handle, out float3 vel))
            {
                safeVelocity = vel.ToNavVec3();
                return true;
            }

            safeVelocity = NavVec3.Zero;
            return false;
        }

        public bool TryGetSafeVelocity(AvoidanceAgentHandle handle, out float3 safeVelocity)
        {
            ThrowIfDisposed();
            if (!IsValid(handle))
            {
                safeVelocity = float3.zero;
                return false;
            }

            safeVelocity = _outputVelocities[handle._index];
            return true;
        }

        public void CopySafeVelocities(NativeArray<float3> destination)
        {
            ThrowIfDisposed();
            var count = math.min(destination.Length, _outputVelocities.Length);
            if (count > 0)
            {
                NativeArray<float3>.Copy(_outputVelocities.AsArray(), destination, count);
            }
        }

        public void Step(float deltaTime)
        {
            ThrowIfDisposed();
            if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            var dummyVolume = new VoxelVolumeReadOnly
            {
                ChunkMap = _dummyChunkMap.AsReadOnly(),
                DynamicVoxels = _dummyVoxels,
                VoxelSize = 0.5f,
                InvVoxelSize = 2f,
                Origin = float3.zero,
                MinChunk = int3.zero,
                MaxChunk = int3.zero,
            };
            StepInternal(deltaTime, hasVolume: false, in dummyVolume);
        }

        internal void Step(float deltaTime, in VoxelVolumeReadOnly volume)
        {
            ThrowIfDisposed();
            if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            StepInternal(deltaTime, hasVolume: true, in volume);
        }

        private void StepInternal(float deltaTime, bool hasVolume, in VoxelVolumeReadOnly volume)
        {
            var count = _agents.Length;
            if (count == 0 || _activeAgentCount == 0 || !float.IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            var safeDt = math.max(1e-4f, deltaTime);
            EnsureScratchCapacity(count);

            var invCellSize = 1f / _settings.CellSize;
            var entriesSlice = _spatialEntries.GetSubArray(0, count);
            var reorderedSlice = _reorderedAgents.GetSubArray(0, count);
            var sortedToOrigSlice = _sortedToOriginal.GetSubArray(0, count);

            var lastHandle = default(JobHandle);
            try
            {
                // Construct SortJob before scheduling writer so Collections 6.6 safety check on AsSpan() passes
                var sortJob = entriesSlice.SortJob();

                var hashJob = new ComputeSpatialHashJob
                {
                    Agents = _agents.AsArray(),
                    InvCellSize = invCellSize,
                    Entries = entriesSlice,
                };
                lastHandle = hashJob.Schedule(count, 64);

                lastHandle = sortJob.Schedule(lastHandle);

                var gridJob = new BuildSpatialGridJob
                {
                    SortedEntries = entriesSlice,
                    Agents = _agents.AsArray(),
                    CellRanges = _cellRanges,
                    ReorderedAgents = reorderedSlice,
                    SortedToOriginal = sortedToOrigSlice,
                };
                lastHandle = gridJob.Schedule(lastHandle);

                var solveJob = new SolveAvoidanceJob
                {
                    Agents = _agents.AsArray(),
                    ReorderedAgents = reorderedSlice,
                    SortedToOriginal = sortedToOrigSlice,
                    CellRanges = _cellRanges.AsReadOnly(),
                    Volume = volume,
                    HasVolume = (byte)(hasVolume ? 1 : 0),
                    EnableStaticBoundaryConstraints = (byte)(_settings.EnableStaticBoundaryConstraints ? 1 : 0),
                    DeltaTime = safeDt,
                    InvCellSize = invCellSize,
                    StaticObstacleTimeHorizon = _settings.StaticObstacleTimeHorizon,
                    PriorityWeightScale = _settings.PriorityWeightScale,
                    VelocitySmoothing = _settings.VelocitySmoothing,
                    HasFocusPosition = (byte)(_hasFocusPosition ? 1 : 0),
                    FocusPosition = _focusPosition,
                    LodTimeSliceDistSq = _settings.LodTimeSliceDistance * _settings.LodTimeSliceDistance,
                    LodSeparationDistSq = _settings.LodSeparationDistance * _settings.LodSeparationDistance,
                    TimeSliceInterval = _settings.TimeSliceIntervalFrames,
                    FrameIndex = _frameIndex,
                    OutputVelocities = _outputVelocities.AsArray(),
                };
                lastHandle = solveJob.Schedule(count, 32, lastHandle);
            }
            finally
            {
                lastHandle.Complete();
            }

            _frameIndex++;
        }

        private void EnsureScratchCapacity(int required)
        {
            var requiredCellCap = math.ceilpow2(math.max(16, required * 2));
            if (_spatialEntries.Length >= required && _cellRanges.Capacity >= requiredCellCap)
            {
                return;
            }

            var newCap = math.max(required, _spatialEntries.Length * 2);
            var newCellCap = math.ceilpow2(math.max(16, newCap * 2));
            _spatialEntries.Dispose();
            _reorderedAgents.Dispose();
            _sortedToOriginal.Dispose();
            _cellRanges.Dispose();

            _spatialEntries = new NativeArray<SpatialEntry>(newCap, Allocator.Persistent);
            _reorderedAgents = new NativeArray<AvoidanceAgentState>(newCap, Allocator.Persistent);
            _sortedToOriginal = new NativeArray<int>(newCap, Allocator.Persistent);
            _cellRanges = new NativeParallelHashMap<ulong, int2>(newCellCap, Allocator.Persistent);
        }

        private bool IsValid(AvoidanceAgentHandle handle) =>
            handle.IsValid
            && handle._index >= 0
            && handle._index < _agents.Length
            && _generations[handle._index] == handle._generation
            && _agents[handle._index].Active != 0;

        private uint NextGeneration()
        {
            var g = _nextGeneration++;
            if (g == 0u)
            {
                g = _nextGeneration++;
            }

            return g;
        }

        private static AvoidanceAgentState ToState(in AvoidanceAgentDescriptor d, byte active) =>
            new()
            {
                Position = d.Position.ToFloat3(),
                CurrentVelocity = d.CurrentVelocity.ToFloat3(),
                PreferredVelocity = d.PreferredVelocity.ToFloat3(),
                SurfaceNormal = d.SurfaceNormal.ToFloat3(),
                Radius = d.Radius,
                Height = d.Height,
                MaxSpeed = d.MaxSpeed,
                TimeHorizon = d.TimeHorizon,
                NeighborDistance = d.NeighborDistance,
                MaxNeighbors = d.MaxNeighbors,
                LayerMask = d.LayerMask,
                AreaMask = d.AreaMask,
                Priority = d.Priority,
                Mode = d.Mode,
                Quality = d.Quality,
                Active = active,
            };

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LocalAvoidanceSimulation));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_agents.IsCreated)
            {
                _agents.Dispose();
            }

            if (_generations.IsCreated)
            {
                _generations.Dispose();
            }

            if (_outputVelocities.IsCreated)
            {
                _outputVelocities.Dispose();
            }

            if (_spatialEntries.IsCreated)
            {
                _spatialEntries.Dispose();
            }

            if (_reorderedAgents.IsCreated)
            {
                _reorderedAgents.Dispose();
            }

            if (_sortedToOriginal.IsCreated)
            {
                _sortedToOriginal.Dispose();
            }

            if (_cellRanges.IsCreated)
            {
                _cellRanges.Dispose();
            }

            if (_dummyChunkMap.IsCreated)
            {
                _dummyChunkMap.Dispose();
            }

            if (_dummyVoxels.IsCreated)
            {
                _dummyVoxels.Dispose();
            }
        }
    }
}
