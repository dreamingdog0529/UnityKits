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
    }

    // Frozen internal timing record shared by M/K/I for monotonic-clock interval verification.
    internal readonly struct CrowdJobTimingSample
    {
        public readonly long StepId;
        public readonly LocomotionMode Mode;
        public readonly bool IsDestruction;
        public readonly CrowdTraceCategory Category;
        public readonly int JobId;
        public readonly int WorkerId;
        public readonly long StartTicks;
        public readonly long EndTicks;
        public readonly long TickFrequency;
        public readonly int DependencyJobId;

        public CrowdJobTimingSample(
            long stepId,
            LocomotionMode mode,
            bool isDestruction,
            CrowdTraceCategory category,
            int jobId,
            int workerId,
            long startTicks,
            long endTicks,
            long tickFrequency,
            int dependencyJobId = -1
        )
        {
            StepId = stepId;
            Mode = mode;
            IsDestruction = isDestruction;
            Category = category;
            JobId = jobId;
            WorkerId = workerId;
            StartTicks = startTicks;
            EndTicks = endTicks;
            TickFrequency = tickFrequency;
            DependencyJobId = dependencyJobId;
        }
    }
}
