using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.Crowd.Air;
using UnityKits.Pathfinding.Crowd.Avoidance;
using UnityKits.Pathfinding.Crowd.Ground;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Crowd.Surface;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd
{
    // Unified 3-mode (Ground / Surface / Air) crowd navigation world orchestrating sparse flow fields,
    // Plan A 4-level SVO Air planning, 3 isolated spatial hash tables, Surface 2-tier auto-switching,
    // and budgeted 2-stage dynamic destruction.
    public sealed class CrowdNavigationWorld : ICrowdNavigationWorld
    {
        private const float MaxSafeDeltaTime = 0.1f;
        private const float DefaultArrivalRadiusMargin = 0.25f;
        private const float DefaultAirConfinementBlend = 1.0f;

        private struct HandleSlotRecord
        {
            public LocomotionMode Mode;
            public int LocalIndex;
            public uint Generation;
            public byte Active;
        }

        private sealed class ModeAgentPool : IDisposable
        {
            public NativeList<float3> Positions;
            public NativeList<float3> Velocities;
            public NativeList<float3> DesiredVelocities;
            public NativeList<float3> SolvedVelocities;
            public NativeList<float3> Normals;
            public NativeList<float> Radii;
            public NativeList<float> Heights;
            public NativeList<float> MaxSpeeds;
            public NativeList<float> StoppingDistances;
            public NativeList<byte> Priorities;
            public NativeList<int> GoalIds;
            public NativeList<int> AssignedGoalSlots;
            public NativeList<byte> ActiveFlags;
            public NativeList<byte> AvoidanceEnabled;
            public NativeList<byte> LowAltitudeFlags;
            public NativeList<byte> Statuses;
            public NativeList<float> DistancesToGoal;
            public NativeList<byte> NonConnectedMasks;
            public NativeList<byte> ReqClearances;
            public NativeList<long> HandleIds;
            public NativeList<GroundAgentPortalHold> GroundPortalHolds;
            public NativeList<byte> SurfaceFallingFlags;
            public NativeList<AirAgentPathState> AirPathStates;
            public readonly Queue<int> FreeLocalSlots;
            public int ActiveCount;

            public int Length => Positions.IsCreated ? Positions.Length : 0;

            public ModeAgentPool(int initialCapacity, LocomotionMode mode)
            {
                var cap = math.max(16, initialCapacity);
                FreeLocalSlots = new Queue<int>(cap);
                Positions = new NativeList<float3>(cap, Allocator.Persistent);
                Velocities = new NativeList<float3>(cap, Allocator.Persistent);
                DesiredVelocities = new NativeList<float3>(cap, Allocator.Persistent);
                SolvedVelocities = new NativeList<float3>(cap, Allocator.Persistent);
                Normals = new NativeList<float3>(cap, Allocator.Persistent);
                Radii = new NativeList<float>(cap, Allocator.Persistent);
                Heights = new NativeList<float>(cap, Allocator.Persistent);
                MaxSpeeds = new NativeList<float>(cap, Allocator.Persistent);
                StoppingDistances = new NativeList<float>(cap, Allocator.Persistent);
                Priorities = new NativeList<byte>(cap, Allocator.Persistent);
                GoalIds = new NativeList<int>(cap, Allocator.Persistent);
                AssignedGoalSlots = new NativeList<int>(cap, Allocator.Persistent);
                ActiveFlags = new NativeList<byte>(cap, Allocator.Persistent);
                AvoidanceEnabled = new NativeList<byte>(cap, Allocator.Persistent);
                LowAltitudeFlags = new NativeList<byte>(cap, Allocator.Persistent);
                Statuses = new NativeList<byte>(cap, Allocator.Persistent);
                DistancesToGoal = new NativeList<float>(cap, Allocator.Persistent);
                NonConnectedMasks = new NativeList<byte>(cap, Allocator.Persistent);
                ReqClearances = new NativeList<byte>(cap, Allocator.Persistent);
                HandleIds = new NativeList<long>(cap, Allocator.Persistent);

                if (mode == LocomotionMode.Ground)
                {
                    GroundPortalHolds = new NativeList<GroundAgentPortalHold>(cap, Allocator.Persistent);
                }
                else if (mode == LocomotionMode.Surface)
                {
                    SurfaceFallingFlags = new NativeList<byte>(cap, Allocator.Persistent);
                }
                else
                {
                    AirPathStates = new NativeList<AirAgentPathState>(cap, Allocator.Persistent);
                }
            }

            public int Allocate(in CrowdAgentDescriptor d, float invVoxelSize)
            {
                var pos = d.Position.ToFloat3();
                var norm = d.SurfaceNormal.ToFloat3();
                var reqClear = (byte)math.clamp((int)math.ceil(d.Profile.Radius * invVoxelSize), 1, 4);
                var hold = new GroundAgentPortalHold { HeldPortalId = -1 };

                if (FreeLocalSlots.Count > 0)
                {
                    var idx = FreeLocalSlots.Dequeue();
                    Positions[idx] = pos;
                    Velocities[idx] = float3.zero;
                    DesiredVelocities[idx] = float3.zero;
                    SolvedVelocities[idx] = float3.zero;
                    Normals[idx] = norm;
                    Radii[idx] = d.Radius;
                    Heights[idx] = math.max(0.2f, d.Profile.Height);
                    MaxSpeeds[idx] = d.MaxSpeed;
                    StoppingDistances[idx] = d.StoppingDistance;
                    Priorities[idx] = d.Priority;
                    GoalIds[idx] = d.GoalId;
                    AssignedGoalSlots[idx] = CrowdGoalSlotManager.AllGoalsSlot;
                    ActiveFlags[idx] = 1;
                    AvoidanceEnabled[idx] = (byte)(d.AvoidanceEnabled ? 1 : 0);
                    LowAltitudeFlags[idx] = (byte)(d.LowAltitudeGroundAvoidance ? 1 : 0);
                    Statuses[idx] = (byte)CrowdAgentStatus.Moving;
                    DistancesToGoal[idx] = float.MaxValue;
                    NonConnectedMasks[idx] = 0;
                    ReqClearances[idx] = reqClear;
                    HandleIds[idx] = 0L;
                    if (GroundPortalHolds.IsCreated)
                    {
                        GroundPortalHolds[idx] = hold;
                    }

                    if (SurfaceFallingFlags.IsCreated)
                    {
                        SurfaceFallingFlags[idx] = 0;
                    }

                    if (AirPathStates.IsCreated)
                    {
                        AirPathStates[idx] = default;
                    }

                    ActiveCount++;
                    return idx;
                }

                var newIdx = Positions.Length;
                Positions.Add(pos);
                Velocities.Add(float3.zero);
                DesiredVelocities.Add(float3.zero);
                SolvedVelocities.Add(float3.zero);
                Normals.Add(norm);
                Radii.Add(d.Radius);
                Heights.Add(math.max(0.2f, d.Profile.Height));
                MaxSpeeds.Add(d.MaxSpeed);
                StoppingDistances.Add(d.StoppingDistance);
                Priorities.Add(d.Priority);
                GoalIds.Add(d.GoalId);
                AssignedGoalSlots.Add(CrowdGoalSlotManager.AllGoalsSlot);
                ActiveFlags.Add(1);
                AvoidanceEnabled.Add((byte)(d.AvoidanceEnabled ? 1 : 0));
                LowAltitudeFlags.Add((byte)(d.LowAltitudeGroundAvoidance ? 1 : 0));
                Statuses.Add((byte)CrowdAgentStatus.Moving);
                DistancesToGoal.Add(float.MaxValue);
                NonConnectedMasks.Add(0);
                ReqClearances.Add(reqClear);
                HandleIds.Add(0L);
                if (GroundPortalHolds.IsCreated)
                {
                    GroundPortalHolds.Add(hold);
                }

                if (SurfaceFallingFlags.IsCreated)
                {
                    SurfaceFallingFlags.Add(0);
                }

                if (AirPathStates.IsCreated)
                {
                    AirPathStates.Add(default);
                }

                ActiveCount++;
                return newIdx;
            }

            public void Free(int localIdx)
            {
                if ((uint)localIdx >= (uint)Positions.Length || ActiveFlags[localIdx] == 0)
                {
                    return;
                }

                ActiveFlags[localIdx] = 0;
                HandleIds[localIdx] = 0L;
                Velocities[localIdx] = float3.zero;
                DesiredVelocities[localIdx] = float3.zero;
                SolvedVelocities[localIdx] = float3.zero;
                Statuses[localIdx] = (byte)CrowdAgentStatus.Removed;
                FreeLocalSlots.Enqueue(localIdx);
                ActiveCount--;
            }

            public void Clear()
            {
                Positions.Clear();
                Velocities.Clear();
                DesiredVelocities.Clear();
                SolvedVelocities.Clear();
                Normals.Clear();
                Radii.Clear();
                Heights.Clear();
                MaxSpeeds.Clear();
                StoppingDistances.Clear();
                Priorities.Clear();
                GoalIds.Clear();
                AssignedGoalSlots.Clear();
                ActiveFlags.Clear();
                AvoidanceEnabled.Clear();
                LowAltitudeFlags.Clear();
                Statuses.Clear();
                DistancesToGoal.Clear();
                NonConnectedMasks.Clear();
                ReqClearances.Clear();
                HandleIds.Clear();
                if (GroundPortalHolds.IsCreated)
                {
                    GroundPortalHolds.Clear();
                }

                if (SurfaceFallingFlags.IsCreated)
                {
                    SurfaceFallingFlags.Clear();
                }

                if (AirPathStates.IsCreated)
                {
                    AirPathStates.Clear();
                }

                FreeLocalSlots.Clear();
                ActiveCount = 0;
            }

            public long EstimateNativeMemoryBytes()
            {
                if (!Positions.IsCreated)
                {
                    return 0L;
                }

                // Exact SoA byte stride sum (~120 B/slot)
                var cap = (long)Positions.Capacity;
                var bytes = cap * (5L * 12L + 5L * 4L + 2L * 4L + 8L);
                if (GroundPortalHolds.IsCreated)
                {
                    bytes += (long)GroundPortalHolds.Capacity * 12L;
                }

                if (SurfaceFallingFlags.IsCreated)
                {
                    bytes += SurfaceFallingFlags.Capacity;
                }

                if (AirPathStates.IsCreated)
                {
                    bytes += (long)AirPathStates.Capacity * 44L;
                }

                return bytes;
            }

            public void Dispose()
            {
                DisposeList(ref Positions);
                DisposeList(ref Velocities);
                DisposeList(ref DesiredVelocities);
                DisposeList(ref SolvedVelocities);
                DisposeList(ref Normals);
                DisposeList(ref Radii);
                DisposeList(ref Heights);
                DisposeList(ref MaxSpeeds);
                DisposeList(ref StoppingDistances);
                DisposeList(ref Priorities);
                DisposeList(ref GoalIds);
                DisposeList(ref AssignedGoalSlots);
                DisposeList(ref ActiveFlags);
                DisposeList(ref AvoidanceEnabled);
                DisposeList(ref LowAltitudeFlags);
                DisposeList(ref Statuses);
                DisposeList(ref DistancesToGoal);
                DisposeList(ref NonConnectedMasks);
                DisposeList(ref ReqClearances);
                DisposeList(ref HandleIds);
                DisposeList(ref GroundPortalHolds);
                DisposeList(ref SurfaceFallingFlags);
                DisposeList(ref AirPathStates);
            }

            private static void DisposeList<T>(ref NativeList<T> list)
                where T : unmanaged
            {
                if (list.IsCreated)
                {
                    list.Dispose();
                }
            }
        }

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        private readonly VoxelVolumeData _volume;
        private readonly bool _ownsVolume;
        private readonly PathfindingWorld? _borrowedParentWorld;
        private readonly CrowdWorldSettings _settings;
        private readonly CrowdMemoryTracker _memoryTracker;
        private readonly CrowdScratchPool _scratchPool;
        private readonly CrowdGoalSlotManager _goalManager;
        private readonly CrowdDestructionQueue _destructionQueue;
        private readonly CrowdFrameBudgetScheduler _budgetScheduler;
        private readonly SurfaceAvoidanceTierController _surfaceTierController;

        // 3 completely separate spatial hash tables: Ground (2D XZ), Surface (3D), Air (3D)
        private readonly CrowdSpatialHashTable _groundHash2D;
        private readonly CrowdSpatialHashTable _surfaceHash3D;
        private readonly CrowdSpatialHashTable _airHash3D;

        private readonly GroundSparseFlowField _groundField;
        private readonly SurfaceSparseFlowField _surfaceField;
        private readonly AirCrowdPlanner _airPlanner;

        private readonly ModeAgentPool _groundPool;
        private readonly ModeAgentPool _surfacePool;
        private readonly ModeAgentPool _airPool;

        private readonly List<HandleSlotRecord> _handles;
        private readonly Queue<int> _freeHandleIndices;

        // Persistent zero-GC Burst scratch arrays for Ground, Surface, and Air pre-step jobs
        private NativeList<int2> _groundUniqueTilesScratch;
        private NativeList<byte> _groundUniqueTileSlotMasksScratch;
        private NativeList<int2> _groundMissingTilesScratch;
        private NativeArray<int> _groundActiveSlotMaskScratch;
        private NativeList<int3> _surfaceAgentChunksScratch;
        private NativeList<byte> _surfaceAgentMissingScratch;
        private readonly Dictionary<int3, byte> _surfaceUniqueRequestsScratch;
        private NativeList<byte> _airConfinedScratch;
        private NativeList<byte> _airDirectLosScratch;
        private NativeList<int> _airTargetGoalIdScratch;
        private NativeList<float3> _airTargetGoalPosScratch;
        private NativeList<float> _airTargetGoalRadiusScratch;
        private NativeList<float3> _groundSnapshotPositions;
        private NativeList<float3> _groundSnapshotVelocities;
        private NativeArray<long> _groundPreEndTickScratch;
        private NativeArray<long> _surfacePreEndTickScratch;
        private NativeArray<long> _airPreEndTickScratch;
        private NativeArray<long> _groundEndTickScratch;
        private NativeArray<long> _surfaceEndTickScratch;
        private NativeArray<long> _airEndTickScratch;

        internal long LastDestructionBeginTick { get; private set; }
        internal long LastDestructionEndTick { get; private set; }
        internal long LastGroundPreBeginTick { get; private set; }
        internal long LastGroundPreEndTick { get; private set; }
        internal long LastSurfacePreBeginTick { get; private set; }
        internal long LastSurfacePreEndTick { get; private set; }
        internal long LastSurfacePostBeginTick { get; private set; }
        internal long LastSurfacePostEndTick { get; private set; }
        internal long LastAirPreBeginTick { get; private set; }
        internal long LastAirPreEndTick { get; private set; }
        internal long LastSyncJoinPostBeginTick { get; private set; }
        internal long LastSyncJoinPostEndTick { get; private set; }
        internal long LastSyncMemoryBeginTick { get; private set; }
        internal long LastSyncMemoryEndTick { get; private set; }
        internal long LastSyncSinkRecordBeginTick { get; private set; }
        internal long LastSyncSinkRecordEndTick { get; private set; }
        internal long LastTransformSyncBindingBeginTick { get; private set; }
        internal long LastTransformSyncBindingEndTick { get; private set; }

        private struct CrowdModeTimestampJob : IJob
        {
            [WriteOnly]
            public NativeArray<long> OutEndTick;

            public void Execute()
            {
                OutEndTick[0] = Stopwatch.GetTimestamp();
            }
        }

        private static long IntervalUnionTicks(long b1, long e1, long b2, long e2)
        {
            var len1 = e1 > b1 ? e1 - b1 : 0L;
            var len2 = e2 > b2 ? e2 - b2 : 0L;
            if (len1 == 0L)
            {
                return len2;
            }

            if (len2 == 0L)
            {
                return len1;
            }

            var overlap = math.min(e1, e2) - math.max(b1, b2);
            return overlap > 0L ? len1 + len2 - overlap : len1 + len2;
        }

        private static long IntervalUnionTicks3(long b1, long e1, long b2, long e2, long b3, long e3)
        {
            // Sort up to 3 valid intervals [b, e] and sum merged lengths without heap allocation.
            long s0b = 0L,
                s0e = 0L,
                s1b = 0L,
                s1e = 0L,
                s2b = 0L,
                s2e = 0L;
            var n = 0;
            if (e1 > b1)
            {
                s0b = b1;
                s0e = e1;
                n = 1;
            }

            if (e2 > b2)
            {
                if (n == 0)
                {
                    s0b = b2;
                    s0e = e2;
                }
                else
                {
                    s1b = b2;
                    s1e = e2;
                }

                n++;
            }

            if (e3 > b3)
            {
                if (n == 0)
                {
                    s0b = b3;
                    s0e = e3;
                }
                else if (n == 1)
                {
                    s1b = b3;
                    s1e = e3;
                }
                else
                {
                    s2b = b3;
                    s2e = e3;
                }

                n++;
            }

            if (n == 0)
            {
                return 0L;
            }

            if (n == 1)
            {
                return s0e - s0b;
            }

            if (n == 2)
            {
                return IntervalUnionTicks(s0b, s0e, s1b, s1e);
            }

            if (s1b < s0b)
            {
                (s0b, s1b) = (s1b, s0b);
                (s0e, s1e) = (s1e, s0e);
            }

            if (s2b < s1b)
            {
                (s1b, s2b) = (s2b, s1b);
                (s1e, s2e) = (s2e, s1e);
            }

            if (s1b < s0b)
            {
                (s0b, s1b) = (s1b, s0b);
                (s0e, s1e) = (s1e, s0e);
            }

            var total = 0L;
            var curB = s0b;
            var curE = s0e;
            if (s1b <= curE)
            {
                curE = math.max(curE, s1e);
            }
            else
            {
                total += curE - curB;
                curB = s1b;
                curE = s1e;
            }

            if (s2b <= curE)
            {
                curE = math.max(curE, s2e);
            }
            else
            {
                total += curE - curB;
                curB = s2b;
                curE = s2e;
            }

            return total + (curE - curB);
        }

        private static void AccumulateSurfaceChunkRequest(Dictionary<int3, byte> map, int3 cc, byte slotBit)
        {
            if (map.TryGetValue(cc, out var cur))
            {
                map[cc] = (byte)(cur | slotBit);
            }
            else
            {
                map[cc] = slotBit;
            }
        }

        private static int _nextWorldInstanceId;

        private readonly int _worldId;
        private uint _nextGeneration = 1u;
        private int _frameIndex;
        private long _stepId;
        private float3 _focusPosition;
        private bool _hasFocusPosition;
        private long _transformSyncStepId = -1;
        private long _transformSyncWindowStartTicks;
        private long _transformSyncWindowEndTicks;
        private double _lastTransformSyncMs;
        private long _peakSharedMemoryBytes;
        private long _peakGroundMemoryBytes;
        private long _peakSurfaceMemoryBytes;
        private long _peakAirMemoryBytes;
        private long _peakTotalMemoryBytes;
        private CrowdStepMetrics _lastMetrics;
        private CrowdMeasurementSink? _measurementSink;
        private bool _disposed;

        public CrowdWorldSettings Settings => _settings.Clone();
        internal int WorldInstanceId => _worldId;
        internal long CurrentStepId => _stepId;
        internal CrowdMeasurementSink? MeasurementSink => _measurementSink;

        internal void AttachMeasurementSink(CrowdMeasurementSink? sink)
        {
            _measurementSink = sink;
        }

        public uint WorldVersion => _volume.WorldVersion;
        public int ActiveAgentCount => _groundPool.ActiveCount + _surfacePool.ActiveCount + _airPool.ActiveCount;
        public int ActiveGoalCount => _goalManager.ActiveGoalCount;
        public CrowdStepMetrics LastMetrics => _lastMetrics;
        public CrowdSurfaceAvoidanceTier ActiveSurfaceAvoidanceTier => _surfaceTierController.ActiveTier;
        public float VoxelSize => _volume.VoxelSize;

        internal int WorldId => _worldId;
        internal VoxelVolumeData Volume => _volume;
        internal GroundSparseFlowField GroundField => _groundField;
        internal SurfaceSparseFlowField SurfaceField => _surfaceField;
        internal AirCrowdPlanner AirPlanner => _airPlanner;

        private const float Resolution075Meters = 0.75f;
        private const float Resolution075MaxWidthMeters = 256.0f;
        private const float Resolution075MaxHeightMeters = 64.0f;
        private const float Resolution075MaxDepthMeters = 256.0f;
        private const int Tier1MaxChunkCount = 1024;

        private static VoxelVolumeData ValidateAssetAndCreateVolume(
            NavigationVolumeAsset volumeAsset,
            CrowdWorldSettings? settings
        )
        {
            if (volumeAsset == null)
            {
                throw new ArgumentNullException(nameof(volumeAsset));
            }

            var tier = settings?.MemoryTier ?? CrowdMemoryTier.Tier1Budget64MiB;
            var storedSize = (float3)volumeAsset.WorldBounds.size;
            var checkSize = volumeAsset.HasExplicitLogicalSize ? volumeAsset.LogicalSizeMeters : storedSize;
            var storedChunks = ComputeStoredChunkCount(volumeAsset.VoxelSize, storedSize);
            ValidateCrowdVolumeDimensions(
                volumeAsset.VoxelSize,
                checkSize,
                storedSize,
                volumeAsset.HasExplicitLogicalSize,
                storedChunks,
                tier
            );
            return volumeAsset.CreateRuntimeVolume();
        }

        private static int ComputeStoredChunkCount(float voxelSize, float3 storedSizeMeters)
        {
            if (!math.isfinite(voxelSize) || voxelSize <= 0f)
            {
                return 0;
            }

            var chunkMeters = VoxelGridCoord.ChunkSize * voxelSize;
            var cx = math.max(1, (int)math.ceil(storedSizeMeters.x / chunkMeters));
            var cy = math.max(1, (int)math.ceil(storedSizeMeters.y / chunkMeters));
            var cz = math.max(1, (int)math.ceil(storedSizeMeters.z / chunkMeters));
            return cx * cy * cz;
        }

        private static void ValidateCrowdVolumeDimensions(
            float voxelSize,
            float3 logicalSizeMeters,
            float3 storedSizeMeters,
            bool hasExplicitLogicalSize,
            int storedChunkCount,
            CrowdMemoryTier memoryTier
        )
        {
            if (!math.isfinite(voxelSize) || voxelSize <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(voxelSize),
                    voxelSize,
                    "VoxelSize must be finite and > 0."
                );
            }

            if (
                !math.all(math.isfinite(logicalSizeMeters))
                || logicalSizeMeters.x <= 0f
                || logicalSizeMeters.y <= 0f
                || logicalSizeMeters.z <= 0f
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(logicalSizeMeters),
                    logicalSizeMeters,
                    "Volume logical dimensions must be finite and positive."
                );
            }

            if (
                hasExplicitLogicalSize
                && (
                    logicalSizeMeters.x > storedSizeMeters.x
                    || logicalSizeMeters.y > storedSizeMeters.y
                    || logicalSizeMeters.z > storedSizeMeters.z
                )
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(logicalSizeMeters),
                    logicalSizeMeters,
                    "Explicit logical size cannot exceed stored chunk volume dimensions."
                );
            }

            if (voxelSize == Resolution075Meters)
            {
                var evalSize = hasExplicitLogicalSize ? logicalSizeMeters : storedSizeMeters;
                if (
                    evalSize.x > Resolution075MaxWidthMeters
                    || evalSize.y > Resolution075MaxHeightMeters
                    || evalSize.z > Resolution075MaxDepthMeters
                )
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(logicalSizeMeters),
                        evalSize,
                        "0.75m crowd volume exceeds permitted 256x64x256m bounds."
                    );
                }

                if (memoryTier == CrowdMemoryTier.Tier1Budget64MiB && storedChunkCount > Tier1MaxChunkCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(memoryTier),
                        memoryTier,
                        "0.75m crowd volume exceeding 1,024 stored chunks requires Tier 2 or higher."
                    );
                }
            }
        }

        public CrowdNavigationWorld(
            NavigationVolumeAsset volumeAsset,
            CrowdWorldSettings? settings = null,
            AgentProfile? groundProfile = null,
            AgentProfile? surfaceProfile = null,
            AgentProfile? airProfile = null
        )
            : this(
                ValidateAssetAndCreateVolume(volumeAsset, settings),
                ownsVolume: true,
                borrowedParentWorld: null,
                settings,
                groundProfile,
                surfaceProfile,
                airProfile
            ) { }

        public CrowdNavigationWorld(
            PathfindingWorld pathfindingWorld,
            CrowdWorldSettings? settings = null,
            AgentProfile? groundProfile = null,
            AgentProfile? surfaceProfile = null,
            AgentProfile? airProfile = null
        )
            : this(
                pathfindingWorld != null
                    ? pathfindingWorld.Volume
                    : throw new ArgumentNullException(nameof(pathfindingWorld)),
                ownsVolume: false,
                borrowedParentWorld: pathfindingWorld,
                settings,
                groundProfile,
                surfaceProfile,
                airProfile
            ) { }

        internal CrowdNavigationWorld(
            VoxelVolumeData volume,
            bool ownsVolume,
            CrowdWorldSettings? settings = null,
            AgentProfile? groundProfile = null,
            AgentProfile? surfaceProfile = null,
            AgentProfile? airProfile = null,
            bool buildInitialStaticTopology = true
        )
            : this(
                volume,
                ownsVolume,
                borrowedParentWorld: null,
                settings,
                groundProfile,
                surfaceProfile,
                airProfile,
                buildInitialStaticTopology
            ) { }

        private CrowdNavigationWorld(
            VoxelVolumeData volume,
            bool ownsVolume,
            PathfindingWorld? borrowedParentWorld,
            CrowdWorldSettings? settings,
            AgentProfile? groundProfile,
            AgentProfile? surfaceProfile,
            AgentProfile? airProfile,
            bool buildInitialStaticTopology = true
        )
        {
            _volume = volume ?? throw new ArgumentNullException(nameof(volume));
            _ownsVolume = ownsVolume;
            _borrowedParentWorld = borrowedParentWorld;

            try
            {
                _settings = (settings?.Clone() ?? new CrowdWorldSettings()).Validate();
                var gridDims = _volume.MaxChunk - _volume.MinChunk + new int3(1);
                var storedChunkCount = gridDims.x * gridDims.y * gridDims.z;
                ValidateCrowdVolumeDimensions(
                    _volume.VoxelSize,
                    _volume.LogicalSizeMeters,
                    _volume.StoredSizeMeters,
                    _volume.HasExplicitLogicalSize,
                    storedChunkCount,
                    _settings.MemoryTier
                );
                var wid = Interlocked.Increment(ref _nextWorldInstanceId);
                if (wid == 0)
                {
                    wid = Interlocked.Increment(ref _nextWorldInstanceId);
                }

                _worldId = wid;
                _borrowedParentWorld?.RegisterCrowdBorrower(this);

                var gProfile = groundProfile ?? AgentProfile.Ground();
                var sProfile = surfaceProfile ?? AgentProfile.Surface();
                var aProfile = airProfile ?? AgentProfile.Air();

                _memoryTracker = new CrowdMemoryTracker(_settings.MemoryTier, _settings.EnableGround32x32TileFallback);
                _scratchPool = new CrowdScratchPool();
                _goalManager = new CrowdGoalSlotManager(_settings.MaxGoals);
                _destructionQueue = new CrowdDestructionQueue();
                _budgetScheduler = new CrowdFrameBudgetScheduler(_settings);
                _surfaceTierController = new SurfaceAvoidanceTierController(_settings);

                var initCap = _settings.InitialAgentCapacity;
                _groundHash2D = new CrowdSpatialHashTable(is2D: true, initialCapacity: math.max(64, initCap));
                _surfaceHash3D = new CrowdSpatialHashTable(is2D: false, initialCapacity: math.max(64, initCap / 2));
                _airHash3D = new CrowdSpatialHashTable(is2D: false, initialCapacity: math.max(64, initCap / 3));

                _groundField = new GroundSparseFlowField(
                    _volume,
                    in gProfile,
                    _scratchPool,
                    _memoryTracker.Caps,
                    _settings.EnableGround32x32TileFallback
                );
                _surfaceField = new SurfaceSparseFlowField(
                    _volume,
                    in sProfile,
                    _scratchPool,
                    _memoryTracker.Caps,
                    _settings.EnablePhysicsFootholdRaycast,
                    _settings.SurfacePhysicsLayerMask,
                    _settings.MaxSurfaceChunkRebuildsPerFrame
                );
                _airPlanner = new AirCrowdPlanner(_volume, in aProfile, _scratchPool, _settings.AirMaxExpandedNodes);

                _groundPool = new ModeAgentPool(math.max(64, initCap), LocomotionMode.Ground);
                _surfacePool = new ModeAgentPool(math.max(64, initCap / 2), LocomotionMode.Surface);
                _airPool = new ModeAgentPool(math.max(64, initCap / 3), LocomotionMode.Air);
                _surfaceUniqueRequestsScratch = new Dictionary<int3, byte>(math.max(256, initCap));

                _handles = new List<HandleSlotRecord>(initCap);
                _freeHandleIndices = new Queue<int>(initCap);

                _groundUniqueTilesScratch = new NativeList<int2>(64, Allocator.Persistent);
                _groundUniqueTileSlotMasksScratch = new NativeList<byte>(64, Allocator.Persistent);
                _groundMissingTilesScratch = new NativeList<int2>(32, Allocator.Persistent);
                _groundActiveSlotMaskScratch = new NativeArray<int>(1, Allocator.Persistent);
                _surfaceAgentChunksScratch = new NativeList<int3>(math.max(64, initCap / 2), Allocator.Persistent);
                _surfaceAgentMissingScratch = new NativeList<byte>(math.max(64, initCap / 2), Allocator.Persistent);
                _airConfinedScratch = new NativeList<byte>(math.max(64, initCap / 3), Allocator.Persistent);
                _airDirectLosScratch = new NativeList<byte>(math.max(64, initCap / 3), Allocator.Persistent);
                _airTargetGoalIdScratch = new NativeList<int>(math.max(64, initCap / 3), Allocator.Persistent);
                _airTargetGoalPosScratch = new NativeList<float3>(math.max(64, initCap / 3), Allocator.Persistent);
                _airTargetGoalRadiusScratch = new NativeList<float>(math.max(64, initCap / 3), Allocator.Persistent);
                _groundSnapshotPositions = new NativeList<float3>(initCap, Allocator.Persistent);
                _groundSnapshotVelocities = new NativeList<float3>(initCap, Allocator.Persistent);
                _groundPreEndTickScratch = new NativeArray<long>(1, Allocator.Persistent);
                _surfacePreEndTickScratch = new NativeArray<long>(1, Allocator.Persistent);
                _airPreEndTickScratch = new NativeArray<long>(1, Allocator.Persistent);
                _groundEndTickScratch = new NativeArray<long>(1, Allocator.Persistent);
                _surfaceEndTickScratch = new NativeArray<long>(1, Allocator.Persistent);
                _airEndTickScratch = new NativeArray<long>(1, Allocator.Persistent);

                if (buildInitialStaticTopology)
                {
                    _groundField.BuildInitialAllStaticTiles();
                    _surfaceField.BuildInitialAllStaticChunks();
                    _airPlanner.BuildInitialAllChunks();
                }

                PrewarmBurstJobs();
                RefreshMemoryTracker();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static bool _burstPrewarmed;

        private void PrewarmBurstJobs()
        {
            if (_burstPrewarmed)
            {
                return;
            }

            _burstPrewarmed = true;
            _groundField.PrewarmBurst();
            _surfaceField.PrewarmBurst();
            _airPlanner.PrewarmBurst();

            var f3_0 = new NativeArray<float3>(1, Allocator.TempJob);
            var f3_1 = new NativeArray<float3>(1, Allocator.TempJob);
            var f3_2 = new NativeArray<float3>(1, Allocator.TempJob);
            var f3_3 = new NativeArray<float3>(1, Allocator.TempJob);
            var f3_4 = new NativeArray<float3>(1, Allocator.TempJob);
            var f3_5 = new NativeArray<float3>(1, Allocator.TempJob);
            var f3_6 = new NativeArray<float3>(1, Allocator.TempJob);
            var f1_0 = new NativeArray<float>(1, Allocator.TempJob);
            var f1_1 = new NativeArray<float>(1, Allocator.TempJob);
            var f1_2 = new NativeArray<float>(1, Allocator.TempJob);
            var f1_3 = new NativeArray<float>(1, Allocator.TempJob);
            var b1_0 = new NativeArray<byte>(1, Allocator.TempJob);
            var b1_1 = new NativeArray<byte>(1, Allocator.TempJob);
            var b1_2 = new NativeArray<byte>(1, Allocator.TempJob);
            var b1_3 = new NativeArray<byte>(1, Allocator.TempJob);
            var b1_4 = new NativeArray<byte>(1, Allocator.TempJob);
            var i1_0 = new NativeArray<int>(1, Allocator.TempJob);
            var i1_1 = new NativeArray<int>(1, Allocator.TempJob);
            var i1_2 = new NativeArray<int>(1, Allocator.TempJob);
            var l1 = new NativeArray<long>(1, Allocator.TempJob);
            var i3 = new NativeArray<int3>(1, Allocator.TempJob);
            var ps = new NativeArray<AirAgentPathState>(1, Allocator.TempJob);
            var goals = new NativeArray<CrowdGoalRuntime>(0, Allocator.TempJob);
            var ro = _volume.AsReadOnly();
            try
            {
                var h1 = _groundHash2D.ScheduleRebuild(f3_0, b1_0, 1, 0.5f);
                var h2 = _surfaceHash3D.ScheduleRebuild(f3_1, b1_1, 1, 0.5f);
                JobHandle.CombineDependencies(h1, h2).Complete();

                new BurstGroundPreStepAndStampJob
                {
                    AgentCount = 1,
                    TileDim = _groundField.TileDim,
                    VolumeOrigin = _volume.Origin,
                    InvVoxelSize = _volume.InvVoxelSize,
                    Positions = f3_0,
                    ActiveFlags = b1_0,
                    GoalIds = i1_0,
                    ActiveGoals = goals,
                    TileViews = _groundField.BurstTileViewsReadOnly,
                    AssignedGoalSlots = i1_1,
                    OutUniqueTiles = _groundUniqueTilesScratch,
                    OutUniqueTileSlotMasks = _groundUniqueTileSlotMasksScratch,
                    OutMissingTiles = _groundMissingTilesScratch,
                    OutActiveSlotMask = _groundActiveSlotMaskScratch,
                }
                    .Schedule()
                    .Complete();
                _groundUniqueTilesScratch.Clear();
                _groundUniqueTileSlotMasksScratch.Clear();
                _groundMissingTilesScratch.Clear();
                _groundActiveSlotMaskScratch[0] = 0;

                new BurstSurfaceFootholdAndFlowJob
                {
                    DeltaTime = 0.016f,
                    HasGoals = 0,
                    Volume = ro,
                    ActiveGoals = goals,
                    ChunkViews = _surfaceField.BurstChunkViewsReadOnly,
                    ActiveFlags = b1_0,
                    GoalIds = i1_0,
                    MaxSpeeds = f1_0,
                    StoppingDistances = f1_1,
                    Positions = f3_0,
                    Normals = f3_1,
                    Velocities = f3_2,
                    FallingFlags = b1_1,
                    AssignedGoalSlots = i1_1,
                    NonConnectedMasks = b1_2,
                    DesiredVelocities = f3_3,
                    DistancesToGoal = f1_2,
                    Statuses = b1_3,
                    AgentChunks = i3,
                    AgentChunkMissing = b1_4,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstAirPreStepJob
                {
                    Volume = ro,
                    ActiveGoals = goals,
                    Positions = f3_0,
                    ActiveFlags = b1_0,
                    ReqClearances = b1_1,
                    GoalIds = i1_0,
                    MaxSpeeds = f1_0,
                    StoppingDistances = f1_1,
                    PathStates = ps,
                    Profile = _airPlanner.Profile,
                    HasGoals = 0,
                    FrameIndex = 0,
                    OutIsConfined = b1_2,
                    OutHasDirectLos = b1_3,
                    OutAssignedSlots = i1_1,
                    OutTargetGoalIds = i1_2,
                    OutTargetGoalPos = f3_1,
                    OutTargetGoalRadius = f1_2,
                    OutDesiredVelocities = f3_2,
                    OutDistancesToGoal = f1_3,
                    OutStatuses = b1_4,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstGroundSampleFlowJob
                {
                    TileDim = _groundField.TileDim,
                    MaxStepVoxels = _groundField.MaxStepVoxels,
                    MaxDropVoxels = _groundField.MaxDropVoxels,
                    VolumeOrigin = _volume.Origin,
                    VoxelSize = _volume.VoxelSize,
                    InvVoxelSize = _volume.InvVoxelSize,
                    HasGoals = 0,
                    ActiveGoals = goals,
                    TileViews = _groundField.BurstTileViewsReadOnly,
                    ActiveFlags = b1_0,
                    GoalIds = i1_0,
                    AssignedGoalSlots = i1_1,
                    MaxSpeeds = f1_0,
                    StoppingDistances = f1_1,
                    Positions = f3_0,
                    DesiredVelocities = f3_1,
                    DistancesToGoal = f1_2,
                    Statuses = b1_1,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstGroundCrowdAvoidanceJob
                {
                    Positions = f3_0,
                    Velocities = f3_1,
                    DesiredVelocities = f3_2,
                    Radii = f1_0,
                    Heights = f1_1,
                    MaxSpeeds = f1_2,
                    DistancesToGoal = f1_0,
                    StoppingDistances = f1_1,
                    Priorities = b1_0,
                    ActiveFlags = b1_1,
                    AvoidanceEnabled = b1_2,
                    SortedEntries = _groundHash2D.SortedEntries,
                    CellRanges = _groundHash2D.CellRangesReadOnly,
                    Volume = ro,
                    HasVolume = 0,
                    EnableStaticBoundaryConstraints = 0,
                    MaxStepVoxels = 1,
                    MaxDropVoxels = 1,
                    InvCellSize = 0.5f,
                    DeltaTime = 0.016f,
                    VelocitySmoothing = 0.25f,
                    OpenSpacePersonalSpaceScale = 1f,
                    FrameIndex = 0,
                    OutVelocities = f3_3,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstGroundIntegrateJob
                {
                    DeltaTime = 0.016f,
                    TileDim = _groundField.TileDim,
                    MaxStepVoxels = _groundField.MaxStepVoxels,
                    MaxDropVoxels = _groundField.MaxDropVoxels,
                    VolumeOrigin = _volume.Origin,
                    VoxelSize = _volume.VoxelSize,
                    InvVoxelSize = _volume.InvVoxelSize,
                    Volume = ro,
                    TileViews = _groundField.BurstTileViewsReadOnly,
                    ActiveFlags = b1_0,
                    SolvedVelocities = f3_0,
                    Positions = f3_1,
                    Velocities = f3_2,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstSurfaceOrcaAvoidanceJob
                {
                    Positions = f3_0,
                    Velocities = f3_1,
                    Normals = f3_2,
                    DesiredVelocities = f3_3,
                    Radii = f1_0,
                    MaxSpeeds = f1_1,
                    DistancesToGoal = f1_2,
                    StoppingDistances = f1_0,
                    NonConnectedMasks = b1_0,
                    ActiveFlags = b1_1,
                    AvoidanceEnabled = b1_2,
                    LowAltitudeGroundAvoidanceFlags = b1_3,
                    SortedEntries = _surfaceHash3D.SortedEntries,
                    CellRanges = _surfaceHash3D.CellRangesReadOnly,
                    GroundPositions = f3_4,
                    GroundVelocities = f3_5,
                    GroundRadii = f1_1,
                    GroundSortedEntries = _groundHash2D.SortedEntries,
                    GroundCellRanges = _groundHash2D.CellRangesReadOnly,
                    Volume = ro,
                    HasVolume = 0,
                    EnableStaticBoundaryConstraints = 0,
                    EnableLowAltitudeGroundAvoidance = 0,
                    HasGroundAgents = 0,
                    InvCellSize = 0.5f,
                    GroundInvCellSize = 0.5f,
                    DeltaTime = 0.016f,
                    VelocitySmoothing = 0.25f,
                    OpenSpacePersonalSpaceScale = 1f,
                    FrameIndex = 0,
                    OutVelocities = f3_6,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstSurfaceSoftRepulsionJob
                {
                    Positions = f3_0,
                    Velocities = f3_1,
                    Normals = f3_2,
                    DesiredVelocities = f3_3,
                    Radii = f1_0,
                    MaxSpeeds = f1_1,
                    NonConnectedMasks = b1_0,
                    ActiveFlags = b1_1,
                    AvoidanceEnabled = b1_2,
                    LowAltitudeGroundAvoidanceFlags = b1_3,
                    SortedEntries = _surfaceHash3D.SortedEntries,
                    CellRanges = _surfaceHash3D.CellRangesReadOnly,
                    GroundPositions = f3_4,
                    GroundRadii = f1_2,
                    GroundSortedEntries = _groundHash2D.SortedEntries,
                    GroundCellRanges = _groundHash2D.CellRangesReadOnly,
                    Volume = ro,
                    HasVolume = 0,
                    EnableStaticBoundaryConstraints = 0,
                    EnableLowAltitudeGroundAvoidance = 0,
                    HasGroundAgents = 0,
                    InvCellSize = 0.5f,
                    GroundInvCellSize = 0.5f,
                    VelocitySmoothing = 0.25f,
                    OutVelocities = f3_5,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstSurfaceIntegrateJob
                {
                    DeltaTime = 0.016f,
                    Volume = ro,
                    ActiveFlags = b1_0,
                    FallingFlags = b1_1,
                    Statuses = b1_2,
                    Normals = f3_0,
                    SolvedVelocities = f3_1,
                    Positions = f3_2,
                    Velocities = f3_3,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstAirCrowdAvoidanceJob
                {
                    Positions = f3_0,
                    Velocities = f3_1,
                    DesiredVelocities = f3_2,
                    Radii = f1_0,
                    MaxSpeeds = f1_1,
                    DistancesToGoal = f1_2,
                    StoppingDistances = f1_0,
                    Priorities = b1_0,
                    ActiveFlags = b1_1,
                    AvoidanceEnabled = b1_2,
                    SortedEntries = _airHash3D.SortedEntries,
                    CellRanges = _airHash3D.CellRangesReadOnly,
                    Volume = ro,
                    HasVolume = 0,
                    EnableStaticBoundaryConstraints = 0,
                    HasFocusPosition = 0,
                    FocusPosition = float3.zero,
                    InvCellSize = 0.5f,
                    DeltaTime = 0.016f,
                    VelocitySmoothing = 0.25f,
                    OpenSpacePersonalSpaceScale = 1f,
                    FrameIndex = 0,
                    OutVelocities = f3_3,
                }
                    .Schedule(1, 1)
                    .Complete();

                new BurstAirIntegrateJob
                {
                    DeltaTime = 0.016f,
                    Volume = ro,
                    ActiveFlags = b1_0,
                    SolvedVelocities = f3_0,
                    Positions = f3_1,
                    Velocities = f3_2,
                }
                    .Schedule(1, 1)
                    .Complete();

                new CrowdModeTimestampJob { OutEndTick = l1 }
                    .Schedule()
                    .Complete();
            }
            finally
            {
                f3_0.Dispose();
                f3_1.Dispose();
                f3_2.Dispose();
                f3_3.Dispose();
                f3_4.Dispose();
                f3_5.Dispose();
                f3_6.Dispose();
                f1_0.Dispose();
                f1_1.Dispose();
                f1_2.Dispose();
                f1_3.Dispose();
                b1_0.Dispose();
                b1_1.Dispose();
                b1_2.Dispose();
                b1_3.Dispose();
                b1_4.Dispose();
                i1_0.Dispose();
                i1_1.Dispose();
                i1_2.Dispose();
                l1.Dispose();
                i3.Dispose();
                ps.Dispose();
                goals.Dispose();
            }
        }

        public CrowdAgentHandle AddAgent(in CrowdAgentDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (!descriptor.IsInitialized)
            {
                throw new ArgumentException(
                    "CrowdAgentDescriptor must be constructed via a valid constructor.",
                    nameof(descriptor)
                );
            }

            if (!Enum.IsDefined(typeof(LocomotionMode), descriptor.Mode))
            {
                throw new ArgumentOutOfRangeException(nameof(descriptor), descriptor.Mode, "Invalid LocomotionMode.");
            }

            var pool = GetPool(descriptor.Mode);
            var localIdx = pool.Allocate(in descriptor, _volume.InvVoxelSize);
            var gen = NextGeneration();
            var rec = new HandleSlotRecord
            {
                Mode = descriptor.Mode,
                LocalIndex = localIdx,
                Generation = gen,
                Active = 1,
            };

            if (_freeHandleIndices.Count > 0)
            {
                var handleIdx = _freeHandleIndices.Dequeue();
                _handles[handleIdx] = rec;
                pool.HandleIds[localIdx] = ((long)handleIdx << 32) | gen;
                return new CrowdAgentHandle(_worldId, handleIdx, gen);
            }

            var newHandleIdx = _handles.Count;
            _handles.Add(rec);
            pool.HandleIds[localIdx] = ((long)newHandleIdx << 32) | gen;
            if (descriptor.Mode == LocomotionMode.Surface)
            {
                _surfaceUniqueRequestsScratch.EnsureCapacity(_surfacePool.Length);
            }

            return new CrowdAgentHandle(_worldId, newHandleIdx, gen);
        }

        public bool RemoveAgent(CrowdAgentHandle handle)
        {
            ThrowIfDisposed();
            if (!TryResolveHandle(handle, out var rec))
            {
                return false;
            }

            GetPool(rec.Mode).Free(rec.LocalIndex);
            rec.Active = 0;
            rec.Generation = 0u;
            _handles[handle._index] = rec;
            _freeHandleIndices.Enqueue(handle._index);
            return true;
        }

        public void ClearModeAgents(LocomotionMode mode)
        {
            ThrowIfDisposed();
            if (mode == LocomotionMode.Surface)
            {
                _surfaceField.CancelPendingRaycasts();
            }

            GetPool(mode).Clear();
            for (var i = 0; i < _handles.Count; i++)
            {
                var rec = _handles[i];
                if (rec.Active != 0 && rec.Mode == mode)
                {
                    rec.Active = 0;
                    rec.Generation = 0u;
                    _handles[i] = rec;
                    _freeHandleIndices.Enqueue(i);
                }
            }
        }

        public bool TryGetAgentState(CrowdAgentHandle handle, out CrowdAgentStateSnapshot state)
        {
            ThrowIfDisposed();
            if (!TryResolveHandle(handle, out var rec))
            {
                state = default;
                return false;
            }

            var pool = GetPool(rec.Mode);
            var idx = rec.LocalIndex;
            state = new CrowdAgentStateSnapshot(
                handle,
                rec.Mode,
                (CrowdAgentStatus)pool.Statuses[idx],
                pool.Positions[idx].ToNavVec3(),
                pool.Velocities[idx].ToNavVec3(),
                pool.Normals[idx].ToNavVec3(),
                pool.DistancesToGoal[idx],
                pool.AssignedGoalSlots[idx],
                rec.Mode == LocomotionMode.Surface ? _surfaceTierController.ActiveTier : CrowdSurfaceAvoidanceTier.Orca
            );
            return true;
        }

        public bool SetAgentPosition(CrowdAgentHandle handle, NavVec3 position, NavVec3 surfaceNormal = default)
        {
            ThrowIfDisposed();
            if (!IsFinite(position))
            {
                throw new ArgumentException("Agent position must have finite coordinates.", nameof(position));
            }

            if (!IsFinite(surfaceNormal))
            {
                throw new ArgumentException("Surface normal must have finite coordinates.", nameof(surfaceNormal));
            }

            if (!TryResolveHandle(handle, out var rec))
            {
                return false;
            }

            var pool = GetPool(rec.Mode);
            var idx = rec.LocalIndex;
            pool.Positions[idx] = position.ToFloat3();
            pool.Velocities[idx] = float3.zero;
            if (surfaceNormal.LengthSquared > 1e-6f)
            {
                pool.Normals[idx] = math.normalize(surfaceNormal.ToFloat3());
            }

            if (pool.SurfaceFallingFlags.IsCreated)
            {
                pool.SurfaceFallingFlags[idx] = 0;
            }

            if (pool.AirPathStates.IsCreated)
            {
                pool.AirPathStates[idx] = default;
            }

            return true;
        }

        public bool SetAgentGoal(CrowdAgentHandle handle, int goalId)
        {
            ThrowIfDisposed();
            if (goalId < CrowdAgentDescriptor.SharedAllGoalsSlot)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(goalId),
                    goalId,
                    $"GoalId must be non-negative or SharedAllGoalsSlot ({CrowdAgentDescriptor.SharedAllGoalsSlot})."
                );
            }

            if (!TryResolveHandle(handle, out var rec))
            {
                return false;
            }

            var pool = GetPool(rec.Mode);
            pool.GoalIds[rec.LocalIndex] = goalId;
            return true;
        }

        public void SetGoals(ReadOnlySpan<CrowdGoalDescriptor> goals)
        {
            ThrowIfDisposed();
            if (goals.Length > _settings.MaxGoals)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(goals),
                    goals.Length,
                    $"Goal count exceeds configured MaxGoals ({_settings.MaxGoals})."
                );
            }

            for (var i = 0; i < goals.Length; i++)
            {
                var g = goals[i];
                if (!g.IsInitialized)
                {
                    throw new ArgumentException($"Goal descriptor at index {i} is uninitialized.", nameof(goals));
                }

                for (var j = 0; j < i; j++)
                {
                    if (goals[j].GoalId == g.GoalId)
                    {
                        throw new ArgumentException($"Duplicate GoalId {g.GoalId} in goals list.", nameof(goals));
                    }
                }
            }

            if (goals.Length == 0)
            {
                _goalManager.ClearGoals();
                return;
            }

            var sink = _measurementSink;
            var spanId = sink != null ? sink.NextSpanId() : 0L;
            var frame = sink != null ? Time.frameCount : 0;
            var t0 = sink != null ? Stopwatch.GetTimestamp() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.WarmupMarker, spanId);
            }

            _goalManager.SetGoals(goals);
            sink?.TryExecuteMainInjection(CrowdTraceSite.Warmup, _stepId, frame);

            if (sink != null)
            {
                var t1 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.WarmupMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    spanId,
                    CrowdTraceCategory.Shared,
                    CrowdTraceSite.Warmup,
                    t0,
                    t1,
                    goals.Length
                );
            }
        }

        public void ClearGoals()
        {
            ThrowIfDisposed();
            _goalManager.ClearGoals();
        }

        public void SetFocusPosition(NavVec3 worldPosition)
        {
            ThrowIfDisposed();
            if (!IsFinite(worldPosition))
            {
                throw new ArgumentException("Focus position must have finite coordinates.", nameof(worldPosition));
            }

            _focusPosition = worldPosition.ToFloat3();
            _hasFocusPosition = true;
        }

        public void ClearFocusPosition()
        {
            ThrowIfDisposed();
            _hasFocusPosition = false;
        }

        public void NotifyTerrainChanged(NavBounds worldBounds)
        {
            ThrowIfDisposed();
            if (!IsFinite(worldBounds.Min) || !IsFinite(worldBounds.Max))
            {
                throw new ArgumentException("Terrain bounds must have finite coordinates.", nameof(worldBounds));
            }

            _borrowedParentWorld?.CompletePendingReadsForBorrower();
            _destructionQueue.EnqueueWorldBounds(_volume, worldBounds);
            if (_borrowedParentWorld != null && _destructionQueue.LastTouchedChunks.Length > 0)
            {
                _borrowedParentWorld.NotifyBorrowerVolumeMutated(_destructionQueue.LastTouchedChunks);
            }
        }

        public void CompletePendingPhysicsQueries()
        {
            ThrowIfDisposed();
            var sink = _measurementSink;
            var spanId = sink != null ? sink.NextSpanId() : 0L;
            var frame = sink != null ? Time.frameCount : 0;
            var t0 = sink != null ? Stopwatch.GetTimestamp() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.PostDrainCollectMarker, spanId);
            }

            if (_surfacePool.Length > 0 && _surfacePool.ActiveCount > 0)
            {
                if (sink != null)
                {
                    CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.SurfaceRayCollectMarker, spanId);
                }

                _surfaceField.HarvestDelayedPhysicsRaycasts(
                    _surfacePool.Positions.AsArray(),
                    _surfacePool.Normals.AsArray(),
                    _surfacePool.ActiveFlags.AsArray(),
                    _measurementSink,
                    _stepId
                );

                if (sink != null)
                {
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.SurfaceRayCollectMarker);
                }
            }
            else
            {
                _surfaceField.CancelPendingRaycasts();
            }

            if (sink != null)
            {
                var t1 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.PostDrainCollectMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    spanId,
                    CrowdTraceCategory.Drain,
                    CrowdTraceSite.PostDrainCollect,
                    t0,
                    t1,
                    _surfacePool.ActiveCount
                );
            }
        }

        public bool TryGetAgentAirLosSegment(
            CrowdAgentHandle handle,
            out NavVec3 start,
            out NavVec3 end,
            out uint terrainVersion
        )
        {
            ThrowIfDisposed();
            if (
                TryResolveHandle(handle, out var rec)
                && rec.Mode == LocomotionMode.Air
                && (uint)rec.LocalIndex < (uint)_airDirectLosScratch.Length
                && _airDirectLosScratch[rec.LocalIndex] != 0
                && (uint)rec.LocalIndex < (uint)_airTargetGoalPosScratch.Length
            )
            {
                start = _airPool.Positions[rec.LocalIndex].ToNavVec3();
                end = _airTargetGoalPosScratch[rec.LocalIndex].ToNavVec3();
                terrainVersion = _volume.WorldVersion;
                return true;
            }

            start = default;
            end = default;
            terrainVersion = 0u;
            return false;
        }

        // 2-stage dynamic destruction entry point: Frame-0 immediate Occupancy overwrite + budgeted Stage 2 rebuild.
        public void ApplyBoxDestructionImmediate(
            Vector3 worldMin,
            Vector3 worldMax,
            bool solid = false,
            byte areaId = 0
        )
        {
            ThrowIfDisposed();
            var sink = _measurementSink;
            var spanId = sink != null ? sink.NextSpanId() : 0L;
            var frame = sink != null ? Time.frameCount : 0;
            var t0 = sink != null ? Stopwatch.GetTimestamp() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.DestructionApplyMarker, spanId);
            }

            var ro = _volume.AsReadOnly();
            var vMin = ro.WorldToVoxel(new float3(worldMin.x, worldMin.y, worldMin.z));
            var vMax = ro.WorldToVoxel(new float3(worldMax.x, worldMax.y, worldMax.z));
            var lo = math.min(vMin, vMax);
            var hi = math.max(vMin, vMax);
            _borrowedParentWorld?.CompletePendingReadsForBorrower();
            _destructionQueue.EnqueueBoxDestruction(
                _volume,
                lo,
                hi,
                solid ? VoxelOccupancy.SolidStatic : VoxelOccupancy.Empty,
                areaId
            );
            if (_borrowedParentWorld != null && _destructionQueue.LastTouchedChunks.Length > 0)
            {
                _borrowedParentWorld.NotifyBorrowerVolumeMutated(_destructionQueue.LastTouchedChunks);
            }
            sink?.TryExecuteMainInjection(CrowdTraceSite.DestructionApply, _stepId, frame);

            if (sink != null)
            {
                var t1 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.DestructionApplyMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    spanId,
                    CrowdTraceCategory.Destruction,
                    CrowdTraceSite.DestructionApply,
                    t0,
                    t1,
                    _destructionQueue.PendingChunkCount
                );
            }
        }

        public void CopyGroundFlowOverlay(
            int goalSlot,
            List<(Vector3 Position, Vector3 Direction, float Cost)> destination,
            int stride = 2
        )
        {
            ThrowIfDisposed();
            destination.Clear();
            var tmp = new List<(float3 Position, float3 Direction, float Cost)>(256);
            _groundField.CopySampleFlowVectorsForOverlay(goalSlot, tmp, stride);
            for (var i = 0; i < tmp.Count; i++)
            {
                var item = tmp[i];
                destination.Add(
                    (
                        new Vector3(item.Position.x, item.Position.y, item.Position.z),
                        new Vector3(item.Direction.x, item.Direction.y, item.Direction.z),
                        item.Cost
                    )
                );
            }
        }

        public void CopySurfaceFlowOverlay(
            int goalSlot,
            List<(Vector3 Position, Vector3 Direction, Vector3 Normal, float Cost)> destination,
            int stride = 2
        )
        {
            ThrowIfDisposed();
            destination.Clear();
            var tmp = new List<(float3 Position, float3 Direction, float3 Normal, float Cost)>(256);
            _surfaceField.CopySampleFlowVectorsForOverlay(goalSlot, tmp, stride);
            for (var i = 0; i < tmp.Count; i++)
            {
                var item = tmp[i];
                destination.Add(
                    (
                        new Vector3(item.Position.x, item.Position.y, item.Position.z),
                        new Vector3(item.Direction.x, item.Direction.y, item.Direction.z),
                        new Vector3(item.Normal.x, item.Normal.y, item.Normal.z),
                        item.Cost
                    )
                );
            }
        }

        public void CopyAirPathsOverlay(List<List<Vector3>> destination, int maxPaths = 12)
        {
            ThrowIfDisposed();
            destination.Clear();
            var tmp = new List<List<float3>>(maxPaths);
            _airPlanner.CopyCachedSectorPathsForOverlay(tmp, maxPaths);
            for (var i = 0; i < tmp.Count; i++)
            {
                var src = tmp[i];
                var list = new List<Vector3>(src.Count);
                for (var j = 0; j < src.Count; j++)
                {
                    list.Add(new Vector3(src[j].x, src[j].y, src[j].z));
                }

                destination.Add(list);
            }
        }

        public void WarmOverlayFields(LocomotionMode mode, int maxRegions = 256)
        {
            ThrowIfDisposed();
            if (mode == LocomotionMode.Ground)
            {
                _groundField.WarmAllStaticTilesForOverlay(_goalManager, maxRegions);
            }
            else if (mode == LocomotionMode.Surface)
            {
                _surfaceField.WarmAllStaticChunksForOverlay(_goalManager, maxRegions);
            }
        }

        public bool TryResolveGoalForMode(
            LocomotionMode mode,
            NavVec3 requestedGoal,
            NavVec3 referenceOrigin,
            out NavVec3 resolvedGoal,
            out bool isNearestReachableFallback,
            int snapRadiusCells = 3,
            int maxVerticalSnapCells = 2
        )
        {
            ThrowIfDisposed();
            var req = requestedGoal.ToFloat3();
            var origin = referenceOrigin.ToFloat3();

            if (mode == LocomotionMode.Ground)
            {
                var ok = _groundField.TryResolveGoal(
                    req,
                    origin,
                    snapRadiusCells,
                    maxVerticalSnapCells,
                    out var res,
                    out isNearestReachableFallback
                );
                resolvedGoal = res.ToNavVec3();
                return ok;
            }

            if (mode == LocomotionMode.Surface)
            {
                var ok = _surfaceField.TryResolveGoal(
                    req,
                    snapRadiusCells,
                    maxVerticalSnapCells,
                    out var res,
                    out isNearestReachableFallback
                );
                resolvedGoal = res.ToNavVec3();
                return ok;
            }

            // Air mode: exact/snap empty clear voxel inside volume bounds, otherwise clamp to nearest safe empty voxel
            var ro = _volume.AsReadOnly();
            var reqClear = (byte)math.clamp((int)math.ceil(_airPlanner.Profile.Radius * _volume.InvVoxelSize), 1, 4);
            var reqVoxel = ro.WorldToVoxel(req);
            var r = math.max(0, snapRadiusCells);
            var rv = math.max(0, maxVerticalSnapCells);

            if (ro.IsVoxelInBounds(reqVoxel))
            {
                if (IsSafeAirVoxel(in ro, reqVoxel, reqClear))
                {
                    resolvedGoal = ro.VoxelCenterToWorld(reqVoxel).ToNavVec3();
                    isNearestReachableFallback = false;
                    return true;
                }

                var bestDistSq = float.MaxValue;
                var bestPos = float3.zero;
                var found = false;
                for (var dy = -rv; dy <= rv; dy++)
                {
                    for (var dz = -r; dz <= r; dz++)
                    {
                        for (var dx = -r; dx <= r; dx++)
                        {
                            var cand = reqVoxel + new int3(dx, dy, dz);
                            if (!ro.IsVoxelInBounds(cand) || !IsSafeAirVoxel(in ro, cand, reqClear))
                            {
                                continue;
                            }

                            var wp = ro.VoxelCenterToWorld(cand);
                            var dSq = math.distancesq(wp, req);
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                bestPos = wp;
                                found = true;
                            }
                        }
                    }
                }

                if (found)
                {
                    resolvedGoal = bestPos.ToNavVec3();
                    isNearestReachableFallback = false;
                    return true;
                }
            }

            var minV = _volume.MinChunk * VoxelGridCoord.ChunkSize;
            var maxV = (_volume.MaxChunk + new int3(1, 1, 1)) * VoxelGridCoord.ChunkSize - new int3(1, 1, 1);
            var clamped = math.clamp(reqVoxel, minV, maxV);
            for (var rad = 0; rad <= 16; rad++)
            {
                var bestDistSq = float.MaxValue;
                var bestPos = float3.zero;
                var found = false;
                for (var dy = -rad; dy <= rad; dy++)
                {
                    for (var dz = -rad; dz <= rad; dz++)
                    {
                        for (var dx = -rad; dx <= rad; dx++)
                        {
                            if (math.max(math.abs(dx), math.max(math.abs(dy), math.abs(dz))) != rad)
                            {
                                continue;
                            }

                            var cand = clamped + new int3(dx, dy, dz);
                            if (!ro.IsVoxelInBounds(cand) || !IsSafeAirVoxel(in ro, cand, reqClear))
                            {
                                continue;
                            }

                            var wp = ro.VoxelCenterToWorld(cand);
                            var dSq = math.distancesq(wp, req);
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                bestPos = wp;
                                found = true;
                            }
                        }
                    }
                }

                if (found)
                {
                    resolvedGoal = bestPos.ToNavVec3();
                    isNearestReachableFallback = true;
                    return true;
                }
            }

            resolvedGoal = requestedGoal;
            isNearestReachableFallback = true;
            return false;
        }

        public void CopyModeAgentPositions(LocomotionMode mode, List<Vector3> destination)
        {
            ThrowIfDisposed();
            destination.Clear();
            var pool = GetPool(mode);
            var len = pool.Length;
            for (var i = 0; i < len; i++)
            {
                if (pool.ActiveFlags[i] != 0)
                {
                    var p = pool.Positions[i];
                    destination.Add(new Vector3(p.x, p.y, p.z));
                }
            }
        }

        public void CopyModeAgentNormals(LocomotionMode mode, List<Vector3> destination)
        {
            ThrowIfDisposed();
            destination.Clear();
            var pool = GetPool(mode);
            var len = pool.Length;
            for (var i = 0; i < len; i++)
            {
                if (pool.ActiveFlags[i] != 0)
                {
                    var n = pool.Normals[i];
                    destination.Add(new Vector3(n.x, n.y, n.z));
                }
            }
        }

        private static bool IsSafeAirVoxel(in VoxelVolumeReadOnly ro, int3 voxel, byte reqClearance)
        {
            var cell = ro.GetCell(voxel);
            return cell.IsEmpty && cell.Clearance >= reqClearance;
        }

        public void Step(float deltaTime)
        {
            ThrowIfDisposed();
            if (!float.IsFinite(deltaTime) || deltaTime <= 0f || deltaTime > CrowdWorldSettings.MaxStepDeltaTimeSeconds)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(deltaTime),
                    deltaTime,
                    $"DeltaTime must be finite and within (0, {CrowdWorldSettings.MaxStepDeltaTimeSeconds}]."
                );
            }

            var dt = deltaTime;
            _stepId++;
            _transformSyncStepId = _stepId;
            _transformSyncWindowStartTicks = 0L;
            _transformSyncWindowEndTicks = 0L;
            _lastTransformSyncMs = 0.0;
            LastTransformSyncBindingBeginTick = 0L;
            LastTransformSyncBindingEndTick = 0L;

            var sink = _measurementSink;
            var frame = sink != null ? Time.frameCount : 0;
            var outerSpanId = sink != null ? sink.NextSpanId() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.StepOuterMarker, outerSpanId);
            }

            var stepT0 = Stopwatch.GetTimestamp();

            // Phase 1: Shared preprocess (parallel 3-table spatial hash rebuild + density/EMA decay + budget allocation)
            var sharedSpanId = sink != null ? sink.NextSpanId() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.StepSharedMarker, sharedSpanId);
            }

            var preT0 = stepT0;
            _groundField.BeginFrame();
            _surfaceField.BeginFrame();
            _airPlanner.BeginFrame(dt);

            var invCellSize = 1f / _settings.AvoidanceCellSize;
            var hG = _groundHash2D.ScheduleRebuild(
                _groundPool.Positions.AsArray(),
                _groundPool.ActiveFlags.AsArray(),
                _groundPool.Length,
                invCellSize
            );
            var hS = _surfaceHash3D.ScheduleRebuild(
                _surfacePool.Positions.AsArray(),
                _surfacePool.ActiveFlags.AsArray(),
                _surfacePool.Length,
                invCellSize
            );
            var hA = _airHash3D.ScheduleRebuild(
                _airPool.Positions.AsArray(),
                _airPool.ActiveFlags.AsArray(),
                _airPool.Length,
                invCellSize
            );
            var hDecay = _groundField.ScheduleDecayDensitiesAndUpdatePortalEma();
            JobHandle.ScheduleBatchedJobs();
            JobHandle.CombineDependencies(JobHandle.CombineDependencies(hG, hS, hA), hDecay).Complete();

            _groundField.CompleteDecayDensitiesAndUpdatePortalEma();
            _surfaceField.DecayDensities();

            // Copy fixed Ground state snapshot for race-free parallel Surface low-altitude avoidance
            var gSnapLen = _groundPool.Length;
            if (_groundSnapshotPositions.Length != gSnapLen)
            {
                _groundSnapshotPositions.ResizeUninitialized(gSnapLen);
                _groundSnapshotVelocities.ResizeUninitialized(gSnapLen);
            }

            if (gSnapLen > 0)
            {
                NativeArray<float3>.Copy(_groundPool.Positions.AsArray(), _groundSnapshotPositions.AsArray(), gSnapLen);
                NativeArray<float3>.Copy(
                    _groundPool.Velocities.AsArray(),
                    _groundSnapshotVelocities.AsArray(),
                    gSnapLen
                );
            }

            if (_surfacePool.ActiveCount > 0)
            {
                _surfaceField.HarvestDelayedPhysicsRaycasts(
                    _surfacePool.Positions.AsArray(),
                    _surfacePool.Normals.AsArray(),
                    _surfacePool.ActiveFlags.AsArray(),
                    _measurementSink,
                    _stepId
                );
            }

            var budget = _budgetScheduler.ComputeFrameAllocation(_destructionQueue.PendingChunkCount);
            var preT1 = Stopwatch.GetTimestamp();
            if (sink != null)
            {
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepSharedMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    sharedSpanId,
                    CrowdTraceCategory.Shared,
                    CrowdTraceSite.StepShared,
                    preT0,
                    preT1
                );
            }

            var sharedPreprocessMs = (preT1 - preT0) * TicksToMs;

            // Phase 2: Budgeted dynamic destruction (Stage 2 Burst Chamfer + Ground/Surface 1-ring/Air SVO rebuilds)
            var destSpanId = sink != null ? sink.NextSpanId() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.StepDestructionMarker, destSpanId);
            }

            var destT0 = Stopwatch.GetTimestamp();
            if (_destructionQueue.HasPendingDestruction)
            {
                if (_destructionQueue.ConsumePhysicsSyncNeeded() && _settings.EnablePhysicsFootholdRaycast)
                {
                    Physics.SyncTransforms();
                }

                var batch = _destructionQueue.DequeueRebuildBatch(budget.DestructionChunksBudget);
                if (batch.Length > 0)
                {
                    _volume.RebuildDerivedChunksBurst(batch, syncToStatic: false);
                    _groundField.RebuildForChunks(batch);
                    var oneRing = _destructionQueue.CollectSurfaceOneRing(_volume, batch);
                    _surfaceField.RebuildForChunksWithOneRing(oneRing);
                    _airPlanner.RebuildForChunks(batch);
                }
            }

            var destT1 = Stopwatch.GetTimestamp();
            if (sink != null)
            {
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepDestructionMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    destSpanId,
                    CrowdTraceCategory.Destruction,
                    CrowdTraceSite.StepDestruction,
                    destT0,
                    destT1
                );
            }

            LastDestructionBeginTick = destT0;
            LastDestructionEndTick = destT1;
            var destructionMs = (destT1 - destT0) * TicksToMs;

            // Phase 3..5: True 3-Mode Parallel DAG (Ground / Surface / Air execute concurrently on distinct workers)
            var tierBeforeStep = _surfaceTierController.ActiveTier;
            var executedSurfaceTier = _surfaceTierController.EvaluateBeforeStep(_surfacePool.ActiveCount);

            var gCount = _groundPool.Length;
            var sCount = _surfacePool.Length;
            var aCount = _airPool.Length;
            var gActive = gCount > 0 && _groundPool.ActiveCount > 0;
            var sActive = sCount > 0 && _surfacePool.ActiveCount > 0;
            var aActive = aCount > 0 && _airPool.ActiveCount > 0;

            var hasGoals = _goalManager.ActiveGoalCount > 0;
            var activeGoals = _goalManager.ActiveGoalsArray;
            var ro = _volume.AsReadOnly();

            if (sActive && _surfaceAgentChunksScratch.Length < sCount)
            {
                _surfaceAgentChunksScratch.ResizeUninitialized(sCount);
                _surfaceAgentMissingScratch.ResizeUninitialized(sCount);
            }

            if (aActive && _airConfinedScratch.Length < aCount)
            {
                _airConfinedScratch.ResizeUninitialized(aCount);
                _airDirectLosScratch.ResizeUninitialized(aCount);
                _airTargetGoalIdScratch.ResizeUninitialized(aCount);
                _airTargetGoalPosScratch.ResizeUninitialized(aCount);
                _airTargetGoalRadiusScratch.ResizeUninitialized(aCount);
            }

            // Stage A: Schedule all 3 mode PreStep jobs in parallel with per-mode completion timestamps
            var preStepT0 = Stopwatch.GetTimestamp();
            _groundPreEndTickScratch[0] = preStepT0;
            _surfacePreEndTickScratch[0] = preStepT0;
            _airPreEndTickScratch[0] = preStepT0;
            JobHandle preG = default;
            JobHandle preGDone = default;
            JobHandle preS = default;
            JobHandle preSDone = default;
            JobHandle preA = default;
            JobHandle preADone = default;
            BurstSurfaceFootholdAndFlowJob surfaceFhJob = default;

            if (gActive)
            {
                preG = new BurstGroundPreStepAndStampJob
                {
                    AgentCount = gCount,
                    TileDim = _groundField.TileDim,
                    VolumeOrigin = _volume.Origin,
                    InvVoxelSize = _volume.InvVoxelSize,
                    Positions = _groundPool.Positions.AsArray(),
                    ActiveFlags = _groundPool.ActiveFlags.AsArray(),
                    GoalIds = _groundPool.GoalIds.AsArray(),
                    ActiveGoals = activeGoals,
                    TileViews = _groundField.BurstTileViewsReadOnly,
                    AssignedGoalSlots = _groundPool.AssignedGoalSlots.AsArray(),
                    OutUniqueTiles = _groundUniqueTilesScratch,
                    OutUniqueTileSlotMasks = _groundUniqueTileSlotMasksScratch,
                    OutMissingTiles = _groundMissingTilesScratch,
                    OutActiveSlotMask = _groundActiveSlotMaskScratch,
                }.Schedule();
                preGDone = new CrowdModeTimestampJob { OutEndTick = _groundPreEndTickScratch }.Schedule(preG);
            }

            if (sActive)
            {
                surfaceFhJob = new BurstSurfaceFootholdAndFlowJob
                {
                    DeltaTime = dt,
                    HasGoals = (byte)(hasGoals ? 1 : 0),
                    Volume = ro,
                    ActiveGoals = activeGoals,
                    ChunkViews = _surfaceField.BurstChunkViewsReadOnly,
                    ActiveFlags = _surfacePool.ActiveFlags.AsArray(),
                    GoalIds = _surfacePool.GoalIds.AsArray(),
                    MaxSpeeds = _surfacePool.MaxSpeeds.AsArray(),
                    StoppingDistances = _surfacePool.StoppingDistances.AsArray(),
                    Positions = _surfacePool.Positions.AsArray(),
                    Normals = _surfacePool.Normals.AsArray(),
                    Velocities = _surfacePool.Velocities.AsArray(),
                    FallingFlags = _surfacePool.SurfaceFallingFlags.AsArray(),
                    AssignedGoalSlots = _surfacePool.AssignedGoalSlots.AsArray(),
                    NonConnectedMasks = _surfacePool.NonConnectedMasks.AsArray(),
                    DesiredVelocities = _surfacePool.DesiredVelocities.AsArray(),
                    DistancesToGoal = _surfacePool.DistancesToGoal.AsArray(),
                    Statuses = _surfacePool.Statuses.AsArray(),
                    AgentChunks = _surfaceAgentChunksScratch.AsArray().GetSubArray(0, sCount),
                    AgentChunkMissing = _surfaceAgentMissingScratch.AsArray().GetSubArray(0, sCount),
                };
                preS = surfaceFhJob.Schedule(sCount, 32);
                preSDone = new CrowdModeTimestampJob { OutEndTick = _surfacePreEndTickScratch }.Schedule(preS);
            }

            if (aActive)
            {
                preA = new BurstAirPreStepJob
                {
                    Volume = ro,
                    ActiveGoals = activeGoals,
                    Positions = _airPool.Positions.AsArray(),
                    ActiveFlags = _airPool.ActiveFlags.AsArray(),
                    ReqClearances = _airPool.ReqClearances.AsArray(),
                    GoalIds = _airPool.GoalIds.AsArray(),
                    MaxSpeeds = _airPool.MaxSpeeds.AsArray(),
                    StoppingDistances = _airPool.StoppingDistances.AsArray(),
                    PathStates = _airPool.AirPathStates.AsArray(),
                    Profile = _airPlanner.Profile,
                    HasGoals = (byte)(hasGoals ? 1 : 0),
                    FrameIndex = _frameIndex,
                    OutIsConfined = _airConfinedScratch.AsArray().GetSubArray(0, aCount),
                    OutHasDirectLos = _airDirectLosScratch.AsArray().GetSubArray(0, aCount),
                    OutAssignedSlots = _airPool.AssignedGoalSlots.AsArray(),
                    OutTargetGoalIds = _airTargetGoalIdScratch.AsArray().GetSubArray(0, aCount),
                    OutTargetGoalPos = _airTargetGoalPosScratch.AsArray().GetSubArray(0, aCount),
                    OutTargetGoalRadius = _airTargetGoalRadiusScratch.AsArray().GetSubArray(0, aCount),
                    OutDesiredVelocities = _airPool.DesiredVelocities.AsArray(),
                    OutDistancesToGoal = _airPool.DistancesToGoal.AsArray(),
                    OutStatuses = _airPool.Statuses.AsArray(),
                }.Schedule(aCount, 32);
                preADone = new CrowdModeTimestampJob { OutEndTick = _airPreEndTickScratch }.Schedule(preA);
            }

            if (gActive || sActive || aActive)
            {
                JobHandle.ScheduleBatchedJobs();
            }

            // Stage B: Per-mode pre-step completion + main-thread prep + asynchronous scheduling of all 3 mode chains
            _groundEndTickScratch[0] = 0L;
            _surfaceEndTickScratch[0] = 0L;
            _airEndTickScratch[0] = 0L;

            var groundSpanId = sink != null ? sink.NextSpanId() : 0L;
            var gT0 = preStepT0;
            JobHandle gChain = default;
            JobHandle groundDoneHandle = default;
            var surfaceSpanId = sink != null ? sink.NextSpanId() : 0L;
            var sT0 = preStepT0;
            JobHandle sChain = default;
            JobHandle surfaceDoneHandle = default;
            var airSpanId = sink != null ? sink.NextSpanId() : 0L;
            var aT0 = preStepT0;
            JobHandle aChain = default;
            JobHandle airDoneHandle = default;

            try
            {
                if (gActive)
                {
                    if (sink != null)
                    {
                        CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.StepGroundMarker, groundSpanId);
                    }

                    preGDone.Complete();
                    preG.Complete();
                    gT0 = preStepT0;
                    gChain = ScheduleGroundModeChain(dt, invCellSize, budget, hasGoals, activeGoals, in ro);
                    groundDoneHandle = new CrowdModeTimestampJob { OutEndTick = _groundEndTickScratch }.Schedule(
                        gChain
                    );
                    JobHandle.ScheduleBatchedJobs();
                    if (sink != null)
                    {
                        CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepGroundMarker);
                    }
                }

                if (sActive)
                {
                    if (sink != null)
                    {
                        CrowdMeasurementMarkers.BeginWithSpanId(
                            CrowdMeasurementMarkers.StepSurfaceMarker,
                            surfaceSpanId
                        );
                    }

                    preSDone.Complete();
                    preS.Complete();
                    sT0 = gActive ? Stopwatch.GetTimestamp() : preStepT0;
                    sChain = ScheduleSurfaceModeChain(
                        dt,
                        invCellSize,
                        budget,
                        hasGoals,
                        executedSurfaceTier,
                        surfaceFhJob,
                        in ro
                    );
                    surfaceDoneHandle = new CrowdModeTimestampJob { OutEndTick = _surfaceEndTickScratch }.Schedule(
                        sChain
                    );
                    JobHandle.ScheduleBatchedJobs();
                    if (sink != null)
                    {
                        CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepSurfaceMarker);
                    }
                }

                if (aActive)
                {
                    if (sink != null)
                    {
                        CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.StepAirMarker, airSpanId);
                    }

                    preADone.Complete();
                    preA.Complete();
                    aT0 = (gActive || sActive) ? Stopwatch.GetTimestamp() : preStepT0;
                    aChain = ScheduleAirModeChain(dt, invCellSize, budget, hasGoals, in ro);
                    airDoneHandle = new CrowdModeTimestampJob { OutEndTick = _airEndTickScratch }.Schedule(aChain);
                    JobHandle.ScheduleBatchedJobs();
                    if (sink != null)
                    {
                        CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepAirMarker);
                    }
                }
            }
            finally
            {
                if (gActive || sActive || aActive)
                {
                    JobHandle.CombineDependencies(preGDone, preSDone, preADone).Complete();
                    JobHandle.CombineDependencies(groundDoneHandle, surfaceDoneHandle, airDoneHandle).Complete();
                    groundDoneHandle.Complete();
                    surfaceDoneHandle.Complete();
                    airDoneHandle.Complete();
                    gChain.Complete();
                    sChain.Complete();
                    aChain.Complete();
                }
            }

            var surfacePostT0 = Stopwatch.GetTimestamp();
            if (sActive)
            {
                // Design §3.5: Surface span owns post-join field result commit/invalidation and next raycast scheduling.
                _surfaceField.CompletePendingFieldJobs();
                if (_settings.EnablePhysicsFootholdRaycast)
                {
                    _surfaceField.ScheduleDelayedPhysicsRaycasts(
                        _surfacePool.Positions.AsArray(),
                        _surfacePool.Normals.AsArray(),
                        _surfacePool.ActiveFlags.AsArray(),
                        sCount,
                        _hasFocusPosition,
                        _hasFocusPosition ? _focusPosition : float3.zero
                    );
                }
            }

            var surfacePostT1 = Stopwatch.GetTimestamp();
            LastSurfacePostBeginTick = surfacePostT0;
            LastSurfacePostEndTick = surfacePostT1;

            var joinPostT0 = Stopwatch.GetTimestamp();

            LastGroundPreBeginTick = preStepT0;
            LastGroundPreEndTick = gActive ? math.max(preStepT0, _groundPreEndTickScratch[0]) : preStepT0;
            LastSurfacePreBeginTick = preStepT0;
            LastSurfacePreEndTick = sActive ? math.max(preStepT0, _surfacePreEndTickScratch[0]) : preStepT0;
            LastAirPreBeginTick = preStepT0;
            LastAirPreEndTick = aActive ? math.max(preStepT0, _airPreEndTickScratch[0]) : preStepT0;

            var gT1 = gActive ? math.max(gT0, _groundEndTickScratch[0]) : gT0;
            var sT1 = sActive ? math.max(sT0, _surfaceEndTickScratch[0]) : sT0;
            var aT1 = aActive ? math.max(aT0, _airEndTickScratch[0]) : aT0;

            if (aActive)
            {
                _airPlanner.CommitCompletedQueries();
            }

            if (sink != null)
            {
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    groundSpanId,
                    CrowdTraceCategory.Ground,
                    CrowdTraceSite.StepGround,
                    gT0,
                    gT1,
                    _groundPool.ActiveCount
                );
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    surfaceSpanId,
                    CrowdTraceCategory.Surface,
                    CrowdTraceSite.StepSurface,
                    sT0,
                    sT1,
                    _surfacePool.ActiveCount
                );
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    airSpanId,
                    CrowdTraceCategory.Air,
                    CrowdTraceSite.StepAir,
                    aT0,
                    aT1,
                    _airPool.ActiveCount
                );
            }

            var groundMs = IntervalUnionTicks(LastGroundPreBeginTick, LastGroundPreEndTick, gT0, gT1) * TicksToMs;
            var surfaceMs =
                IntervalUnionTicks3(
                    LastSurfacePreBeginTick,
                    LastSurfacePreEndTick,
                    sT0,
                    sT1,
                    LastSurfacePostBeginTick,
                    LastSurfacePostEndTick
                ) * TicksToMs;
            var airMs = IntervalUnionTicks(LastAirPreBeginTick, LastAirPreEndTick, aT0, aT1) * TicksToMs;

            _surfaceTierController.RecordFrameAndEvaluate(_surfacePool.ActiveCount, surfaceMs);
            var nextSurfaceTier = _surfaceTierController.ActiveTier;
            var switchReason = ClassifySurfaceTierSwitchReason(
                tierBeforeStep,
                executedSurfaceTier,
                nextSurfaceTier,
                _surfacePool.ActiveCount
            );
            var joinPostT1 = Stopwatch.GetTimestamp();
            LastSyncJoinPostBeginTick = joinPostT0;
            LastSyncJoinPostEndTick = joinPostT1;

            // Phase 6: Sync metrics & memory accounting
            var syncSpanId = sink != null ? sink.NextSpanId() : 0L;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.StepSyncMarker, syncSpanId);
            }

            var syncMemoryT0 = Stopwatch.GetTimestamp();
            RefreshMemoryTracker();
            _frameIndex++;
            var syncT1 = Stopwatch.GetTimestamp();
            LastSyncMemoryBeginTick = syncMemoryT0;
            LastSyncMemoryEndTick = syncT1;
            var syncT0 = joinPostT0;
            var sinkRecordT0 = syncT1;
            var sinkRecordT1 = syncT1;
            if (sink != null)
            {
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepSyncMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    syncSpanId,
                    CrowdTraceCategory.Sync,
                    CrowdTraceSite.StepSync,
                    syncT0,
                    syncT1
                );
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.StepOuterMarker);
                sink.RecordSpan(
                    _worldId,
                    _stepId,
                    frame,
                    outerSpanId,
                    CrowdTraceCategory.Outer,
                    CrowdTraceSite.StepOuter,
                    stepT0,
                    syncT1,
                    _groundPool.ActiveCount + _surfacePool.ActiveCount + _airPool.ActiveCount
                );
                sinkRecordT0 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.MeasurementRecordMarker, syncSpanId);
                try
                {
                    sink.RecordResourceFact(
                        new CrowdResourceFactRow
                        {
                            StepId = _stepId,
                            Frame = frame,
                            SharedBytes = _memoryTracker.SharedBytes,
                            GroundBytes = _memoryTracker.GroundBytes,
                            SurfaceBytes = _memoryTracker.SurfaceBytes,
                            AirBytes = _memoryTracker.AirBytes,
                            TotalBytes = _memoryTracker.TotalBytes,
                            PeakTotalBytes = _peakTotalMemoryBytes,
                            GroundActiveTiles = _groundField.ActiveDynamicTileCount,
                            SurfaceActiveChunks = _surfaceField.ActiveDynamicChunkCount,
                            GroundLruEvictions = _groundField.LruEvictionsThisFrame,
                            SurfaceLruEvictions = _surfaceField.LruEvictionsThisFrame,
                        }
                    );
                    var rankStart = sink.BeginGoalRanks();
                    var goalCount = _goalManager.ActiveGoalCount;
                    for (var g = 0; g < goalCount; g++)
                    {
                        var gr = activeGoals[g];
                        sink.RecordGoalRank(_stepId, g + 1, gr.GoalId, gr.Priority);
                    }

                    var rankCount = sink.GoalRankCount - rankStart;
                    var consStart = sink.BeginGoalConsumptions();
                    RecordModeGoalConsumptions(sink, LocomotionMode.Ground, _groundPool, activeGoals, goalCount);
                    RecordModeGoalConsumptions(sink, LocomotionMode.Surface, _surfacePool, activeGoals, goalCount);
                    RecordModeGoalConsumptions(sink, LocomotionMode.Air, _airPool, activeGoals, goalCount);
                    var consCount = sink.GoalConsumptionCount - consStart;

                    sink.RecordConsumptionFact(
                        new CrowdConsumptionFactRow
                        {
                            StepId = _stepId,
                            Frame = frame,
                            ActiveGoalCount = goalCount,
                            GroundAgentCount = _groundPool.ActiveCount,
                            SurfaceAgentCount = _surfacePool.ActiveCount,
                            AirAgentCount = _airPool.ActiveCount,
                            AirQueriesExecuted = _airPlanner.QueriesExecutedThisFrame,
                            AirConfinementEscapes = _airPlanner.EscapesExecutedThisFrame,
                            PendingDestructionChunks = _destructionQueue.PendingChunkCount,
                            ExecutedSurfaceTier = executedSurfaceTier,
                            NextSurfaceTier = nextSurfaceTier,
                            WorldVersion = _volume.WorldVersion,
                            GoalRankStartOffset = rankStart,
                            GoalRankCount = rankCount,
                            GoalConsumptionStartOffset = consStart,
                            GoalConsumptionCount = consCount,
                        }
                    );
                }
                finally
                {
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.MeasurementRecordMarker);
                    sinkRecordT1 = Stopwatch.GetTimestamp();
                }
            }

            LastSyncSinkRecordBeginTick = sinkRecordT0;
            LastSyncSinkRecordEndTick = sinkRecordT1;

            var syncMs = (syncT1 - syncT0) * TicksToMs;
            var totalMs = (syncT1 - stepT0) * TicksToMs;

            _lastMetrics = new CrowdStepMetrics(
                totalStepMs: totalMs,
                sharedPreprocessMs: sharedPreprocessMs,
                destructionMs: destructionMs,
                groundMs: groundMs,
                surfaceMs: surfaceMs,
                airMs: airMs,
                syncMs: syncMs,
                transformSyncMs: _lastTransformSyncMs,
                groundAgentCount: _groundPool.ActiveCount,
                surfaceAgentCount: _surfacePool.ActiveCount,
                airAgentCount: _airPool.ActiveCount,
                groundActiveTileCount: _groundField.ActiveDynamicTileCount,
                surfaceActiveChunkCount: _surfaceField.ActiveDynamicChunkCount,
                airQueriesExecuted: _airPlanner.QueriesExecutedThisFrame,
                airConfinementEscapes: _airPlanner.EscapesExecutedThisFrame,
                groundLruEvictions: _groundField.LruEvictionsThisFrame,
                surfaceLruEvictions: _surfaceField.LruEvictionsThisFrame,
                pendingDestructionChunks: _destructionQueue.PendingChunkCount,
                executedSurfaceAvoidanceTier: executedSurfaceTier,
                surfaceTierSwitchCount: _surfaceTierController.SwitchCount,
                sharedMemoryBytes: _memoryTracker.SharedBytes,
                groundMemoryBytes: _memoryTracker.GroundBytes,
                surfaceMemoryBytes: _memoryTracker.SurfaceBytes,
                airMemoryBytes: _memoryTracker.AirBytes,
                stepId: _stepId,
                nextSurfaceAvoidanceTier: nextSurfaceTier,
                surfaceTierSwitchReason: switchReason,
                syncDispatchAndWaitMs: syncMs,
                sharedPeakMemoryBytes: _peakSharedMemoryBytes,
                groundPeakMemoryBytes: _peakGroundMemoryBytes,
                surfacePeakMemoryBytes: _peakSurfaceMemoryBytes,
                airPeakMemoryBytes: _peakAirMemoryBytes,
                totalPeakMemoryBytes: _peakTotalMemoryBytes
            );
        }

        internal void GetModeSoaReadOnly(
            LocomotionMode mode,
            out NativeArray<float3> positions,
            out NativeArray<float3> velocities,
            out NativeArray<float3> normals,
            out NativeArray<byte> activeFlags,
            out int length
        )
        {
            var pool = GetPool(mode);
            positions = pool.Positions.AsArray();
            velocities = pool.Velocities.AsArray();
            normals = pool.Normals.AsArray();
            activeFlags = pool.ActiveFlags.AsArray();
            length = pool.Length;
        }

        internal NativeArray<long> GetModeAgentIdsReadOnly(LocomotionMode mode)
        {
            return GetPool(mode).HandleIds.AsArray();
        }

        internal bool TryGetLocalAgentInfo(CrowdAgentHandle handle, out LocomotionMode mode, out int localIndex)
        {
            if (TryResolveHandle(handle, out var rec))
            {
                mode = rec.Mode;
                localIndex = rec.LocalIndex;
                return true;
            }

            mode = LocomotionMode.Ground;
            localIndex = -1;
            return false;
        }

        internal void RecordExternalTransformSyncBindingWindow(long stepId, long startTicks, long endTicks)
        {
            if (stepId != _transformSyncStepId || endTicks < startTicks)
            {
                return;
            }

            if (LastTransformSyncBindingBeginTick == 0L || startTicks < LastTransformSyncBindingBeginTick)
            {
                LastTransformSyncBindingBeginTick = startTicks;
            }

            if (endTicks > LastTransformSyncBindingEndTick)
            {
                LastTransformSyncBindingEndTick = endTicks;
            }
        }

        internal void RecordExternalTransformSyncWindow(long stepId, long startTicks, long endTicks)
        {
            if (stepId != _transformSyncStepId || endTicks < startTicks)
            {
                return;
            }

            if (_transformSyncWindowStartTicks == 0L || startTicks < _transformSyncWindowStartTicks)
            {
                _transformSyncWindowStartTicks = startTicks;
            }

            if (endTicks > _transformSyncWindowEndTicks)
            {
                _transformSyncWindowEndTicks = endTicks;
            }

            _lastTransformSyncMs = (_transformSyncWindowEndTicks - _transformSyncWindowStartTicks) * TicksToMs;
            if (_lastMetrics.StepId == stepId)
            {
                _lastMetrics = new CrowdStepMetrics(
                    totalStepMs: _lastMetrics.TotalStepMs,
                    sharedPreprocessMs: _lastMetrics.SharedPreprocessMs,
                    destructionMs: _lastMetrics.DestructionMs,
                    groundMs: _lastMetrics.GroundMs,
                    surfaceMs: _lastMetrics.SurfaceMs,
                    airMs: _lastMetrics.AirMs,
                    syncMs: _lastMetrics.SyncMs,
                    transformSyncMs: _lastTransformSyncMs,
                    groundAgentCount: _lastMetrics.GroundAgentCount,
                    surfaceAgentCount: _lastMetrics.SurfaceAgentCount,
                    airAgentCount: _lastMetrics.AirAgentCount,
                    groundActiveTileCount: _lastMetrics.GroundActiveTileCount,
                    surfaceActiveChunkCount: _lastMetrics.SurfaceActiveChunkCount,
                    airQueriesExecuted: _lastMetrics.AirQueriesExecuted,
                    airConfinementEscapes: _lastMetrics.AirConfinementEscapes,
                    groundLruEvictions: _lastMetrics.GroundLruEvictions,
                    surfaceLruEvictions: _lastMetrics.SurfaceLruEvictions,
                    pendingDestructionChunks: _lastMetrics.PendingDestructionChunks,
                    executedSurfaceAvoidanceTier: _lastMetrics.ExecutedSurfaceAvoidanceTier,
                    surfaceTierSwitchCount: _lastMetrics.SurfaceTierSwitchCount,
                    sharedMemoryBytes: _lastMetrics.SharedMemoryBytes,
                    groundMemoryBytes: _lastMetrics.GroundMemoryBytes,
                    surfaceMemoryBytes: _lastMetrics.SurfaceMemoryBytes,
                    airMemoryBytes: _lastMetrics.AirMemoryBytes,
                    stepId: _lastMetrics.StepId,
                    nextSurfaceAvoidanceTier: _lastMetrics.NextSurfaceAvoidanceTier,
                    surfaceTierSwitchReason: _lastMetrics.SurfaceTierSwitchReason,
                    syncDispatchAndWaitMs: _lastMetrics.SyncDispatchAndWaitMs,
                    sharedPeakMemoryBytes: _lastMetrics.SharedPeakMemoryBytes,
                    groundPeakMemoryBytes: _lastMetrics.GroundPeakMemoryBytes,
                    surfacePeakMemoryBytes: _lastMetrics.SurfacePeakMemoryBytes,
                    airPeakMemoryBytes: _lastMetrics.AirPeakMemoryBytes,
                    totalPeakMemoryBytes: _lastMetrics.TotalPeakMemoryBytes
                );
            }
        }

        private CrowdSurfaceTierSwitchReason ClassifySurfaceTierSwitchReason(
            CrowdSurfaceAvoidanceTier beforeStep,
            CrowdSurfaceAvoidanceTier executed,
            CrowdSurfaceAvoidanceTier next,
            int surfaceAgentCount
        )
        {
            if (executed == CrowdSurfaceAvoidanceTier.SoftRepulsion && beforeStep == CrowdSurfaceAvoidanceTier.Orca)
            {
                return surfaceAgentCount >= _settings.SurfaceAutoSwitchAgentThreshold
                    ? CrowdSurfaceTierSwitchReason.AgentCountThreshold
                    : CrowdSurfaceTierSwitchReason.CpuBudgetExceeded;
            }

            if (next == CrowdSurfaceAvoidanceTier.SoftRepulsion && executed == CrowdSurfaceAvoidanceTier.Orca)
            {
                return CrowdSurfaceTierSwitchReason.CpuBudgetExceeded;
            }

            if (next == CrowdSurfaceAvoidanceTier.Orca && executed == CrowdSurfaceAvoidanceTier.SoftRepulsion)
            {
                return CrowdSurfaceTierSwitchReason.RecoveredToOrca;
            }

            return _stepId == 1 && executed == CrowdSurfaceAvoidanceTier.Orca
                ? CrowdSurfaceTierSwitchReason.InitialOrca
                : CrowdSurfaceTierSwitchReason.None;
        }

        private static bool IsFinite(NavVec3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        private JobHandle ScheduleGroundModeChain(
            float dt,
            float invCellSize,
            CrowdFrameBudgetAllocation budget,
            bool hasGoals,
            NativeArray<CrowdGoalRuntime> activeGoals,
            in VoxelVolumeReadOnly ro
        )
        {
            var count = _groundPool.Length;

            for (var i = 0; i < _groundUniqueTilesScratch.Length; i++)
            {
                var tileCoord = _groundUniqueTilesScratch[i];
                _groundField.RequestTileActive(tileCoord, _groundUniqueTileSlotMasksScratch[i]);
                _groundField.MarkTileDensityStamped(tileCoord);
            }

            JobHandle fieldHandle = default;
            if (hasGoals)
            {
                if (_measurementSink != null)
                {
                    CrowdMeasurementMarkers.BeginWithSpanId(
                        CrowdMeasurementMarkers.GroundFieldUpdateMarker,
                        _measurementSink.NextSpanId()
                    );
                }

                fieldHandle = _groundField.ScheduleUpdateFields(
                    _goalManager,
                    budget.GroundTileRebuildBudget,
                    allowAmortizedDensityRefresh: !budget.AmortizationFrozenForDestruction,
                    activeSlotMask: _groundActiveSlotMaskScratch[0]
                );

                if (_measurementSink != null)
                {
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.GroundFieldUpdateMarker);
                }
            }

            // 2. Burst parallel flow sampling (direct Bresenham LOS inside goal tile + same-layer 2x2 bilinear gradient)
            var sampleHandle = new BurstGroundSampleFlowJob
            {
                TileDim = _groundField.TileDim,
                MaxStepVoxels = _groundField.MaxStepVoxels,
                MaxDropVoxels = _groundField.MaxDropVoxels,
                VolumeOrigin = _volume.Origin,
                VoxelSize = _volume.VoxelSize,
                InvVoxelSize = _volume.InvVoxelSize,
                HasGoals = (byte)(hasGoals ? 1 : 0),
                ActiveGoals = activeGoals,
                TileViews = _groundField.BurstTileViewsReadOnly,
                ActiveFlags = _groundPool.ActiveFlags.AsArray(),
                GoalIds = _groundPool.GoalIds.AsArray(),
                AssignedGoalSlots = _groundPool.AssignedGoalSlots.AsArray(),
                MaxSpeeds = _groundPool.MaxSpeeds.AsArray(),
                StoppingDistances = _groundPool.StoppingDistances.AsArray(),
                Positions = _groundPool.Positions.AsArray(),
                DesiredVelocities = _groundPool.DesiredVelocities.AsArray(),
                DistancesToGoal = _groundPool.DistancesToGoal.AsArray(),
                Statuses = _groundPool.Statuses.AsArray(),
            }.Schedule(count, 32, fieldHandle);

            // 3. Chain Burst 2D XZ ORCA avoidance and Burst position + ground-Y integration asynchronously
            var groundAvoidDep = sampleHandle;
            if (_measurementSink != null)
            {
                groundAvoidDep = _measurementSink.TryScheduleWorkerInjection(
                    CrowdTraceSite.GroundStep,
                    _stepId,
                    Time.frameCount,
                    groundAvoidDep
                );
            }

            var avoidHandle = new BurstGroundCrowdAvoidanceJob
            {
                Positions = _groundPool.Positions.AsArray(),
                Velocities = _groundPool.Velocities.AsArray(),
                DesiredVelocities = _groundPool.DesiredVelocities.AsArray(),
                Radii = _groundPool.Radii.AsArray(),
                Heights = _groundPool.Heights.AsArray(),
                MaxSpeeds = _groundPool.MaxSpeeds.AsArray(),
                DistancesToGoal = _groundPool.DistancesToGoal.AsArray(),
                StoppingDistances = _groundPool.StoppingDistances.AsArray(),
                Priorities = _groundPool.Priorities.AsArray(),
                ActiveFlags = _groundPool.ActiveFlags.AsArray(),
                AvoidanceEnabled = _groundPool.AvoidanceEnabled.AsArray(),
                SortedEntries = _groundHash2D.SortedEntries,
                CellRanges = _groundHash2D.CellRangesReadOnly,
                Volume = ro,
                HasVolume = 1,
                EnableStaticBoundaryConstraints = (byte)(_settings.EnableStaticBoundaryConstraints ? 1 : 0),
                MaxStepVoxels = _groundField.MaxStepVoxels,
                MaxDropVoxels = _groundField.MaxDropVoxels,
                InvCellSize = invCellSize,
                DeltaTime = dt,
                VelocitySmoothing = _settings.VelocitySmoothing,
                OpenSpacePersonalSpaceScale = _settings.OpenSpacePersonalSpaceScale,
                FrameIndex = _frameIndex,
                OutVelocities = _groundPool.SolvedVelocities.AsArray(),
            }.Schedule(count, 32, groundAvoidDep);

            return new BurstGroundIntegrateJob
            {
                DeltaTime = dt,
                TileDim = _groundField.TileDim,
                MaxStepVoxels = _groundField.MaxStepVoxels,
                MaxDropVoxels = _groundField.MaxDropVoxels,
                VolumeOrigin = _volume.Origin,
                VoxelSize = _volume.VoxelSize,
                InvVoxelSize = _volume.InvVoxelSize,
                Volume = ro,
                TileViews = _groundField.BurstTileViewsReadOnly,
                ActiveFlags = _groundPool.ActiveFlags.AsArray(),
                SolvedVelocities = _groundPool.SolvedVelocities.AsArray(),
                Positions = _groundPool.Positions.AsArray(),
                Velocities = _groundPool.Velocities.AsArray(),
            }.Schedule(count, 32, avoidHandle);
        }

        private JobHandle ScheduleSurfaceModeChain(
            float dt,
            float invCellSize,
            CrowdFrameBudgetAllocation budget,
            bool hasGoals,
            CrowdSurfaceAvoidanceTier activeTier,
            BurstSurfaceFootholdAndFlowJob fhJob,
            in VoxelVolumeReadOnly ro
        )
        {
            var count = _surfacePool.Length;

            // Activate any missing chunks or refresh dirty Surface chunks (pre-warm seam neighbors only in compact arenas)
            var hadMissingChunk = false;
            var surfaceSlotMask = 0;
            var allowSeamPrewarm = _surfaceField.StaticChunkCount <= 96;
            _surfaceUniqueRequestsScratch.Clear();
            for (var i = 0; i < count; i++)
            {
                if (_surfacePool.ActiveFlags[i] == 0)
                {
                    continue;
                }

                var slotBit = (byte)(
                    1 << math.clamp(_surfacePool.AssignedGoalSlots[i], 0, CrowdGoalSlotManager.SlotCount - 1)
                );
                surfaceSlotMask |= slotBit;
                var cc = _surfaceAgentChunksScratch[i];
                AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc, slotBit);
                if (allowSeamPrewarm)
                {
                    var localV = VoxelMathUnity.VoxelToLocal(ro.WorldToVoxel(_surfacePool.Positions[i]));
                    if (localV.x <= 1)
                    {
                        AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc + new int3(-1, 0, 0), slotBit);
                    }
                    else if (localV.x >= VoxelGridCoord.ChunkSize - 2)
                    {
                        AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc + new int3(1, 0, 0), slotBit);
                    }

                    if (localV.y <= 1)
                    {
                        AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc + new int3(0, -1, 0), slotBit);
                    }
                    else if (localV.y >= VoxelGridCoord.ChunkSize - 2)
                    {
                        AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc + new int3(0, 1, 0), slotBit);
                    }

                    if (localV.z <= 1)
                    {
                        AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc + new int3(0, 0, -1), slotBit);
                    }
                    else if (localV.z >= VoxelGridCoord.ChunkSize - 2)
                    {
                        AccumulateSurfaceChunkRequest(_surfaceUniqueRequestsScratch, cc + new int3(0, 0, 1), slotBit);
                    }
                }

                if (_surfaceAgentMissingScratch[i] != 0)
                {
                    hadMissingChunk = true;
                }
            }

            foreach (var kvp in _surfaceUniqueRequestsScratch)
            {
                _surfaceField.RequestChunkActive(kvp.Key, kvp.Value);
            }

            JobHandle surfaceAvoidDep = default;
            try
            {
                if (hasGoals)
                {
                    if (_measurementSink != null)
                    {
                        CrowdMeasurementMarkers.BeginWithSpanId(
                            CrowdMeasurementMarkers.SurfaceFieldUpdateMarker,
                            _measurementSink.NextSpanId()
                        );
                    }

                    surfaceAvoidDep = _surfaceField.ScheduleUpdateFields(
                        _goalManager,
                        budget.SurfaceChunkRebuildBudget,
                        allowAmortizedDensityRefresh: !budget.AmortizationFrozenForDestruction,
                        activeSlotMask: surfaceSlotMask
                    );

                    if (_measurementSink != null)
                    {
                        CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.SurfaceFieldUpdateMarker);
                    }

                    if (hadMissingChunk && _surfaceField.LastUpdatedChunkCount > 0)
                    {
                        // Re-sample newly activated chunks asynchronously (flow-only, no double foothold/gravity/dt)
                        fhJob.ChunkViews = _surfaceField.BurstChunkViewsReadOnly;
                        fhJob.ResampleFlowOnly = 1;
                        surfaceAvoidDep = fhJob.Schedule(count, 32, surfaceAvoidDep);
                    }
                }

                // 2. Chain Surface Tier 0 (ORCA) or Tier 1 (Soft Repulsion) avoidance + Burst position integration asynchronously
                if (_measurementSink != null)
                {
                    surfaceAvoidDep = _measurementSink.TryScheduleWorkerInjection(
                        CrowdTraceSite.SurfaceStep,
                        _stepId,
                        Time.frameCount,
                        surfaceAvoidDep
                    );
                }

                var hasGround = (byte)(_groundPool.ActiveCount > 0 ? 1 : 0);
                JobHandle avoidHandle;
                if (activeTier == CrowdSurfaceAvoidanceTier.Orca)
                {
                    avoidHandle = new BurstSurfaceOrcaAvoidanceJob
                    {
                        Positions = _surfacePool.Positions.AsArray(),
                        Velocities = _surfacePool.Velocities.AsArray(),
                        Normals = _surfacePool.Normals.AsArray(),
                        DesiredVelocities = _surfacePool.DesiredVelocities.AsArray(),
                        Radii = _surfacePool.Radii.AsArray(),
                        MaxSpeeds = _surfacePool.MaxSpeeds.AsArray(),
                        DistancesToGoal = _surfacePool.DistancesToGoal.AsArray(),
                        StoppingDistances = _surfacePool.StoppingDistances.AsArray(),
                        NonConnectedMasks = _surfacePool.NonConnectedMasks.AsArray(),
                        ActiveFlags = _surfacePool.ActiveFlags.AsArray(),
                        AvoidanceEnabled = _surfacePool.AvoidanceEnabled.AsArray(),
                        LowAltitudeGroundAvoidanceFlags = _surfacePool.LowAltitudeFlags.AsArray(),
                        SortedEntries = _surfaceHash3D.SortedEntries,
                        CellRanges = _surfaceHash3D.CellRangesReadOnly,
                        GroundPositions = _groundSnapshotPositions.AsArray(),
                        GroundVelocities = _groundSnapshotVelocities.AsArray(),
                        GroundRadii = _groundPool.Radii.AsArray(),
                        GroundSortedEntries = _groundHash2D.SortedEntries,
                        GroundCellRanges = _groundHash2D.CellRangesReadOnly,
                        Volume = ro,
                        HasVolume = 1,
                        EnableStaticBoundaryConstraints = (byte)(_settings.EnableStaticBoundaryConstraints ? 1 : 0),
                        EnableLowAltitudeGroundAvoidance = (byte)(
                            _settings.EnableLowAltitudeGroundSurfaceAvoidance ? 1 : 0
                        ),
                        HasGroundAgents = hasGround,
                        InvCellSize = invCellSize,
                        GroundInvCellSize = invCellSize,
                        DeltaTime = dt,
                        VelocitySmoothing = _settings.VelocitySmoothing,
                        OpenSpacePersonalSpaceScale = _settings.OpenSpacePersonalSpaceScale,
                        FrameIndex = _frameIndex,
                        OutVelocities = _surfacePool.SolvedVelocities.AsArray(),
                    }.Schedule(count, 32, surfaceAvoidDep);
                }
                else
                {
                    avoidHandle = new BurstSurfaceSoftRepulsionJob
                    {
                        Positions = _surfacePool.Positions.AsArray(),
                        Velocities = _surfacePool.Velocities.AsArray(),
                        Normals = _surfacePool.Normals.AsArray(),
                        DesiredVelocities = _surfacePool.DesiredVelocities.AsArray(),
                        Radii = _surfacePool.Radii.AsArray(),
                        MaxSpeeds = _surfacePool.MaxSpeeds.AsArray(),
                        NonConnectedMasks = _surfacePool.NonConnectedMasks.AsArray(),
                        ActiveFlags = _surfacePool.ActiveFlags.AsArray(),
                        AvoidanceEnabled = _surfacePool.AvoidanceEnabled.AsArray(),
                        LowAltitudeGroundAvoidanceFlags = _surfacePool.LowAltitudeFlags.AsArray(),
                        SortedEntries = _surfaceHash3D.SortedEntries,
                        CellRanges = _surfaceHash3D.CellRangesReadOnly,
                        GroundPositions = _groundSnapshotPositions.AsArray(),
                        GroundRadii = _groundPool.Radii.AsArray(),
                        GroundSortedEntries = _groundHash2D.SortedEntries,
                        GroundCellRanges = _groundHash2D.CellRangesReadOnly,
                        Volume = ro,
                        HasVolume = 1,
                        EnableStaticBoundaryConstraints = (byte)(_settings.EnableStaticBoundaryConstraints ? 1 : 0),
                        EnableLowAltitudeGroundAvoidance = (byte)(
                            _settings.EnableLowAltitudeGroundSurfaceAvoidance ? 1 : 0
                        ),
                        HasGroundAgents = hasGround,
                        InvCellSize = invCellSize,
                        GroundInvCellSize = invCellSize,
                        VelocitySmoothing = _settings.VelocitySmoothing,
                        OutVelocities = _surfacePool.SolvedVelocities.AsArray(),
                    }.Schedule(count, 32, surfaceAvoidDep);
                }

                surfaceAvoidDep = avoidHandle;
                return new BurstSurfaceIntegrateJob
                {
                    DeltaTime = dt,
                    Volume = ro,
                    ActiveFlags = _surfacePool.ActiveFlags.AsArray(),
                    FallingFlags = _surfacePool.SurfaceFallingFlags.AsArray(),
                    Statuses = _surfacePool.Statuses.AsArray(),
                    Normals = _surfacePool.Normals.AsArray(),
                    SolvedVelocities = _surfacePool.SolvedVelocities.AsArray(),
                    Positions = _surfacePool.Positions.AsArray(),
                    Velocities = _surfacePool.Velocities.AsArray(),
                }.Schedule(count, 32, avoidHandle);
            }
            catch
            {
                surfaceAvoidDep.Complete();
                throw;
            }
        }

        private JobHandle ScheduleAirModeChain(
            float dt,
            float invCellSize,
            CrowdFrameBudgetAllocation budget,
            bool hasGoals,
            in VoxelVolumeReadOnly ro
        )
        {
            var count = _airPool.Length;

            // Queue confinement escapes only for confined agents, and Sector Path Sharing only for non-LOS agents
            var anyConfined = false;
            for (var i = 0; i < count; i++)
            {
                if (_airPool.ActiveFlags[i] == 0)
                {
                    continue;
                }

                if (_airConfinedScratch[i] != 0)
                {
                    _airPlanner.QueueConfinementEscape(i, _airPool.Positions[i], _airPool.ReqClearances[i]);
                    anyConfined = true;
                    continue;
                }

                if (_airDirectLosScratch[i] != 0 || !hasGoals)
                {
                    continue;
                }

                var pos = _airPool.Positions[i];
                var goalPos = _airTargetGoalPosScratch[i];
                var goalRadius = _airTargetGoalRadiusScratch[i];
                // Key Air Sector Path Sharing by target GoalId (not 5-slot flow index) so 5..16 overflow goals never thrash cache
                var targetGoalId = _airTargetGoalIdScratch[i];
                var pathState = _airPool.AirPathStates[i];
                var hasDir = _airPlanner.TryComputeDesiredDirection(
                    pos,
                    goalPos,
                    targetGoalId,
                    _airPool.ReqClearances[i],
                    ref pathState,
                    dt,
                    budget.AirQueryBudget,
                    out var desiredDir,
                    out var distToGoal,
                    out var waiting,
                    skipDirectLosCheck: true
                );
                _airPool.AirPathStates[i] = pathState;
                _airPool.DistancesToGoal[i] = distToGoal;

                var stopRadius = math.max(_airPool.StoppingDistances[i], goalRadius + DefaultArrivalRadiusMargin);
                if (distToGoal <= stopRadius)
                {
                    _airPool.DesiredVelocities[i] = float3.zero;
                    _airPool.Statuses[i] = (byte)CrowdAgentStatus.Arrived;
                }
                else if (hasDir)
                {
                    _airPool.DesiredVelocities[i] = desiredDir * _airPool.MaxSpeeds[i];
                    _airPool.Statuses[i] = (byte)CrowdAgentStatus.Moving;
                }
                else
                {
                    _airPool.DesiredVelocities[i] = float3.zero;
                    _airPool.Statuses[i] = (byte)(
                        waiting ? CrowdAgentStatus.WaitingForPath : CrowdAgentStatus.Unreachable
                    );
                }
            }

            JobHandle escapeApplyHandle = default;
            if (anyConfined)
            {
                var escapeHandle = _airPlanner.ScheduleQueuedConfinementEscapes(default, out var escapeResults);
                escapeApplyHandle = new BurstAirApplyConfinementEscapeJob
                {
                    Volume = ro,
                    BlendAlpha = DefaultAirConfinementBlend,
                    EscapeResults = escapeResults,
                    Positions = _airPool.Positions.AsArray(),
                    DesiredVelocities = _airPool.DesiredVelocities.AsArray(),
                    Statuses = _airPool.Statuses.AsArray(),
                }.Schedule(escapeHandle);
            }

            JobHandle queryHandle = default;
            if (_airPlanner.HasPendingQueries)
            {
                if (_measurementSink != null)
                {
                    CrowdMeasurementMarkers.BeginWithSpanId(
                        CrowdMeasurementMarkers.AirQueryQueueMarker,
                        _measurementSink.NextSpanId()
                    );
                }

                queryHandle = _airPlanner.ScheduleQueuedQueries(default);

                if (_measurementSink != null)
                {
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.AirQueryQueueMarker);
                }
            }

            // 3. Chain Dedicated Air 3D ORCA LOD + Burst parallel integration asynchronously
            JobHandle airAvoidDep = escapeApplyHandle;
            if (_measurementSink != null)
            {
                airAvoidDep = _measurementSink.TryScheduleWorkerInjection(
                    CrowdTraceSite.AirStep,
                    _stepId,
                    Time.frameCount,
                    airAvoidDep
                );
            }

            var avoidHandle = new BurstAirCrowdAvoidanceJob
            {
                Positions = _airPool.Positions.AsArray(),
                Velocities = _airPool.Velocities.AsArray(),
                DesiredVelocities = _airPool.DesiredVelocities.AsArray(),
                Radii = _airPool.Radii.AsArray(),
                MaxSpeeds = _airPool.MaxSpeeds.AsArray(),
                DistancesToGoal = _airPool.DistancesToGoal.AsArray(),
                StoppingDistances = _airPool.StoppingDistances.AsArray(),
                Priorities = _airPool.Priorities.AsArray(),
                ActiveFlags = _airPool.ActiveFlags.AsArray(),
                AvoidanceEnabled = _airPool.AvoidanceEnabled.AsArray(),
                SortedEntries = _airHash3D.SortedEntries,
                CellRanges = _airHash3D.CellRangesReadOnly,
                Volume = ro,
                HasVolume = 1,
                EnableStaticBoundaryConstraints = (byte)(_settings.EnableStaticBoundaryConstraints ? 1 : 0),
                HasFocusPosition = (byte)(_hasFocusPosition ? 1 : 0),
                FocusPosition = _focusPosition,
                InvCellSize = invCellSize,
                DeltaTime = dt,
                VelocitySmoothing = _settings.VelocitySmoothing,
                OpenSpacePersonalSpaceScale = _settings.OpenSpacePersonalSpaceScale,
                FrameIndex = _frameIndex,
                OutVelocities = _airPool.SolvedVelocities.AsArray(),
            }.Schedule(count, 32, airAvoidDep);

            var airIntegrateHandle = new BurstAirIntegrateJob
            {
                DeltaTime = dt,
                Volume = ro,
                ActiveFlags = _airPool.ActiveFlags.AsArray(),
                SolvedVelocities = _airPool.SolvedVelocities.AsArray(),
                Positions = _airPool.Positions.AsArray(),
                Velocities = _airPool.Velocities.AsArray(),
            }.Schedule(count, 32, avoidHandle);

            return JobHandle.CombineDependencies(queryHandle, airIntegrateHandle);
        }

        private void RecordModeGoalConsumptions(
            CrowdMeasurementSink sink,
            LocomotionMode mode,
            ModeAgentPool pool,
            NativeArray<CrowdGoalRuntime> activeGoals,
            int goalCount
        )
        {
            if (pool.ActiveCount == 0 || goalCount <= 0)
            {
                return;
            }

            // Record per-goal representative agent and consuming count for every active goal rank (1..16) with 0 GC.
            for (var g = 0; g < goalCount; g++)
            {
                var goalId = activeGoals[g].GoalId;
                var rank = g + 1;
                var firstAgentId = 0L;
                var firstAssignedSlot = -1;
                var firstEffectiveGoalId = -1;
                var consumingCount = 0;

                for (var i = 0; i < pool.Length; i++)
                {
                    if (pool.ActiveFlags[i] == 0 || pool.GoalIds[i] != goalId)
                    {
                        continue;
                    }

                    consumingCount++;
                    if (firstAgentId == 0L)
                    {
                        firstAgentId = pool.HandleIds[i];
                        firstAssignedSlot = pool.AssignedGoalSlots[i];
                        if (mode == LocomotionMode.Air && i < _airTargetGoalIdScratch.Length)
                        {
                            firstEffectiveGoalId = _airTargetGoalIdScratch[i];
                        }
                        else
                        {
                            firstEffectiveGoalId = goalId;
                        }
                    }
                }

                if (consumingCount > 0)
                {
                    sink.RecordGoalConsumption(
                        new CrowdGoalConsumptionRow
                        {
                            StepId = _stepId,
                            AgentId = firstAgentId,
                            Mode = mode,
                            RequestedGoalId = goalId,
                            AssignedSlot = firstAssignedSlot,
                            EffectiveGoalId = firstEffectiveGoalId,
                            GoalRank = rank,
                            ConsumingAgentCount = consumingCount,
                            ConsumedWorldVersion = _volume.WorldVersion,
                        }
                    );
                }
            }
        }

        private bool TryResolveGoalWorld(int goalId, float3 agentPos, out float3 goalPos, out float radius)
        {
            if (goalId >= 0 && _goalManager.TryGetGoalPosition(goalId, out goalPos, out radius))
            {
                return true;
            }

            return _goalManager.TryGetNearestGoal(agentPos, out _, out goalPos, out radius);
        }

        private float ResolveGoalStopRadius(int goalId, float3 agentPos, float agentStoppingDist)
        {
            if (TryResolveGoalWorld(goalId, agentPos, out _, out var goalRadius))
            {
                return math.max(agentStoppingDist, goalRadius + DefaultArrivalRadiusMargin);
            }

            return agentStoppingDist;
        }

        private void RefreshMemoryTracker()
        {
            var sharedBytes =
                _volume.EstimateNativeMemoryBytes()
                + _scratchPool.AllocatedBytes
                + _goalManager.EstimateNativeMemoryBytes()
                + _destructionQueue.EstimateNativeMemoryBytes()
                + _groundHash2D.EstimateNativeMemoryBytes()
                + _surfaceHash3D.EstimateNativeMemoryBytes()
                + _airHash3D.EstimateNativeMemoryBytes()
                + _groundPool.EstimateNativeMemoryBytes()
                + _surfacePool.EstimateNativeMemoryBytes()
                + _airPool.EstimateNativeMemoryBytes();

            _memoryTracker.SetSubsystemBytes(
                sharedBytes,
                _groundField.TotalMemoryBytes,
                _surfaceField.TotalMemoryBytes,
                _airPlanner.TotalMemoryBytes
            );

            if (_memoryTracker.SharedBytes > _peakSharedMemoryBytes)
            {
                _peakSharedMemoryBytes = _memoryTracker.SharedBytes;
            }

            if (_memoryTracker.GroundBytes > _peakGroundMemoryBytes)
            {
                _peakGroundMemoryBytes = _memoryTracker.GroundBytes;
            }

            if (_memoryTracker.SurfaceBytes > _peakSurfaceMemoryBytes)
            {
                _peakSurfaceMemoryBytes = _memoryTracker.SurfaceBytes;
            }

            if (_memoryTracker.AirBytes > _peakAirMemoryBytes)
            {
                _peakAirMemoryBytes = _memoryTracker.AirBytes;
            }

            var simultaneousTotal =
                _memoryTracker.SharedBytes
                + _memoryTracker.GroundBytes
                + _memoryTracker.SurfaceBytes
                + _memoryTracker.AirBytes;
            if (simultaneousTotal > _peakTotalMemoryBytes)
            {
                _peakTotalMemoryBytes = simultaneousTotal;
            }
        }

        private ModeAgentPool GetPool(LocomotionMode mode) =>
            mode switch
            {
                LocomotionMode.Ground => _groundPool,
                LocomotionMode.Surface => _surfacePool,
                _ => _airPool,
            };

        private bool TryResolveHandle(CrowdAgentHandle handle, out HandleSlotRecord record)
        {
            if (handle.IsValid && handle._worldId == _worldId && (uint)handle._index < (uint)_handles.Count)
            {
                var r = _handles[handle._index];
                if (r.Active != 0 && r.Generation == handle._generation)
                {
                    record = r;
                    return true;
                }
            }

            record = default;
            return false;
        }

        private uint NextGeneration()
        {
            var g = _nextGeneration++;
            if (g == 0u)
            {
                g = _nextGeneration++;
            }

            return g;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(CrowdNavigationWorld));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _borrowedParentWorld?.UnregisterCrowdBorrower(this);
            _airPlanner?.Dispose();
            _surfaceField?.Dispose();
            _groundField?.Dispose();
            _airPool?.Dispose();
            _surfacePool?.Dispose();
            _groundPool?.Dispose();
            _airHash3D?.Dispose();
            _surfaceHash3D?.Dispose();
            _groundHash2D?.Dispose();
            _destructionQueue?.Dispose();
            _goalManager?.Dispose();
            _scratchPool?.Dispose();
            if (_groundUniqueTilesScratch.IsCreated)
            {
                _groundUniqueTilesScratch.Dispose();
            }

            if (_groundUniqueTileSlotMasksScratch.IsCreated)
            {
                _groundUniqueTileSlotMasksScratch.Dispose();
            }

            if (_groundMissingTilesScratch.IsCreated)
            {
                _groundMissingTilesScratch.Dispose();
            }

            if (_groundActiveSlotMaskScratch.IsCreated)
            {
                _groundActiveSlotMaskScratch.Dispose();
            }

            if (_surfaceAgentChunksScratch.IsCreated)
            {
                _surfaceAgentChunksScratch.Dispose();
            }

            if (_surfaceAgentMissingScratch.IsCreated)
            {
                _surfaceAgentMissingScratch.Dispose();
            }

            if (_airConfinedScratch.IsCreated)
            {
                _airConfinedScratch.Dispose();
            }

            if (_airDirectLosScratch.IsCreated)
            {
                _airDirectLosScratch.Dispose();
            }

            if (_airTargetGoalIdScratch.IsCreated)
            {
                _airTargetGoalIdScratch.Dispose();
            }

            if (_airTargetGoalPosScratch.IsCreated)
            {
                _airTargetGoalPosScratch.Dispose();
            }

            if (_airTargetGoalRadiusScratch.IsCreated)
            {
                _airTargetGoalRadiusScratch.Dispose();
            }

            if (_groundSnapshotPositions.IsCreated)
            {
                _groundSnapshotPositions.Dispose();
            }

            if (_groundSnapshotVelocities.IsCreated)
            {
                _groundSnapshotVelocities.Dispose();
            }

            if (_groundPreEndTickScratch.IsCreated)
            {
                _groundPreEndTickScratch.Dispose();
            }

            if (_surfacePreEndTickScratch.IsCreated)
            {
                _surfacePreEndTickScratch.Dispose();
            }

            if (_airPreEndTickScratch.IsCreated)
            {
                _airPreEndTickScratch.Dispose();
            }

            if (_groundEndTickScratch.IsCreated)
            {
                _groundEndTickScratch.Dispose();
            }

            if (_surfaceEndTickScratch.IsCreated)
            {
                _surfaceEndTickScratch.Dispose();
            }

            if (_airEndTickScratch.IsCreated)
            {
                _airEndTickScratch.Dispose();
            }

            if (_ownsVolume)
            {
                _volume.Dispose();
            }
        }
    }
}
