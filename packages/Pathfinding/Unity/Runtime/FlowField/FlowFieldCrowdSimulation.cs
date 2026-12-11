using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.FlowField.Internal;

namespace UnityKits.Pathfinding.FlowField
{
    /// <summary>
    /// SoA レイアウトと Burst SortJob と空間ハッシングによる分離ステアリングと Flow Field 群衆シミュレーション。
    /// 毎ステップのソートは O(N log N)。近傍探索は密度が有界なら平均 O(N)、同一近傍へ集中すると最悪 O(N^2)。
    /// </summary>
    public sealed class FlowFieldCrowdSimulation : IDisposable
    {
        private readonly FlowFieldSettings _settings;

        // SoA data layout for CPU cache-line efficiency and Burst SIMD auto-vectorization.
        private NativeArray<float3> _positions;
        private NativeArray<float3> _nextPositions;
        private NativeArray<float3> _velocities;
        private NativeArray<float3> _desiredDirections;
        private NativeArray<float3> _separationForces;
        private NativeArray<float3> _surfaceNormals;
        private NativeArray<float> _maxSpeeds;
        private NativeArray<float> _radii;
        private NativeArray<float> _stoppingDistances;
        private NativeArray<float> _flankWeights;
        private NativeArray<byte> _activeFlags;

        // Spatial hashing scratch buffers (reused every frame without allocation).
        private NativeArray<CellAgentPair> _cellAgentPairs;
        private NativeParallelHashMap<ulong, int2> _cellRanges;

        private int _count;
        private int _capacity;
        private float _maxAgentRadius;
        private JobHandle _pendingHandle;
        private bool _hasPendingHandle;
        private bool _disposed;

        internal bool IsDisposed => _disposed;

        public FlowFieldSettings Settings => _settings;
        public int Count => _count;
        public int Capacity => _capacity;

        public NativeArray<float3>.ReadOnly Positions
        {
            get
            {
                ThrowIfDisposed();
                CompletePending();
                return _positions.GetSubArray(0, _count).AsReadOnly();
            }
        }

        public NativeArray<float3>.ReadOnly Velocities
        {
            get
            {
                ThrowIfDisposed();
                CompletePending();
                return _velocities.GetSubArray(0, _count).AsReadOnly();
            }
        }

        public NativeArray<float3>.ReadOnly DesiredDirections
        {
            get
            {
                ThrowIfDisposed();
                CompletePending();
                return _desiredDirections.GetSubArray(0, _count).AsReadOnly();
            }
        }

        public NativeArray<float3>.ReadOnly SeparationForces
        {
            get
            {
                ThrowIfDisposed();
                CompletePending();
                return _separationForces.GetSubArray(0, _count).AsReadOnly();
            }
        }

        public NativeArray<float3>.ReadOnly SurfaceNormals
        {
            get
            {
                ThrowIfDisposed();
                CompletePending();
                return _surfaceNormals.GetSubArray(0, _count).AsReadOnly();
            }
        }

