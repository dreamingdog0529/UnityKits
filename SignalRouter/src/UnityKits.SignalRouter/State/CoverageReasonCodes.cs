using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal static class CoverageReasonCodes
    {
        internal static string ToCode(CoverageReason reason)
        {
            switch (reason)
            {
                case CoverageReason.Virtualized:
                    return "Virtualized";
                case CoverageReason.Redacted:
                    return "Redacted";
                case CoverageReason.OutOfScope:
                    return "OutOfScope";
                case CoverageReason.BudgetTruncated:
                    return "BudgetTruncated";
                case CoverageReason.SourceUnavailable:
                    return "SourceUnavailable";
                case CoverageReason.Stale:
                    return "Stale";
                default:
                    return "UnsupportedContract";
            }
        }

        internal static bool TryFromCode(string code, out CoverageReason reason)
        {
            switch (code)
            {
                case "Virtualized":
                    reason = CoverageReason.Virtualized;
                    return true;
                case "Redacted":
                    reason = CoverageReason.Redacted;
                    return true;
                case "OutOfScope":
                    reason = CoverageReason.OutOfScope;
                    return true;
                case "BudgetTruncated":
                    reason = CoverageReason.BudgetTruncated;
                    return true;
                case "SourceUnavailable":
                    reason = CoverageReason.SourceUnavailable;
                    return true;
                case "Stale":
                    reason = CoverageReason.Stale;
                    return true;
                case "UnsupportedContract":
                    reason = CoverageReason.UnsupportedContract;
                    return true;
                default:
                    reason = default;
                    return false;
            }
        }
    }
}
