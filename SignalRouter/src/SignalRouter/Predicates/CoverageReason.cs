using UnityKits.SignalRouter;

namespace UnityKits.SignalRouter.Predicates
{
    public enum CoverageReason
    {
        Virtualized,

        Redacted,

        OutOfScope,

        BudgetTruncated,

        SourceUnavailable,

        Stale,

        UnsupportedContract,
    }

    public static class CoverageReasons
    {
        public static OutcomeReason ToUnevaluable(CoverageReason reason)
        {
            switch (reason)
            {
                case CoverageReason.Redacted:
                    return OutcomeReason.Redacted;
                case CoverageReason.OutOfScope:
                    return OutcomeReason.OutOfScope;
                case CoverageReason.SourceUnavailable:
                    return OutcomeReason.SourceUnavailable;
                case CoverageReason.Stale:
                    return OutcomeReason.Stale;
                case CoverageReason.UnsupportedContract:
                    return OutcomeReason.UnsupportedContract;
                default:
                    return OutcomeReason.Incoverage;
            }
        }
    }
}
