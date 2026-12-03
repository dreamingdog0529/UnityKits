using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tck
{
    public enum TckAggregate
    {
        Passed,
        Failed,
        Incomplete,
    }

    public enum TckCheckStatus
    {
        Passed,
        Failed,

        Skipped,
    }

    public sealed class TckCheckResult
    {
        public TckCheckResult(string checkId, string obligation, bool required, TckCheckStatus status, string? detail)
        {
            CheckId = ContractGrammar.ValidateIdentifier(checkId, nameof(checkId));
            Obligation = ContractGrammar.ValidateIdentifier(obligation, nameof(obligation));
            Required = required;
            Status = status;
            Detail = detail;
        }

        public string CheckId { get; }

        public string Obligation { get; }

        public bool Required { get; }

        public TckCheckStatus Status { get; }

        public string? Detail { get; }

        public override string ToString() => $"{CheckId}: {Status}" + (Detail == null ? "" : $" ({Detail})");
    }

    public sealed class TckReport
    {
        public TckReport(string version, ImmutableArray<TckCheckResult> checks)
        {
            Version = ContractGrammar.ValidateIdentifier(version, nameof(version));
            Checks = checks;

            var aggregate = TckAggregate.Passed;
            foreach (var check in checks)
            {
                if (check.Required && check.Status == TckCheckStatus.Failed)
                {
                    aggregate = TckAggregate.Failed;
                    break;
                }

                if (check.Required && check.Status == TckCheckStatus.Skipped)
                {
                    aggregate = TckAggregate.Incomplete;
                }
            }

            Aggregate = aggregate;
        }

        public string Version { get; }

        public TckAggregate Aggregate { get; }

        public ImmutableArray<TckCheckResult> Checks { get; }
    }
}
