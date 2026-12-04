using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public sealed class ReplayVerificationResult
    {
        private ReplayVerificationResult(bool isVerified, string? failureCode, IReadOnlyList<RuleViolation> violations)
        {
            IsVerified = isVerified;
            FailureCode = failureCode;
            Violations = violations;
        }

        public static ReplayVerificationResult Verified { get; } = new ReplayVerificationResult(true, null, ImmutableArray<RuleViolation>.Empty);

        public static ReplayVerificationResult Failed(string failureCode, IReadOnlyList<RuleViolation>? violations = null) => new ReplayVerificationResult(false, ContractGrammar.ValidateCode(failureCode, nameof(failureCode)), violations ?? ImmutableArray<RuleViolation>.Empty);

        public bool IsVerified { get; }

        public string? FailureCode { get; }

        public IReadOnlyList<RuleViolation> Violations { get; }
    }
}
