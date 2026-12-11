namespace UnityKits.Input
{
    public abstract record RebindResult
    {
        private RebindResult() { }

        public sealed record Completed(string Path) : RebindResult
        {
            public InputBindingConflict? ResolvedConflict { get; init; }
        }

        public sealed record Canceled() : RebindResult
        {
            internal static Canceled Instance { get; } = new();
        }

        public sealed record Conflicted(InputBindingConflict Conflict) : RebindResult;

        public sealed record DeviceMismatch(string ControlPath) : RebindResult;
    }
}
