namespace SignalRouter.Contracts
{
    public enum CompletenessReason
    {
        Virtualized,

        Redacted,

        OutOfScope,

        BudgetTruncated,

        SourceUnavailable,

        Stale,

        UnsupportedContract,
    }

    public static class CompletenessReasons
    {
        public static UnevaluableReason ToUnevaluable(CompletenessReason reason)
        {
            switch (reason)
            {
                case CompletenessReason.Redacted:
                    return UnevaluableReason.Redacted;
                case CompletenessReason.OutOfScope:
                    return UnevaluableReason.OutOfScope;
                case CompletenessReason.SourceUnavailable:
                    return UnevaluableReason.SourceUnavailable;
                case CompletenessReason.Stale:
                    return UnevaluableReason.Stale;
                case CompletenessReason.UnsupportedContract:
                    return UnevaluableReason.UnsupportedContract;
                default:
                    return UnevaluableReason.Incompleteness;
            }
        }
    }
}
