using System;
using System.Diagnostics;
using System.Threading;
using Unity.Collections;
using Unity.Jobs;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal enum CrowdTraceCategory : byte
    {
        None = 0,
        Outer = 1,
        Shared = 2,
        Destruction = 3,
        Ground = 4,
        Surface = 5,
        Air = 6,
        Sync = 7,
        TransformSync = 8,
        Drain = 9,
        Calibration = 10,
    }

    internal enum CrowdTraceSite : byte
    {
        None = 0,
        Warmup = 1,
        DestructionApply = 2,
        GroundStep = 3,
        SurfaceStep = 4,
        AirStep = 5,
        PostDrainCollect = 6,
        TransformSync = 7,
        StepOuter = 8,
        StepShared = 9,
        StepDestruction = 10,
        StepGround = 11,
        StepSurface = 12,
        StepAir = 13,
        StepSync = 14,
        StepDrain = 15,
        DelayedControl = 16,
        FinalDrainControl = 17,
    }

    internal struct CrowdMeasurementSpanRow
    {
        public int WorldId;
        public long StepId;
        public int Frame;
        public long SpanId;
        public CrowdTraceCategory Category;
        public CrowdTraceSite Site;
        public long BeginTick;
        public long EndTick;
        public long Hz;
        public int ThreadId;
        public byte Executed;
        public byte IsReservedOnly;
        public int Count;
    }

    internal struct CrowdJobExecutionRow
    {
        public int WorldId;
        public long StepId;
        public int Frame;
        public long JobId;
        public long SpanId;
        public CrowdTraceCategory Category;
        public CrowdTraceSite Site;
        public long ReservedTick;
        public long BeginTick;
        public long EndTick;
        public long Hz;
        public int ThreadId;
        public int MainThreadId;
        public byte ExecutedOnWorker;
        public byte Executed;
        public byte IsActualJob;
        public byte IsReservedOnly;
        public int ItemCount;
    }

    internal struct CrowdResourceFactRow
    {
        public long StepId;
        public int Frame;
        public long SharedBytes;
        public long GroundBytes;
        public long SurfaceBytes;
        public long AirBytes;
        public long TotalBytes;
        public long PeakTotalBytes;
        public int GroundActiveTiles;
        public int SurfaceActiveChunks;
        public int GroundLruEvictions;
        public int SurfaceLruEvictions;
    }

    internal struct CrowdSyncFactRow
    {
        public long StepId;
        public int Frame;
        public long SpanId;
        public LocomotionMode Mode;
        public int ExpectedAgentCount;
        public int SyncedAgentCount;
        public int TransformArrayLength;
        public int TargetIdMismatchCount;
        public long BeginTick;
        public long EndTick;
        public long Hz;
        public int ThreadId;
        public byte ExecutedOnWorker;
    }

    internal struct CrowdConsumptionFactRow
    {
        public long StepId;
        public int Frame;
        public int ActiveGoalCount;
        public int GroundAgentCount;
        public int SurfaceAgentCount;
        public int AirAgentCount;
        public int AirQueriesExecuted;
        public int AirConfinementEscapes;
        public int PendingDestructionChunks;
        public CrowdSurfaceAvoidanceTier ExecutedSurfaceTier;
        public CrowdSurfaceAvoidanceTier NextSurfaceTier;
        public uint WorldVersion;
    }

    internal struct CrowdInjectionState
    {
        public CrowdTraceSite Site;
        public long TargetStepId;
        public int PayloadBytes;
        public byte Armed;
        public int FiredCount;
        public long SpanId;
        public int Frame;
        public int ExecutedThreadId;
        public byte ExecutedOnWorker;
        public long BeginTick;
        public long EndTick;
    }

    internal static class CrowdMeasurementMarkers
    {
        public static readonly IntPtr InjectionProbeMarker = CreateSpanMarker("Crowd.InjectionProbe");
        public static readonly IntPtr DelayedControlProbeMarker = CreateSpanMarker("Crowd.DelayedControlProbe");
        public static readonly IntPtr FinalDrainControlProbeMarker = CreateSpanMarker("Crowd.FinalDrainControlProbe");
        public static readonly IntPtr StepOuterMarker = CreateSpanMarker("Crowd.StepOuter");
        public static readonly IntPtr StepSharedMarker = CreateSpanMarker("Crowd.StepShared");
        public static readonly IntPtr StepDestructionMarker = CreateSpanMarker("Crowd.StepDestruction");
        public static readonly IntPtr StepGroundMarker = CreateSpanMarker("Crowd.StepGround");
        public static readonly IntPtr StepSurfaceMarker = CreateSpanMarker("Crowd.StepSurface");
        public static readonly IntPtr StepAirMarker = CreateSpanMarker("Crowd.StepAir");
        public static readonly IntPtr StepSyncMarker = CreateSpanMarker("Crowd.StepSync");
        public static readonly IntPtr TransformSyncMarker = CreateSpanMarker("Crowd.TransformSync");
        public static readonly IntPtr PostDrainCollectMarker = CreateSpanMarker("Crowd.PostDrainCollect");
        public static readonly IntPtr WarmupMarker = CreateSpanMarker("Crowd.Warmup");
        public static readonly IntPtr DestructionApplyMarker = CreateSpanMarker("Crowd.DestructionApply");
        public static readonly IntPtr CalibrationSentinelMarker = CreateSpanMarker("Crowd.CalibrationSentinel");
        public static readonly IntPtr SingleAllocProbeMarker = CreateSpanMarker("Crowd.SingleAllocProbe");
        public static readonly IntPtr BackgroundProbeMarker = CreateSpanMarker("Crowd.BackgroundProbe");

        private static IntPtr CreateSpanMarker(string name)
        {
            var handle = ProfilerUnsafeUtility.CreateMarker(name, ProfilerCategory.Scripts, MarkerFlags.Default, 1);
            if (handle != IntPtr.Zero)
            {
                ProfilerUnsafeUtility.SetMarkerMetadata(
                    handle,
                    0,
                    "SpanId",
                    (byte)ProfilerMarkerDataType.Int64,
                    (byte)ProfilerMarkerDataUnit.Count
                );
            }

            return handle;
        }

        public static unsafe void BeginWithSpanId(IntPtr marker, long spanId)
        {
            if (marker == IntPtr.Zero)
            {
                return;
            }

            var value = spanId;
            var meta = new ProfilerMarkerData
            {
                Type = (byte)ProfilerMarkerDataType.Int64,
                Size = sizeof(long),
                Ptr = &value,
            };
            ProfilerUnsafeUtility.BeginSampleWithMetadata(marker, 1, &meta);
        }

        public static void End(IntPtr marker)
        {
            if (marker != IntPtr.Zero)
            {
                ProfilerUnsafeUtility.EndSample(marker);
            }
        }
    }

    // Burst disabled intentionally: executes a controlled 1-shot managed allocation inside the real Job dependency chain.
    internal struct CrowdAllocationProbeJob : IJob
    {
        public int PayloadBytes;
        public long SpanId;
        public int MainThreadId;
        public int SlotIndex;
        public byte IsDelayedControl;
        public NativeArray<CrowdInjectionState> States;

        public void Execute()
        {
            var marker =
                IsDelayedControl != 0
                    ? CrowdMeasurementMarkers.DelayedControlProbeMarker
                    : CrowdMeasurementMarkers.InjectionProbeMarker;
            var t0 = Stopwatch.GetTimestamp();
            CrowdMeasurementMarkers.BeginWithSpanId(marker, SpanId);
            var payload = new byte[PayloadBytes];
            payload[0] = 1;
            if (PayloadBytes > 1)
            {
                payload[PayloadBytes - 1] = (byte)(SpanId & 0xFF);
            }

            GC.KeepAlive(payload);
            CrowdMeasurementMarkers.End(marker);
            var t1 = Stopwatch.GetTimestamp();

            var st = States[SlotIndex];
            var tid = Thread.CurrentThread.ManagedThreadId;
            st.FiredCount += 1;
            st.ExecutedThreadId = tid;
            st.ExecutedOnWorker = (byte)(tid != MainThreadId ? 1 : 0);
            st.BeginTick = t0;
            st.EndTick = t1;
            States[SlotIndex] = st;
        }
    }

    // Burst disabled intentionally: records actual job-chain start timestamp on the executing worker/main thread with 0 GC.
    internal struct CrowdJobStartProbeJob : IJob
    {
        public int SlotIndex;
        public NativeArray<CrowdJobExecutionRow> Rows;

        public void Execute()
        {
            var row = Rows[SlotIndex];
            row.BeginTick = Stopwatch.GetTimestamp();
            Rows[SlotIndex] = row;
        }
    }

    // Burst disabled intentionally: records actual job-chain completion timestamp and executing thread with 0 GC.
    internal struct CrowdJobEndProbeJob : IJob
    {
        public int SlotIndex;
        public NativeArray<CrowdJobExecutionRow> Rows;

        public void Execute()
        {
            var t1 = Stopwatch.GetTimestamp();
            var tid = Thread.CurrentThread.ManagedThreadId;
            var row = Rows[SlotIndex];
            if (row.BeginTick == 0L || t1 < row.BeginTick)
            {
                row.BeginTick = t1;
            }

            row.EndTick = t1;
            row.ThreadId = tid;
            row.ExecutedOnWorker = (byte)(tid != row.MainThreadId ? 1 : 0);
            row.Executed = 1;
            Rows[SlotIndex] = row;
        }
    }

    internal struct CrowdTimedCalibrationJob : IJob
    {
        public int SpinTicks;
        public int SlotIndex;
        public NativeArray<long> OutBeginTicks;
        public NativeArray<long> OutEndTicks;
        public NativeArray<int> OutThreadIds;

        public void Execute()
        {
            var t0 = Stopwatch.GetTimestamp();
            var target = t0 + SpinTicks;
            while (Stopwatch.GetTimestamp() < target)
            {
                Thread.SpinWait(16);
            }

            var t1 = Stopwatch.GetTimestamp();
            OutBeginTicks[SlotIndex] = t0;
            OutEndTicks[SlotIndex] = t1;
            OutThreadIds[SlotIndex] = Thread.CurrentThread.ManagedThreadId;
        }
    }

    internal sealed class CrowdMeasurementSink : IDisposable
    {
        public const int MaxInjectionSlots = 24;

        private readonly CrowdMeasurementSpanRow[] _spans;
        private NativeArray<CrowdJobExecutionRow> _jobExecutions;
        private readonly CrowdResourceFactRow[] _resourceFacts;
        private readonly CrowdSyncFactRow[] _syncFacts;
        private readonly CrowdConsumptionFactRow[] _consumptionFacts;
        private NativeArray<CrowdInjectionState> _injections;
        private NativeArray<CrowdInjectionState> _delayedControlStates;
        private readonly int _mainThreadId;
        private int _spanCount;
        private int _jobExecutionCount;
        private int _resourceFactCount;
        private int _syncFactCount;
        private int _consumptionFactCount;
        private int _injectionCount;
        private long _nextSpanId = 1L;
        private long _nextJobId = 1L;
        private bool _overflowed;
        private bool _disposed;

        public int SpanCount => _spanCount;
        public int JobExecutionCount => _jobExecutionCount;
        public int ResourceFactCount => _resourceFactCount;
        public int SyncFactCount => _syncFactCount;
        public int ConsumptionFactCount => _consumptionFactCount;
        public int InjectionCount => _injectionCount;
        public bool Overflowed => _overflowed;
        public long Frequency => Stopwatch.Frequency;
        public int MainThreadId => _mainThreadId;

        public CrowdMeasurementSink(int maxSpans = 16384, int maxJobExecutions = 4096, int maxSteps = 2048)
        {
            _spans = new CrowdMeasurementSpanRow[Math.Max(64, maxSpans)];
            _jobExecutions = new NativeArray<CrowdJobExecutionRow>(
                Math.Max(64, maxJobExecutions),
                Allocator.Persistent
            );
            _resourceFacts = new CrowdResourceFactRow[Math.Max(64, maxSteps)];
            _syncFacts = new CrowdSyncFactRow[Math.Max(64, maxSteps * 4)];
            _consumptionFacts = new CrowdConsumptionFactRow[Math.Max(64, maxSteps)];
            _injections = new NativeArray<CrowdInjectionState>(MaxInjectionSlots, Allocator.Persistent);
            _delayedControlStates = new NativeArray<CrowdInjectionState>(1, Allocator.Persistent);
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        public void Reset()
        {
            _spanCount = 0;
            _jobExecutionCount = 0;
            _resourceFactCount = 0;
            _syncFactCount = 0;
            _consumptionFactCount = 0;
            _injectionCount = 0;
            _overflowed = false;
            for (var i = 0; i < _injections.Length; i++)
            {
                _injections[i] = default;
            }

            _delayedControlStates[0] = default;
        }

        public long NextSpanId() => Interlocked.Increment(ref _nextSpanId);

        public long NextJobId() => Interlocked.Increment(ref _nextJobId);

        public int ArmInjection(CrowdTraceSite site, int payloadBytes, long targetStepId = 0L)
        {
            if (_injectionCount >= _injections.Length)
            {
                _overflowed = true;
                return -1;
            }

            var slot = _injectionCount++;
            _injections[slot] = new CrowdInjectionState
            {
                Site = site,
                TargetStepId = targetStepId,
                PayloadBytes = payloadBytes,
                Armed = 1,
                FiredCount = 0,
                SpanId = NextSpanId(),
                Frame = -1,
                ExecutedThreadId = 0,
                ExecutedOnWorker = 0,
                BeginTick = 0L,
                EndTick = 0L,
            };
            return slot;
        }

        public CrowdInjectionState GetInjectionState(int slot) => _injections[slot];

        public ReadOnlySpan<CrowdMeasurementSpanRow> GetRecordedSpans() => new(_spans, 0, _spanCount);

        public NativeSlice<CrowdJobExecutionRow> GetRecordedJobExecutions() =>
            new NativeSlice<CrowdJobExecutionRow>(_jobExecutions, 0, _jobExecutionCount);

        public ReadOnlySpan<CrowdResourceFactRow> GetRecordedResourceFacts() =>
            new(_resourceFacts, 0, _resourceFactCount);

        public ReadOnlySpan<CrowdSyncFactRow> GetRecordedSyncFacts() => new(_syncFacts, 0, _syncFactCount);

        public ReadOnlySpan<CrowdConsumptionFactRow> GetRecordedConsumptionFacts() =>
            new(_consumptionFacts, 0, _consumptionFactCount);

        public int ReserveJobExecutionSlot(
            int worldId,
            long stepId,
            int frame,
            long spanId,
            CrowdTraceCategory category,
            CrowdTraceSite site,
            int itemCount,
            bool isActualJob = true,
            bool isReservedOnly = false
        )
        {
            if (_jobExecutionCount >= _jobExecutions.Length)
            {
                _overflowed = true;
                return -1;
            }

            var slot = _jobExecutionCount++;
            var now = Stopwatch.GetTimestamp();
            _jobExecutions[slot] = new CrowdJobExecutionRow
            {
                WorldId = worldId,
                StepId = stepId,
                Frame = frame,
                JobId = NextJobId(),
                SpanId = spanId,
                Category = category,
                Site = site,
                ReservedTick = now,
                BeginTick = 0L,
                EndTick = 0L,
                Hz = Stopwatch.Frequency,
                ThreadId = 0,
                MainThreadId = _mainThreadId,
                ExecutedOnWorker = 0,
                Executed = 0,
                IsActualJob = (byte)(isActualJob ? 1 : 0),
                IsReservedOnly = (byte)(isReservedOnly ? 1 : 0),
                ItemCount = itemCount,
            };
            return slot;
        }

        public JobHandle ScheduleJobStartProbe(int slot, JobHandle dependency)
        {
            if (slot < 0)
            {
                return dependency;
            }

            var job = new CrowdJobStartProbeJob { SlotIndex = slot, Rows = _jobExecutions };
            return job.Schedule(dependency);
        }

        public JobHandle ScheduleJobEndProbe(int slot, JobHandle dependency)
        {
            if (slot < 0)
            {
                return dependency;
            }

            var job = new CrowdJobEndProbeJob { SlotIndex = slot, Rows = _jobExecutions };
            return job.Schedule(dependency);
        }

        public void RecordResourceFact(in CrowdResourceFactRow row)
        {
            if (_resourceFactCount >= _resourceFacts.Length)
            {
                _overflowed = true;
                return;
            }

            _resourceFacts[_resourceFactCount++] = row;
        }

        public void RecordSyncFact(in CrowdSyncFactRow row)
        {
            if (_syncFactCount >= _syncFacts.Length)
            {
                _overflowed = true;
                return;
            }

            _syncFacts[_syncFactCount++] = row;
        }

        public void RecordConsumptionFact(in CrowdConsumptionFactRow row)
        {
            if (_consumptionFactCount >= _consumptionFacts.Length)
            {
                _overflowed = true;
                return;
            }

            _consumptionFacts[_consumptionFactCount++] = row;
        }

        public void RecordSpan(
            int worldId,
            long stepId,
            int frame,
            long spanId,
            CrowdTraceCategory category,
            CrowdTraceSite site,
            long beginTick,
            long endTick,
            int count = 0,
            bool isReservedOnly = false
        )
        {
            if (_spanCount >= _spans.Length)
            {
                _overflowed = true;
                return;
            }

            _spans[_spanCount++] = new CrowdMeasurementSpanRow
            {
                WorldId = worldId,
                StepId = stepId,
                Frame = frame,
                SpanId = spanId,
                Category = category,
                Site = site,
                BeginTick = beginTick,
                EndTick = endTick,
                Hz = Stopwatch.Frequency,
                ThreadId = Thread.CurrentThread.ManagedThreadId,
                Executed = (byte)(isReservedOnly ? 0 : 1),
                IsReservedOnly = (byte)(isReservedOnly ? 1 : 0),
                Count = count,
            };
        }

        public void TryExecuteMainInjection(CrowdTraceSite site, long stepId, int frame)
        {
            for (var i = 0; i < _injectionCount; i++)
            {
                var st = _injections[i];
                if (st.Armed == 0 || st.Site != site)
                {
                    continue;
                }

                if (st.TargetStepId != 0L && st.TargetStepId != stepId)
                {
                    continue;
                }

                st.Armed = 0;
                st.Frame = frame;
                var marker =
                    site == CrowdTraceSite.FinalDrainControl
                        ? CrowdMeasurementMarkers.FinalDrainControlProbeMarker
                        : CrowdMeasurementMarkers.InjectionProbeMarker;
                var t0 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.BeginWithSpanId(marker, st.SpanId);
                var payload = new byte[st.PayloadBytes];
                payload[0] = 1;
                if (st.PayloadBytes > 1)
                {
                    payload[st.PayloadBytes - 1] = (byte)(st.SpanId & 0xFF);
                }

                GC.KeepAlive(payload);
                CrowdMeasurementMarkers.End(marker);
                var t1 = Stopwatch.GetTimestamp();

                var tid = Thread.CurrentThread.ManagedThreadId;
                st.FiredCount += 1;
                st.ExecutedThreadId = tid;
                st.ExecutedOnWorker = (byte)(tid != _mainThreadId ? 1 : 0);
                st.BeginTick = t0;
                st.EndTick = t1;
                _injections[i] = st;
            }
        }

        public JobHandle TryScheduleWorkerInjection(CrowdTraceSite site, long stepId, int frame, JobHandle dependency)
        {
            var current = dependency;
            for (var i = 0; i < _injectionCount; i++)
            {
                var st = _injections[i];
                if (st.Armed == 0 || st.Site != site)
                {
                    continue;
                }

                if (st.TargetStepId != 0L && st.TargetStepId != stepId)
                {
                    continue;
                }

                st.Armed = 0;
                st.Frame = frame;
                _injections[i] = st;

                var job = new CrowdAllocationProbeJob
                {
                    PayloadBytes = st.PayloadBytes,
                    SpanId = st.SpanId,
                    MainThreadId = _mainThreadId,
                    SlotIndex = i,
                    IsDelayedControl = (byte)(site == CrowdTraceSite.DelayedControl ? 1 : 0),
                    States = _injections,
                };
                current = job.Schedule(current);
                JobHandle.ScheduleBatchedJobs();
                break;
            }

            return current;
        }

        public CrowdInjectionState GetDelayedControlState() => _delayedControlStates[0];

        public JobHandle ScheduleDelayedControlProbe(int payloadBytes, int frame, out int slot)
        {
            slot = 0;
            var spanId = NextSpanId();
            var st = new CrowdInjectionState
            {
                Site = CrowdTraceSite.DelayedControl,
                PayloadBytes = payloadBytes,
                SpanId = spanId,
                TargetStepId = 0L,
                Armed = 0,
                Frame = frame,
            };
            _delayedControlStates[0] = st;

            var job = new CrowdAllocationProbeJob
            {
                PayloadBytes = st.PayloadBytes,
                SpanId = st.SpanId,
                MainThreadId = _mainThreadId,
                SlotIndex = 0,
                IsDelayedControl = 1,
                States = _delayedControlStates,
            };
            var handle = job.Schedule();
            JobHandle.ScheduleBatchedJobs();
            return handle;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_injections.IsCreated)
            {
                _injections.Dispose();
            }

            if (_delayedControlStates.IsCreated)
            {
                _delayedControlStates.Dispose();
            }

            if (_jobExecutions.IsCreated)
            {
                _jobExecutions.Dispose();
            }
        }
    }
}
