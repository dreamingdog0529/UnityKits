using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal enum CrowdInjectionSite : int
    {
        None = 0,
        Warmup = 1,
        DestructionApply = 2,
        GroundStep = 3,
        SurfaceStep = 4,
        AirStep = 5,
        PostDrainCollect = 6,
        TransformSync = 7,
    }

    internal enum CrowdGcAttribution : int
    {
        Unknown = 0,
        TargetMain = 1,
        TargetJob = 2,
        ProvenBackground = 3,
    }

    internal enum CrowdNativeEventKind : int
    {
        None = 0,
        Allocate = 1,
        ReallocateNew = 2,
        Free = 3,
        BorrowAlias = 4,
        ReturnBorrow = 5,
    }

    internal enum CrowdLogicalBoundsSource : byte
    {
        Unknown = 0,
        ExplicitBounds = 1,
        VolumeBaker = 2,
        AssetMetadata = 3,
        LegacyDemoCompat = 4,
        FallbackStorageBounds = 5,
    }

    internal enum CrowdSearchStopReason : int
    {
        None = 0,
        ReachedGoal = 1,
        FrontierEmpty = 2,
        DiscoveryFull = 3,
        ProbeFull = 4,
        HeapFull = 5,
        ExpansionLimit = 6,
        RestoreInvalid = 7,
        OutputPartial = 8,
    }

    internal struct StepKey
    {
        public int WorldId;
        public long StepId;
    }

    internal struct JobKey
    {
        public StepKey Step;
        public ulong JobId;
        public int Batch;
        public LocomotionMode Mode;
        public CrowdTraceCategory Category;
    }

    internal struct SpanRow
    {
        public JobKey Job;
        public long SpanId;
        public long ParentSpanId;
        public long Frame;
        public long BeginTick;
        public long EndTick;
        public long Hz;
        public int Site;
        public int FirstEdge;
        public int EdgeCount;
        public int FirstIndex;
        public int Count;
        public byte HasInterval;
    }

    internal struct JobEdge
    {
        public ulong Predecessor;
        public ulong Successor;
    }

    internal struct TraceToken
    {
        public long SpanBase;
        public ulong JobId;
        public int Site;
    }

    internal struct ThreadTotal
    {
        public ulong Sequence;
        public ulong Bytes;
        public ulong Count;
    }

    internal struct GcRow
    {
        public long Frame;
        public long SpanId;
        public long StartNs;
        public long DurationNs;
        public long Bytes;
        public ulong ThreadId;
        public ulong JobId;
        public int Sample;
        public int Parent;
        public int Batch;
        public int StackRef;
        public int Attribution;
    }

    internal struct NativeRow
    {
        public ulong Order;
        public ulong PhysicalId;
        public ulong BackingId;
        public ulong Replaces;
        public ulong BorrowId;
        public long Tick;
        public long Requested;
        public long CapacityBytes;
        public long Reserved;
        public long Padding;
        public long Overhead;
        public CrowdMemoryOwner Owner;
        public int Site;
        public int Event;
        public int Generation;
    }

    internal struct LogicalBounds
    {
        public float3 GridOrigin;
        public float3 Min;
        public float3 Size;
        public float Cell;
        public int3 MinChunk;
        public int3 MaxChunk;
        public byte Source;
    }

    internal struct ChunkStamp
    {
        public int3 Coord;
        public ulong Mutation;
        public ulong Occupancy;
        public ulong Area;
        public ulong Derived;
        public long OldestTick;
        public long FirstFrame;
        public uint Required;
        public uint Consumed;
    }

    internal struct ScratchLease
    {
        public LocomotionMode Mode;
        public int LocalSlot;
        public uint Generation;
        public JobHandle LastUse;
    }

    internal struct StepRead
    {
        public StepKey Key;
        public float Dt;
        public ulong TerrainEpoch;
        public NativeArray<float3> Positions;
        public NativeArray<float3> Velocities;
        public NativeArray<float3> GroundPositions;
        public NativeArray<float3> GroundVelocities;
        public NativeArray<byte> Active;
        public NativeArray<uint> Generations;
        public VoxelVolumeReadOnly Volume;
    }

    internal struct StepWrite
    {
        public NativeArray<float3> Positions;
        public NativeArray<float3> Velocities;
        public NativeArray<float3> Normals;
        public NativeArray<byte> Statuses;
    }

    internal struct ModeTickets
    {
        public JobKey Terminal;
        public JobHandle WorkDone;
        public JobHandle DeferredReadDone;
    }

    internal struct DemandRow
    {
        public StepKey Input;
        public StepKey Used;
        public ulong WireId;
        public ulong ReuseId;
        public ulong Presence;
        public ulong PositionRevision;
        public ulong SeedRevision;
        public ulong ConsumedRevision;
        public int Index;
        public int GoalId;
        public int Rank;
        public int Slot;
        public int ActualGoalId;
        public int Mode;
        public uint Generation;
        public long FirstTick;
        public long ConsumeTick;
        public long FirstFrame;
        public long ConsumeFrame;
    }

    internal struct SearchRow
    {
        public ulong WireId;
        public ulong ReuseId;
        public ulong Attempt;
        public int Discovered;
        public int Expanded;
        public int MaxProbes;
        public int HeapPeak;
        public int ParentHops;
        public int Restored;
        public int Written;
        public int StopReason;
        public int StartNode;
        public int LastNode;
        public byte FullyRestored;
        public byte Consumed;
    }

    internal struct MutationIssue
    {
        public ChunkStamp Stamp;
        public long FrameToken;
        public uint BodyMask;
        public uint AreaOnlyMask;
        public uint BoundaryMask;
    }

    internal interface ICrowdModeSchedule
    {
        void Prepare(in StepRead read, ref StepWrite output);
        ModeTickets Schedule(in StepRead read, ref StepWrite output, JobHandle ready);
        void Publish(in ModeTickets work, in StepWrite output);
    }

    internal interface IVolumeMutationSink
    {
        JobHandle Readers();
        void Invalidate(ulong mutation, ReadOnlySpan<ChunkStamp> dirty);
        void PublishDerived(ulong mutation, ReadOnlySpan<ChunkStamp> ready);
    }

    internal interface ICrowdMeasurement
    {
        TraceToken Reserve(in JobKey job, ReadOnlySpan<ulong> dependencies, int count);
        JobHandle StampEnd(TraceToken token, JobHandle actualWork);
        JobHandle InjectOnce(TraceToken token, JobHandle before);
        void SealStep(StepKey key, long outerStart, long outerEnd);
    }

    internal interface IVolumeMutation
    {
        ulong ApplyBox(int world, long frame, int3 lo, int3 hi, byte occupancy, byte area);
        void Notify(int world, long frame, int3 lo, int3 hi);
        int Process(long frame, Span<ChunkStamp> issued);
    }

    internal interface IAuditRows
    {
        void Demand(in DemandRow row);
        void Search(in SearchRow row);
        void Issue(in MutationIssue row);
    }
}