        public FlowFieldCrowdSimulation(FlowFieldSettings? settings = null)
        {
            _settings = (settings ?? FlowFieldSettings.Default).Sanitize();
            _capacity = math.max(16, _settings.InitialAgentCapacity);
            try
            {
                AllocateArrays(_capacity);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public int AddAgent(
            float3 position,
            float maxSpeed = 5f,
            float radius = 0.4f,
            float stoppingDistance = 0f,
            float flankWeight = 0f,
            float3 surfaceNormal = default
        )
        {
            ThrowIfDisposed();
            if (!math.all(math.isfinite(position)))
            {
                throw new ArgumentException("Agent position must be finite.", nameof(position));
            }

            CompletePending();

            if (_count >= _capacity)
            {
                Resize(_capacity * 2);
            }

            var safeMaxSpeed = float.IsFinite(maxSpeed) ? math.max(0f, maxSpeed) : 0f;
            var safeRadius = float.IsFinite(radius) ? math.max(0.05f, radius) : 0.4f;
            var safeStoppingDistance = float.IsFinite(stoppingDistance) ? math.max(0f, stoppingDistance) : 0f;
            var safeFlankWeight = float.IsFinite(flankWeight) ? math.max(0f, flankWeight) : 0f;
            var safeNormal =
                math.all(math.isfinite(surfaceNormal)) && math.lengthsq(surfaceNormal) > 1e-4f
                    ? math.normalize(surfaceNormal)
                    : new float3(0f, 1f, 0f);

            var idx = _count++;
            _positions[idx] = position;
            _nextPositions[idx] = position;
            _velocities[idx] = float3.zero;
            _desiredDirections[idx] = float3.zero;
            _separationForces[idx] = float3.zero;
            _surfaceNormals[idx] = safeNormal;
            _maxSpeeds[idx] = safeMaxSpeed;
            _radii[idx] = safeRadius;
            _stoppingDistances[idx] = safeStoppingDistance;
            _flankWeights[idx] = safeFlankWeight;
            _activeFlags[idx] = 1;
            _maxAgentRadius = math.max(_maxAgentRadius, safeRadius);
            return idx;
        }

        public void RemoveAgentSwapBack(int index)
        {
            ThrowIfDisposed();
            CompletePending();
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            var last = _count - 1;
            if (index != last)
            {
                _positions[index] = _positions[last];
                _nextPositions[index] = _nextPositions[last];
                _velocities[index] = _velocities[last];
                _desiredDirections[index] = _desiredDirections[last];
                _separationForces[index] = _separationForces[last];
                _surfaceNormals[index] = _surfaceNormals[last];
                _maxSpeeds[index] = _maxSpeeds[last];
                _radii[index] = _radii[last];
                _stoppingDistances[index] = _stoppingDistances[last];
                _flankWeights[index] = _flankWeights[last];
                _activeFlags[index] = _activeFlags[last];
            }

            _count = last;
        }

        public void Clear()
        {
            ThrowIfDisposed();
            CompletePending();
            _count = 0;
            _maxAgentRadius = 0f;
        }

        public void EnsureCapacity(int requiredCapacity)
        {
            ThrowIfDisposed();
            CompletePending();
            if (requiredCapacity > _capacity)
            {
                var nextCap = _capacity;
                while (nextCap < requiredCapacity)
                {
                    nextCap *= 2;
                }

                Resize(nextCap);
            }
        }

        public float3 GetPosition(int index)
        {
            ThrowIfDisposed();
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            CompletePending();
            return _positions[index];
        }

        public void SetPosition(int index, float3 position)
        {
            ThrowIfDisposed();
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            if (!math.all(math.isfinite(position)))
            {
                throw new ArgumentException("Agent position must be finite.", nameof(position));
            }

            CompletePending();
            _positions[index] = position;
            _nextPositions[index] = position;
        }

        public float3 GetVelocity(int index)
        {
            ThrowIfDisposed();
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            CompletePending();
            return _velocities[index];
        }

        public float3 GetSurfaceNormal(int index)
        {
            ThrowIfDisposed();
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            CompletePending();
            return _surfaceNormals[index];
        }

        public float3 GetSeparationForce(int index)
        {
            ThrowIfDisposed();
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            CompletePending();
            return _separationForces[index];
        }

        public JobHandle ScheduleStep(
            FlowFieldWorld field,
            float deltaTime,
            bool integratePositions = true,
            JobHandle dependency = default
        )
        {
            ThrowIfDisposed();
            if (field is null)
            {
                throw new ArgumentNullException(nameof(field));
            }

            if (_count == 0)
            {
                return field.ScheduleRebuild(dependency);
            }

            var dt = math.max(1e-4f, float.IsFinite(deltaTime) ? deltaTime : 1f / 60f);
            var handle = _hasPendingHandle ? JobHandle.CombineDependencies(dependency, _pendingHandle) : dependency;
            handle = field.ScheduleRebuild(handle);

            var count = _count;
            var requiredHashCap = math.ceilpow2(math.max(16, count * 2));
            if (_cellRanges.Capacity < requiredHashCap)
            {
                handle.Complete();
                _cellRanges.Dispose();
                _cellRanges = new NativeParallelHashMap<ulong, int2>(requiredHashCap, Allocator.Persistent);
                handle = default;
            }

            var isGround2D = field.Mode == LocomotionMode.Ground && field.Bounds.Dimensions.y == 1;
            var invCellSize = 1f / _settings.SeparationCellSize;

            var posSlice = _positions.GetSubArray(0, count);
            var nextPosSlice = _nextPositions.GetSubArray(0, count);
            var velSlice = _velocities.GetSubArray(0, count);
            var dirSlice = _desiredDirections.GetSubArray(0, count);
            var sepSlice = _separationForces.GetSubArray(0, count);
            var normSlice = _surfaceNormals.GetSubArray(0, count);
            var speedSlice = _maxSpeeds.GetSubArray(0, count);
            var radSlice = _radii.GetSubArray(0, count);
            var stopSlice = _stoppingDistances.GetSubArray(0, count);
            var flankSlice = _flankWeights.GetSubArray(0, count);
            var activeSlice = _activeFlags.GetSubArray(0, count);
            var pairsSlice = _cellAgentPairs.GetSubArray(0, count);

            // Construct SortJob before scheduling AssignSpatialCellsJob so Collections 6.6 AsSpan() safety check passes.
            var sortJob = pairsSlice.SortJob(new CellKeyComparer());

            // Phase 1: Map agents to spatial hash cells in parallel.
            var assignJob = new AssignSpatialCellsJob
            {
                Positions = posSlice,
                ActiveFlags = activeSlice,
                InvCellSize = invCellSize,
                FlattenY = isGround2D ? (byte)1 : (byte)0,
                CellAgentPairs = pairsSlice,
            };
            var h1 = assignJob.Schedule(count, 64, handle);

            // Phase 2: Burst SortJob on worker threads (zero main-thread blocking).
            var h2 = sortJob.Schedule(h1);

            // Phase 3: Build per-cell (startIndex, count) lookup ranges.
            var rangesJob = new BuildSpatialCellRangesJob { SortedPairs = pairsSlice, CellRanges = _cellRanges };
            var h3 = rangesJob.Schedule(h2);

            // Phase 4: Spatial-hashed separation + Flow Field sampling + integration.
            var steerJob = new ComputeSeparationAndSteerJob
            {
                Field = field.AsReadOnly(),
                SurfaceMasks = field.SurfaceMasksArray,
                MaxStepVoxels = field.MaxStepVoxels,
                MaxDropVoxels = field.MaxDropVoxels,
                GoalPositions = field.GoalPositionsArray,
                GoalOwners = field.GoalOwnersArray,
                Positions = posSlice,
                MaxSpeeds = speedSlice,
                Radii = radSlice,
                StoppingDistances = stopSlice,
                FlankWeights = flankSlice,
                ActiveFlags = activeSlice,
                SortedPairs = pairsSlice,
                CellRanges = _cellRanges.AsReadOnly(),
                InvSpatialCellSize = invCellSize,
                DefaultSeparationRadius = _settings.SeparationRadius,
                MaxAgentRadius = _maxAgentRadius,
                SeparationWeight = _settings.SeparationWeight,
                FlowWeight = _settings.FlowWeight,
                DeltaTime = dt,
                UseInterpolation = _settings.UseInterpolation ? (byte)1 : (byte)0,
                IntegratePositions = integratePositions ? (byte)1 : (byte)0,
                NextPositions = nextPosSlice,
                Velocities = velSlice,
                DesiredDirections = dirSlice,
                SeparationForces = sepSlice,
                SurfaceNormals = normSlice,
            };
            var h4 = steerJob.Schedule(count, 64, h3);

            if (integratePositions)
            {
                // Double-buffer swap so Positions exposes the newly integrated coordinates upon completion.
                (_positions, _nextPositions) = (_nextPositions, _positions);
            }

            _pendingHandle = h4;
            _hasPendingHandle = true;
            return h4;
        }

        public void Step(FlowFieldWorld field, float deltaTime, bool integratePositions = true)
        {
            ScheduleStep(field, deltaTime, integratePositions);
            CompletePending();
            field.CompletePending();
        }

        public void CompletePending()
        {
            if (_hasPendingHandle)
            {
                _pendingHandle.Complete();
                _hasPendingHandle = false;
            }
        }

        private void AllocateArrays(int capacity)
        {
            _positions = new NativeArray<float3>(capacity, Allocator.Persistent);
            _nextPositions = new NativeArray<float3>(capacity, Allocator.Persistent);
            _velocities = new NativeArray<float3>(capacity, Allocator.Persistent);
            _desiredDirections = new NativeArray<float3>(capacity, Allocator.Persistent);
            _separationForces = new NativeArray<float3>(capacity, Allocator.Persistent);
            _surfaceNormals = new NativeArray<float3>(capacity, Allocator.Persistent);
            _maxSpeeds = new NativeArray<float>(capacity, Allocator.Persistent);
            _radii = new NativeArray<float>(capacity, Allocator.Persistent);
            _stoppingDistances = new NativeArray<float>(capacity, Allocator.Persistent);
            _flankWeights = new NativeArray<float>(capacity, Allocator.Persistent);
            _activeFlags = new NativeArray<byte>(capacity, Allocator.Persistent);
            _cellAgentPairs = new NativeArray<CellAgentPair>(capacity, Allocator.Persistent);
            _cellRanges = new NativeParallelHashMap<ulong, int2>(
                math.ceilpow2(math.max(16, capacity * 2)),
                Allocator.Persistent
            );
        }

        private void Resize(int newCapacity)
        {
            ResizeArray(ref _positions, newCapacity, _count);
            ResizeArray(ref _nextPositions, newCapacity, _count);
            ResizeArray(ref _velocities, newCapacity, _count);
            ResizeArray(ref _desiredDirections, newCapacity, _count);
            ResizeArray(ref _separationForces, newCapacity, _count);
            ResizeArray(ref _surfaceNormals, newCapacity, _count);
            ResizeArray(ref _maxSpeeds, newCapacity, _count);
            ResizeArray(ref _radii, newCapacity, _count);
            ResizeArray(ref _stoppingDistances, newCapacity, _count);
            ResizeArray(ref _flankWeights, newCapacity, _count);
            ResizeArray(ref _activeFlags, newCapacity, _count);

            _cellAgentPairs.Dispose();
            _cellAgentPairs = new NativeArray<CellAgentPair>(newCapacity, Allocator.Persistent);

            _cellRanges.Dispose();
            _cellRanges = new NativeParallelHashMap<ulong, int2>(
                math.ceilpow2(math.max(16, newCapacity * 2)),
                Allocator.Persistent
            );

            _capacity = newCapacity;
        }

        private static void ResizeArray<T>(ref NativeArray<T> array, int newCapacity, int copyCount)
            where T : struct
        {
            var next = new NativeArray<T>(newCapacity, Allocator.Persistent);
            if (copyCount > 0)
            {
                NativeArray<T>.Copy(array, next, copyCount);
            }

            array.Dispose();
            array = next;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(FlowFieldCrowdSimulation));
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

                if (_positions.IsCreated)
                {
                    _positions.Dispose();
                }

                if (_nextPositions.IsCreated)
                {
                    _nextPositions.Dispose();
                }

                if (_velocities.IsCreated)
                {
                    _velocities.Dispose();
                }

                if (_desiredDirections.IsCreated)
                {
                    _desiredDirections.Dispose();
                }

                if (_separationForces.IsCreated)
                {
                    _separationForces.Dispose();
                }

                if (_surfaceNormals.IsCreated)
                {
                    _surfaceNormals.Dispose();
                }

                if (_maxSpeeds.IsCreated)
                {
                    _maxSpeeds.Dispose();
                }

                if (_radii.IsCreated)
                {
                    _radii.Dispose();
                }

                if (_stoppingDistances.IsCreated)
                {
                    _stoppingDistances.Dispose();
                }

                if (_flankWeights.IsCreated)
                {
                    _flankWeights.Dispose();
                }

                if (_activeFlags.IsCreated)
                {
                    _activeFlags.Dispose();
                }

                if (_cellAgentPairs.IsCreated)
                {
                    _cellAgentPairs.Dispose();
                }

                if (_cellRanges.IsCreated)
                {
                    _cellRanges.Dispose();
                }
            }
        }
    }
}
