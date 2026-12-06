namespace UnityKits.Pathfinding
{
    public enum PathStatus : byte
    {
        Pending = 0,
        Complete = 1,
        Partial = 2,
        Unreachable = 3,
        Cancelled = 4,
        BudgetExceeded = 5,
    }
}
