using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public sealed class SealEvaluation
    {
        private SealEvaluation(string? failedCondition)
        {
            FailedCondition = failedCondition;
        }

        public bool IsSealable => FailedCondition == null;

        public string? FailedCondition { get; }

        internal static SealEvaluation Sealable { get; } = new SealEvaluation(null);

        internal static SealEvaluation Failed(string condition) => new SealEvaluation(ContractGrammar.ValidateCode(condition, nameof(condition)));
    }

    public static class SealConditions
    {
        public const string NotCompleted = "NotCompleted";

        public const string ArtifactRefused = "ArtifactRefused";

        public const string StrictIneligible = "StrictIneligible";

        public const string RequiredAssertionNotSatisfied = "RequiredAssertionNotSatisfied";

        public const string ContractPreflight = "ContractPreflight";
    }

    public static class SealEvaluator
    {
        public static SealEvaluation Evaluate(byte[] artifact, ArtifactReadLimits limits, ReplayAllowlist allowlist, ComparisonVocabulary vocabulary, ReplayTrustOptions trust, ImmutableArray<EvidenceSequence> requiredAssertions)
        {
            if (artifact == null)
            {
                throw new ArgumentNullException(nameof(artifact));
            }

            var scan = ReplayPreScan.Scan(artifact, limits, allowlist, vocabulary, SecretsResolveLater.Instance, trust);
            if (scan.Refusal != null)
            {
                switch (scan.Refusal.Code)
                {
                    case ReplayRefusalCodes.ContractAllowlist:
                    case ReplayRefusalCodes.PredicateDigestMismatch:
                        return SealEvaluation.Failed(SealConditions.ContractPreflight);
                    case ReplayRefusalCodes.ArtifactIntegrity:
                    case ReplayRefusalCodes.OpenFailed:
                        return SealEvaluation.Failed(SealConditions.NotCompleted);
                    default:
                        return SealEvaluation.Failed(SealConditions.ArtifactRefused);
                }
            }

            if (scan.Incomparability != null)
            {
                return SealEvaluation.Failed(SealConditions.StrictIneligible);
            }

            var plan = scan.Plan!;
            if (plan.Classification.Outcome.Kind != RecordingOutcomeKind.Completed)
            {
                return SealEvaluation.Failed(SealConditions.NotCompleted);
            }

            if (plan.Stop != null)
            {
                return SealEvaluation.Failed(SealConditions.StrictIneligible);
            }

            for (var index = 0; index < requiredAssertions.Length; index++)
            {
                if (!IsSatisfiedAssertionAt(plan, requiredAssertions[index]))
                {
                    return SealEvaluation.Failed(SealConditions.RequiredAssertionNotSatisfied);
                }
            }

            return SealEvaluation.Sealable;
        }

        private sealed class SecretsResolveLater : ISecretReferenceResolver
        {
            internal static SecretsResolveLater Instance { get; } = new SecretsResolveLater();

            private SecretsResolveLater() { }

            public bool CanResolve(SecretReference reference) => true;

            public bool TryResolve(SecretReference reference, ArgumentDigest expectedDigest, out FieldValue value)
            {
                // 封印の評価では秘密を実体化しない。評価は実行ではないため
                throw new InvalidOperationException("Seal evaluation never resolves secret values.");
            }
        }

        private static bool IsSatisfiedAssertionAt(ReplayPlan plan, EvidenceSequence required)
        {
            for (var index = 0; index < plan.Reading.Cuts.Length; index++)
            {
                if (plan.Reading.Cuts[index].Sequence.Equals(required))
                {
                    return plan.Reading.Cuts[index] is EvidenceCut assertion && assertion.Kind == EvidenceCutKind.AssertionEvaluated && assertion.PredicateOutcome.Kind == PredicateEvaluationKind.Satisfied;
                }
            }

            return false;
        }
    }
}
