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
        public NativeArray<CrowdInjectionState> States;

        public void Execute()
        {
            var t0 = Stopwatch.GetTimestamp();
            CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.InjectionProbeMarker, SpanId);
            var payload = new byte[PayloadBytes];
            payload[0] = 1;
            if (PayloadBytes > 1)
            {
                payload[PayloadBytes - 1] = (byte)(SpanId & 0xFF);
            }

            GC.KeepAlive(payload);
            CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.InjectionProbeMarker);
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
        public const int MaxInjectionSlots = 16;

        private readonly CrowdMeasurementSpanRow[] _spans;
        private NativeArray<CrowdInjectionState> _injections;
        private readonly int _mainThreadId;
        private int _spanCount;
        private int _injectionCount;
        private long _nextSpanId = 1L;
        private bool _overflowed;
        private bool _disposed;

        public int SpanCount => _spanCount;
        public int InjectionCount => _injectionCount;
        public bool Overflowed => _overflowed;
        public long Frequency => Stopwatch.Frequency;
        public int MainThreadId => _mainThreadId;

        public CrowdMeasurementSink(int maxSpans = 16384)
        {
            _spans = new CrowdMeasurementSpanRow[Math.Max(64, maxSpans)];
            _injections = new NativeArray<CrowdInjectionState>(MaxInjectionSlots, Allocator.Persistent);
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        public void Reset()
        {
            _spanCount = 0;
            _injectionCount = 0;
            _overflowed = false;
            for (var i = 0; i < _injections.Length; i++)
            {
                _injections[i] = default;
            }
        }

        public long NextSpanId() => Interlocked.Increment(ref _nextSpanId);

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
                var t0 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.InjectionProbeMarker, st.SpanId);
                var payload = new byte[st.PayloadBytes];
                payload[0] = 1;
                if (st.PayloadBytes > 1)
                {
                    payload[st.PayloadBytes - 1] = (byte)(st.SpanId & 0xFF);
                }

                GC.KeepAlive(payload);
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.InjectionProbeMarker);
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
                    States = _injections,
                };
                current = job.Schedule(current);
                JobHandle.ScheduleBatchedJobs();
            }

            return current;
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
        }
    }
}
