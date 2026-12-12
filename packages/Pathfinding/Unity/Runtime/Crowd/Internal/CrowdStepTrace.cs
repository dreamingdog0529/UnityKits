using System;
using Unity.Jobs;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal enum CrowdTraceCategory : byte
    {
        SharedPreprocess = 0,
        DestructionOccupancy = 1,
        DestructionChamfer = 2,
        DestructionGround = 3,
        DestructionSurface = 4,
        DestructionAir = 5,
        DestructionSync = 6,
        GroundNormal = 7,
        SurfaceNormal = 8,
        AirNormal = 9,
        SyncDispatchAndWait = 10,
        TransformSync = 11,
        Unclassified = 12,
        MainThreadNoJob = 13,
    }

    internal struct CrowdStepFrameMap
    {
        public StepKey Step;
        public long Frame;
        public long OuterStartTick;
        public long OuterEndTick;
        public long Hz;
        public int FirstSpan;
        public int SpanCount;
        public int FirstEdge;
        public int EdgeCount;
        public byte HasOuterInterval;
    }

    internal struct CrowdInjectionDirective
    {
        public CrowdInjectionSite Site;
        public int TargetWorldId;
        public long TargetStepId;
        public int PayloadBytes;
        public byte Armed;
    }

    internal struct CrowdTraceCapacityConfig
    {
        public const int DefaultMaxSpans = 65536;
        public const int DefaultMaxEdges = 131072;
        public const int DefaultMaxFrames = 4096;
        public const int DefaultMaxDemands = 65536;
        public const int DefaultMaxSearches = 32768;
        public const int DefaultMaxIssues = 16384;

        public int MaxSpans;
        public int MaxEdges;
        public int MaxFrames;
        public int MaxDemands;
        public int MaxSearches;
        public int MaxIssues;

        public static CrowdTraceCapacityConfig CreateDefault() =>
            new CrowdTraceCapacityConfig
            {
                MaxSpans = DefaultMaxSpans,
                MaxEdges = DefaultMaxEdges,
                MaxFrames = DefaultMaxFrames,
                MaxDemands = DefaultMaxDemands,
                MaxSearches = DefaultMaxSearches,
                MaxIssues = DefaultMaxIssues,
            };
    }

    // Frozen F-reopen trace contract skeleton fixing one-to-many JobEdge dependencies and StepKey-to-Frame mapping.
    // M-core replaces the unimplemented runtime methods with fixed buffers, profiler markers, and native bridge.
    internal sealed class CrowdStepTrace : ICrowdMeasurement, IAuditRows
    {
        public const ulong InvalidId = 0UL;
        public const int MainThreadNoJobSite = -1;

        private readonly CrowdTraceCapacityConfig _capacity;
        private readonly ulong _sessionId;
        private CrowdInjectionDirective _injectionDirective;

        public CrowdStepTrace(ulong sessionId, CrowdTraceCapacityConfig capacity)
        {
            if (sessionId == InvalidId)
            {
                throw new ArgumentOutOfRangeException(nameof(sessionId), "Session ID must be non-zero.");
            }

            if (
                capacity.MaxSpans <= 0
                || capacity.MaxEdges <= 0
                || capacity.MaxFrames <= 0
                || capacity.MaxDemands <= 0
                || capacity.MaxSearches <= 0
                || capacity.MaxIssues <= 0
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capacity),
                    "All trace buffer capacities must be positive."
                );
            }

            _sessionId = sessionId;
            _capacity = capacity;
        }

        public ulong SessionId => _sessionId;

        public CrowdTraceCapacityConfig Capacity => _capacity;

        public CrowdInjectionDirective InjectionDirective => _injectionDirective;

        public void ConfigureTestInjection(in CrowdInjectionDirective directive)
        {
            _injectionDirective = directive;
        }

        public TraceToken Reserve(in JobKey job, ReadOnlySpan<ulong> dependencies, int count)
        {
            if (job.JobId == InvalidId)
            {
                throw new ArgumentOutOfRangeException(nameof(job), "JobId must be non-zero.");
            }

            if (job.Step.StepId <= 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(job), "StepId must be positive.");
            }

            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Span work count must be non-negative.");
            }

            for (var i = 0; i < dependencies.Length; i++)
            {
                if (dependencies[i] == InvalidId || dependencies[i] == job.JobId)
                {
                    throw new ArgumentException("Dependency predecessor ID must be non-zero and distinct from job.");
                }
            }

            throw new NotSupportedException(
                "CrowdStepTrace.Reserve requires M-core fixed-buffer and native profiler bridge implementation."
            );
        }

        public JobHandle StampEnd(TraceToken token, JobHandle actualWork)
        {
            throw new NotSupportedException(
                "CrowdStepTrace.StampEnd requires M-core non-Burst terminal timestamp job implementation."
            );
        }

        public JobHandle InjectOnce(TraceToken token, JobHandle before)
        {
            throw new NotSupportedException(
                "CrowdStepTrace.InjectOnce requires M-core test-only injection job implementation."
            );
        }

        public void SealStep(StepKey key, long outerStart, long outerEnd)
        {
            if (key.StepId <= 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(key), "StepId must be positive.");
            }

            if (outerEnd < outerStart)
            {
                throw new ArgumentException("Outer end tick must not precede outer start tick.");
            }

            throw new NotSupportedException(
                "CrowdStepTrace.SealStep requires M-core frame mapping and native trace sealing implementation."
            );
        }

        public void Demand(in DemandRow row)
        {
            throw new NotSupportedException("CrowdStepTrace.Demand requires M-core fixed audit buffer implementation.");
        }

        public void Search(in SearchRow row)
        {
            throw new NotSupportedException("CrowdStepTrace.Search requires M-core fixed audit buffer implementation.");
        }

        public void Issue(in MutationIssue row)
        {
            throw new NotSupportedException("CrowdStepTrace.Issue requires M-core fixed audit buffer implementation.");
        }
    }
}
