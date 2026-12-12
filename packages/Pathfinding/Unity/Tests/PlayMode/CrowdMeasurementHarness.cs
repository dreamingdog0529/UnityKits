using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine.Profiling;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    internal readonly struct TimingInterval
    {
        public readonly long StartTicks;
        public readonly long EndTicks;
        public readonly int WorkerThreadId;

        public TimingInterval(long startTicks, long endTicks, int workerThreadId)
        {
            StartTicks = startTicks;
            EndTicks = endTicks;
            WorkerThreadId = workerThreadId;
        }

        public bool IsReversed => EndTicks < StartTicks;
        public long DurationTicks => EndTicks - StartTicks;
    }

    // Non-Burst timing job used to calibrate monotonic clock ordering and worker overlap.
    internal struct BusyWaitTimingJob : IJob
    {
        public long SpinTicks;
        public NativeArray<long> OutStartEndWorker; // [0]=start, [1]=end, [2]=managedThreadId

        public void Execute()
        {
            var start = Stopwatch.GetTimestamp();
            var target = start + SpinTicks;
            while (Stopwatch.GetTimestamp() < target)
            {
                // Intentional short busy-wait for deterministic parallel overlap calibration.
            }

            var end = Stopwatch.GetTimestamp();
            OutStartEndWorker[0] = start;
            OutStartEndWorker[1] = end;
            OutStartEndWorker[2] = Thread.CurrentThread.ManagedThreadId;
        }
    }

    internal static class CrowdClockCalibration
    {
        public static bool HasReversedInterval(IReadOnlyList<TimingInterval> intervals)
        {
            for (var i = 0; i < intervals.Count; i++)
            {
                if (intervals[i].IsReversed)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool HasWorkerOverlap(TimingInterval a, TimingInterval b, out long overlapTicks)
        {
            overlapTicks = 0L;
            if (a.IsReversed || b.IsReversed)
            {
                return false;
            }

            var start = Math.Max(a.StartTicks, b.StartTicks);
            var end = Math.Min(a.EndTicks, b.EndTicks);
            if (end <= start)
            {
                return false;
            }

            overlapTicks = end - start;
            return a.WorkerThreadId != b.WorkerThreadId;
        }

        public static long ComputeIntervalUnionTicks(IReadOnlyList<TimingInterval> intervals)
        {
            if (intervals == null || intervals.Count == 0)
            {
                return 0L;
            }

            var sorted = new List<TimingInterval>(intervals.Count);
            for (var i = 0; i < intervals.Count; i++)
            {
                if (intervals[i].IsReversed)
                {
                    return -1L;
                }

                sorted.Add(intervals[i]);
            }

            sorted.Sort((x, y) => x.StartTicks.CompareTo(y.StartTicks));
            var total = 0L;
            var curStart = sorted[0].StartTicks;
            var curEnd = sorted[0].EndTicks;

            for (var i = 1; i < sorted.Count; i++)
            {
                var iv = sorted[i];
                if (iv.StartTicks <= curEnd)
                {
                    if (iv.EndTicks > curEnd)
                    {
                        curEnd = iv.EndTicks;
                    }
                }
                else
                {
                    total += curEnd - curStart;
                    curStart = iv.StartTicks;
                    curEnd = iv.EndTicks;
                }
            }

            total += curEnd - curStart;
            return total;
        }
    }

    internal readonly struct GcProbeMeasurement
    {
        public readonly bool IsValid;
        public readonly long FrameAllocBytes;
        public readonly long FrameAllocCount;
        public readonly long ThreadAllocBytes;
        public readonly long MonoUsedDeltaBytes;

        public GcProbeMeasurement(
            bool isValid,
            long frameAllocBytes,
            long frameAllocCount,
            long threadAllocBytes,
            long monoUsedDeltaBytes
        )
        {
            IsValid = isValid;
            FrameAllocBytes = frameAllocBytes;
            FrameAllocCount = frameAllocCount;
            ThreadAllocBytes = threadAllocBytes;
            MonoUsedDeltaBytes = monoUsedDeltaBytes;
        }

        public bool HasAnyAllocation => FrameAllocBytes > 0L || FrameAllocCount > 0L || ThreadAllocBytes > 0L;
    }

    // Primary GC probe backed by Unity ProfilerRecorder (required on Unity 6000.6 Mono where
    // GC.GetAllocatedBytesForCurrentThread returns 0 even on real managed allocations).
    internal sealed class CrowdGcAllocationProbe : IDisposable
    {
        private ProfilerRecorder _bytesRecorder;
        private ProfilerRecorder _countRecorder;
        private bool _disposed;

        public CrowdGcAllocationProbe()
        {
            _bytesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            _countRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocation In Frame Count", 1);
        }

        public bool IsValid => !_disposed && _bytesRecorder.Valid && _countRecorder.Valid;

        public GcProbeMeasurement Measure(Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (!IsValid)
            {
                return new GcProbeMeasurement(false, -1L, -1L, -1L, 0L);
            }

            var beforeBytes = _bytesRecorder.CurrentValue;
            var beforeCount = _countRecorder.CurrentValue;
            var beforeThread = GC.GetAllocatedBytesForCurrentThread();
            var beforeMono = Profiler.GetMonoUsedSizeLong();

            action();

            var afterBytes = _bytesRecorder.CurrentValue;
            var afterCount = _countRecorder.CurrentValue;
            var afterThread = GC.GetAllocatedBytesForCurrentThread();
            var afterMono = Profiler.GetMonoUsedSizeLong();

            var deltaBytes = afterBytes - beforeBytes;
            var deltaCount = afterCount - beforeCount;
            var deltaThread = afterThread - beforeThread;
            var deltaMono = afterMono - beforeMono;

            var valid = deltaBytes >= 0L && deltaCount >= 0L && deltaThread >= 0L;
            return new GcProbeMeasurement(valid, deltaBytes, deltaCount, deltaThread, deltaMono);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_bytesRecorder.Valid)
            {
                _bytesRecorder.Dispose();
            }

            if (_countRecorder.Valid)
            {
                _countRecorder.Dispose();
            }
        }
    }

    internal readonly struct AgentFrameSnapshot
    {
        public readonly int AgentId;
        public readonly float3 Position;
        public readonly float AvoidanceRadius;
        public readonly float3 EffectiveGoal;
        public readonly float ArrivalTolerance;
        public readonly bool ReportedArrived;

        public AgentFrameSnapshot(
            int agentId,
            float3 position,
            float avoidanceRadius,
            float3 effectiveGoal,
            float arrivalTolerance,
            bool reportedArrived
        )
        {
            AgentId = agentId;
            Position = position;
            AvoidanceRadius = avoidanceRadius;
            EffectiveGoal = effectiveGoal;
            ArrivalTolerance = arrivalTolerance;
            ReportedArrived = reportedArrived;
        }
    }

    internal readonly struct PenetrationOracleSummary
    {
        public readonly double EtaP95;
        public readonly double EtaP99;
        public readonly double EtaMax;
        public readonly int MaxSustainedPenetrationSteps;
        public readonly int SustainedPenetrationViolations;
        public readonly int MaxDeadlockSteps;
        public readonly int DeadlockViolations;
        public readonly int FalseArrivalCount;

        public PenetrationOracleSummary(
            double etaP95,
            double etaP99,
            double etaMax,
            int maxSustainedPenetrationSteps,
            int sustainedPenetrationViolations,
            int maxDeadlockSteps,
            int deadlockViolations,
            int falseArrivalCount
        )
        {
            EtaP95 = etaP95;
            EtaP99 = etaP99;
            EtaMax = etaMax;
            MaxSustainedPenetrationSteps = maxSustainedPenetrationSteps;
            SustainedPenetrationViolations = sustainedPenetrationViolations;
            MaxDeadlockSteps = maxDeadlockSteps;
            DeadlockViolations = deadlockViolations;
            FalseArrivalCount = falseArrivalCount;
        }
    }

    internal static class CrowdPenetrationOracle
    {
        public static double ComputeEtaMinRadius(float radiusA, float radiusB, float centerDistance)
        {
            var minRadius = Math.Min((double)radiusA, (double)radiusB);
            if (minRadius <= 0.0)
            {
                return double.PositiveInfinity;
            }

            var overlap = (double)radiusA + (double)radiusB - (double)centerDistance;
            return overlap > 0.0 ? overlap / minRadius : 0.0;
        }

        public static double ComputeEtaLegacySumRadius(float radiusA, float radiusB, float centerDistance)
        {
            var sumRadius = (double)radiusA + (double)radiusB;
            if (sumRadius <= 0.0)
            {
                return double.PositiveInfinity;
            }

            var overlap = sumRadius - (double)centerDistance;
            return overlap > 0.0 ? overlap / sumRadius : 0.0;
        }

        public static double ComputeExactPercentile(double[] samples, int pNum, int pDen)
        {
            if (samples == null || samples.Length == 0)
            {
                throw new ArgumentException("Sample array must not be empty.", nameof(samples));
            }

            var copy = new double[samples.Length];
            Array.Copy(samples, copy, samples.Length);
            Array.Sort(copy);
            var n = copy.Length;
            var rank = (pNum * n + pDen - 1) / pDen;
            var index = Math.Max(1, Math.Min(n, rank)) - 1;
            return copy[index];
        }

        public static PenetrationOracleSummary EvaluateFrames(
            IReadOnlyList<AgentFrameSnapshot[]> frames,
            float dtSeconds,
            int sustainedPenetrationMaxSteps = CrowdGateContract.OrcaSustainedPenetrationMaxSteps,
            int deadlockMaxSteps = CrowdGateContract.DeadlockMaxSteps,
            double deadlockSpeedThreshold = CrowdGateContract.DeadlockSpeedThresholdMetersPerSecond
        )
        {
            var perAgentFrameEtas = new List<double>();
            var pairStreaks = new Dictionary<long, int>();
            var deadlockStreaks = new Dictionary<int, int>();
            var prevPositions = new Dictionary<int, float3>();

            var maxSustained = 0;
            var sustainedViolations = 0;
            var maxDeadlock = 0;
            var deadlockViolations = 0;
            var falseArrivals = 0;
            var etaMax = 0.0;

            for (var f = 0; f < frames.Count; f++)
            {
                var agents = frames[f];
                var activePairs = new HashSet<long>();

                for (var i = 0; i < agents.Length; i++)
                {
                    var a = agents[i];
                    var agentMaxEta = 0.0;

                    var distToGoal = math.distance(a.Position, a.EffectiveGoal);
                    var actuallyArrived = distToGoal <= a.ArrivalTolerance;
                    if (a.ReportedArrived && !actuallyArrived)
                    {
                        falseArrivals++;
                    }

                    if (prevPositions.TryGetValue(a.AgentId, out var prevPos))
                    {
                        var speed = dtSeconds > 0f ? math.distance(a.Position, prevPos) / dtSeconds : 0.0;
                        if (!actuallyArrived && speed < deadlockSpeedThreshold)
                        {
                            var streak = deadlockStreaks.TryGetValue(a.AgentId, out var cur) ? cur + 1 : 1;
                            deadlockStreaks[a.AgentId] = streak;
                            if (streak > maxDeadlock)
                            {
                                maxDeadlock = streak;
                            }

                            if (streak == deadlockMaxSteps + 1)
                            {
                                deadlockViolations++;
                            }
                        }
                        else
                        {
                            deadlockStreaks[a.AgentId] = 0;
                        }
                    }

                    prevPositions[a.AgentId] = a.Position;

                    for (var j = 0; j < agents.Length; j++)
                    {
                        if (i == j)
                        {
                            continue;
                        }

                        var b = agents[j];
                        var dist = math.distance(a.Position, b.Position);
                        var eta = ComputeEtaMinRadius(a.AvoidanceRadius, b.AvoidanceRadius, dist);
                        if (eta > agentMaxEta)
                        {
                            agentMaxEta = eta;
                        }

                        if (i < j && eta > 0.0)
                        {
                            var lo = Math.Min(a.AgentId, b.AgentId);
                            var hi = Math.Max(a.AgentId, b.AgentId);
                            var pairKey = ((long)lo << 32) | (uint)hi;
                            activePairs.Add(pairKey);
                        }
                    }

                    perAgentFrameEtas.Add(agentMaxEta);
                    if (agentMaxEta > etaMax)
                    {
                        etaMax = agentMaxEta;
                    }
                }

                // Update sustained penetration streaks across frames
                var expiredKeys = new List<long>();
                foreach (var kv in pairStreaks)
                {
                    if (!activePairs.Contains(kv.Key))
                    {
                        expiredKeys.Add(kv.Key);
                    }
                }

                for (var k = 0; k < expiredKeys.Count; k++)
                {
                    pairStreaks.Remove(expiredKeys[k]);
                }

                foreach (var key in activePairs)
                {
                    var streak = pairStreaks.TryGetValue(key, out var cur) ? cur + 1 : 1;
                    pairStreaks[key] = streak;
                    if (streak > maxSustained)
                    {
                        maxSustained = streak;
                    }

                    if (streak == sustainedPenetrationMaxSteps + 1)
                    {
                        sustainedViolations++;
                    }
                }
            }

            var arr = perAgentFrameEtas.ToArray();
            var p95 = arr.Length > 0 ? ComputeExactPercentile(arr, 95, 100) : 0.0;
            var p99 = arr.Length > 0 ? ComputeExactPercentile(arr, 99, 100) : 0.0;

            return new PenetrationOracleSummary(
                p95,
                p99,
                etaMax,
                maxSustained,
                sustainedViolations,
                maxDeadlock,
                deadlockViolations,
                falseArrivals
            );
        }
    }

    internal sealed class CrowdMemoryPeakOracle
    {
        private readonly Dictionary<int, long> _liveAllocations = new Dictionary<int, long>();
        private readonly HashSet<int> _borrowedIds = new HashSet<int>();
        private int _nextId = 1;

        public long CurrentBytes { get; private set; }
        public long PeakBytes { get; private set; }
        public bool BorrowAccountingValid { get; private set; } = true;

        public int Allocate(long bytes)
        {
            if (bytes < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(bytes));
            }

            var id = _nextId++;
            _liveAllocations[id] = bytes;
            CurrentBytes += bytes;
            if (CurrentBytes > PeakBytes)
            {
                PeakBytes = CurrentBytes;
            }

            return id;
        }

        // Simulates reallocation where old and new buffers coexist before the old one is freed.
        public int Reallocate(int oldId, long newBytes)
        {
            var newId = Allocate(newBytes);
            Free(oldId);
            return newId;
        }

        public void RegisterBorrowAlias(int existingAllocationId, bool doubleCountedByMistake = false)
        {
            if (!_liveAllocations.TryGetValue(existingAllocationId, out var bytes))
            {
                BorrowAccountingValid = false;
                return;
            }

            _borrowedIds.Add(existingAllocationId);
            if (doubleCountedByMistake)
            {
                CurrentBytes += bytes;
                if (CurrentBytes > PeakBytes)
                {
                    PeakBytes = CurrentBytes;
                }

                BorrowAccountingValid = false;
            }
        }

        public void Free(int allocationId)
        {
            if (!_liveAllocations.TryGetValue(allocationId, out var bytes))
            {
                BorrowAccountingValid = false;
                return;
            }

            _liveAllocations.Remove(allocationId);
            _borrowedIds.Remove(allocationId);
            CurrentBytes -= bytes;
        }
    }

    internal static class CrowdOutputDirResolver
    {
        public static string Resolve(string envVarName, string fallbackPrefix, out bool isEnvSpecified)
        {
            var env = Environment.GetEnvironmentVariable(envVarName);
            if (!string.IsNullOrWhiteSpace(env))
            {
                isEnvSpecified = true;
                Directory.CreateDirectory(env);
                return env;
            }

            isEnvSpecified = false;
            var fallback = Path.Combine(Path.GetTempPath(), fallbackPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }
}
