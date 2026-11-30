using System;
using SignalRouter.Codec.Recording;
using SignalRouter.Comparison;
using SignalRouter.Contracts;

namespace SignalRouter.Replay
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

        internal static SealEvaluation Failed(string condition) =>
            new SealEvaluation(ContractGrammar.ValidateCode(condition, nameof(condition)));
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
        public static SealEvaluation Evaluate(
            byte[] artifact,
            ArtifactReadLimits limits,
            ReplayAllowlist allowlist,
            ComparisonVocabulary vocabulary,
            ReplayTrustOptions trust,
            ValueArray<EvidenceSequence> requiredAssertions
        )
        {
            if (artifact == null)
            {
                throw new ArgumentNullException(nameof(artifact));
            }

            // 封印されたケースは実行時に秘密を解決するので、秘密が解決できるかは
            // 封印の条件ではありません。スキャンではすべての参照を解決できるもの
            // として扱います。秘密による停止が、ストリームの先にある本物の
            // 厳密さの適格性の停止を隠してしまわないようにするためです。
            var scan = ReplayPreScan.Scan(
                artifact,
                limits,
                allowlist,
                vocabulary,
                SecretsResolveLater.Instance,
                trust
            );
            if (scan.Refusal != null)
            {
                // それぞれの拒否を §5.2 の条件に対応づけます。完全性／閉包の失敗と
                // アーティファクトの不在は条件1〜2、契約の失敗は条件5です。
                // 5つの外に落ちるのは、出所の信頼とリソース予算だけです。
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
                // 厳密な再生が止まってしまうものは、どれも封印の資格を失わせます
                // (§5.2 の条件3)。汚染や OutcomeUnknown の形、Satisfied でない待ち、
                // 記録された Unevaluable の表明などです。
                return SealEvaluation.Failed(SealConditions.StrictIneligible);
            }

            // マニフェストは、必要な表明を証拠への参照で指名します
            // (verification.md §5.1)。判定されるのは選ばれた E8 のカットだけです。
            // 必要でない表明が False と答えるのは、正当なことです。
            for (var index = 0; index < requiredAssertions.Count; index++)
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

            public bool TryResolve(
                SecretReference reference,
                ArgumentDigest expectedDigest,
                out FieldValue value
            )
            {
                // 封印の評価が実行することはありません。ここで秘密を実体化するのは
                // 便利さではなく、方針への違反になります。
                throw new InvalidOperationException(
                    "Seal evaluation never resolves secret values."
                );
            }
        }

        private static bool IsSatisfiedAssertionAt(ReplayPlan plan, EvidenceSequence required)
        {
            for (var index = 0; index < plan.Reading.Cuts.Count; index++)
            {
                if (plan.Reading.Cuts[index].Sequence.Equals(required))
                {
                    return plan.Reading.Cuts[index] is AssertionEvaluated assertion
                        && assertion.Outcome.Kind == PredicateEvaluationKind.Satisfied;
                }
            }

            return false;
        }
    }
}
