namespace UnityKits.SignalRouter.Contracts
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
        public static OutcomeReason ToUnevaluable(CompletenessReason reason)
        {
            switch (reason)
            {
                case CompletenessReason.Redacted:
                    return OutcomeReason.Redacted;
                case CompletenessReason.OutOfScope:
                    return OutcomeReason.OutOfScope;
                case CompletenessReason.SourceUnavailable:
                    return OutcomeReason.SourceUnavailable;
                case CompletenessReason.Stale:
                    return OutcomeReason.Stale;
                case CompletenessReason.UnsupportedContract:
                    return OutcomeReason.UnsupportedContract;
                default:
                    return OutcomeReason.Incompleteness;
            }
        }
    }
}
