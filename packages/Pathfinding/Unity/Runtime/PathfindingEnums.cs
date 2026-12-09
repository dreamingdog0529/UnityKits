namespace UnityKits.Pathfinding
{
    public enum LocomotionMode : byte
    {
        Ground = 0,
        Surface = 1,
        Air = 2,
    }

    public enum PathStatus : byte
    {
        Pending = 0,
        Complete = 1,
        Partial = 2,
        Unreachable = 3,
        BudgetExceeded = 4,
        Cancelled = 5,
    }

    public enum PathSmoothingMode : byte
    {
        None = 0,
        StringPull = 1,
        StringPullAndCurve = 2,
    }

    public enum ObstacleShape : byte
    {
        Box = 0,
        Sphere = 1,
        Capsule = 2,
    }

    public enum AreaVolumeMode : byte
    {
        StaticBake = 0,
        DynamicRuntime = 1,
    }

    public enum AvoidanceQuality : byte
    {
        FullOrca = 0,
        TimeSliced = 1,
        SeparationOnly = 2,
        Disabled = 3,
    }
}
