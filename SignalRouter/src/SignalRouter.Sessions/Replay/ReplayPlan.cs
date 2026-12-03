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
    public enum ArtifactProvenance
    {
        Untrusted = 0,

        Trusted = 1,
    }

    public sealed class ReplayTrustOptions
    {
        public ReplayTrustOptions(ArtifactProvenance provenance, bool acceptUntrustedArtifacts = false)
        {
            if (provenance != ArtifactProvenance.Trusted && provenance != ArtifactProvenance.Untrusted)
            {
                // 閉じる側に倒す。逆シリアル化された設定から来た未定義の出所が、信頼された経路に乗らないようにするため
                throw new ArgumentOutOfRangeException(nameof(provenance));
            }

            Provenance = provenance;
            AcceptUntrustedArtifacts = acceptUntrustedArtifacts;
        }

        public ArtifactProvenance Provenance { get; }

        public bool AcceptUntrustedArtifacts { get; }
    }

    public sealed class PredicateAllowlistEntry
    {
        public PredicateAllowlistEntry(RecordedPredicateRef reference, PredicateDefinition definition)
        {
            if (reference.IsDefault)
            {
                throw new ArgumentException("An allowlist entry requires a non-default reference.", nameof(reference));
            }

            Reference = reference;
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }

        public RecordedPredicateRef Reference { get; }

        public PredicateDefinition Definition { get; }
    }

    public sealed class ReplayAllowlist
    {
        public ReplayAllowlist(ImmutableArray<CompletionBinding> capabilities, ImmutableArray<StateSourceBinding> stateSources, ImmutableArray<PredicateAllowlistEntry> predicates, ReplayComparisonProfile supportedProfile)
        {
            for (var index = 0; index < predicates.Length; index++)
            {
                if (predicates[index] == null)
                {
                    throw new ArgumentException("Predicate allowlist entries must be non-null.", nameof(predicates));
                }
            }

            Capabilities = capabilities;
            StateSources = stateSources;
            Predicates = predicates;
            SupportedProfile = supportedProfile ?? throw new ArgumentNullException(nameof(supportedProfile));
        }

        public ImmutableArray<CompletionBinding> Capabilities { get; }

        public ImmutableArray<StateSourceBinding> StateSources { get; }

        public ImmutableArray<PredicateAllowlistEntry> Predicates { get; }

        public ReplayComparisonProfile SupportedProfile { get; }
    }

    public static class ReplayRefusalCodes
    {
        public const string UntrustedProvenance = "UntrustedProvenance";

        public const string ResourceLimit = "ResourceLimit";

        public const string ArtifactIntegrity = "ArtifactIntegrity";

        public const string OpenFailed = "OpenFailed";

        public const string ContractAllowlist = "ContractAllowlist";

        public const string PredicateDigestMismatch = "PredicateDigestMismatch";
    }

    public sealed class ReplayRefusal
    {
        public ReplayRefusal(string code)
        {
            Code = ContractGrammar.ValidateCode(code, nameof(code));
        }

        public string Code { get; }
    }

    public enum ReplayEntryKind
    {
        Completed,

        Rejected,

        PreCancelled,

        PreEffectFault,

        OutcomeUnknown,

        AdmittedOnly,
    }

    public sealed class ReplayEntry
    {
        public ReplayEntry(RequestId request, ReplayEntryKind kind, EvidenceCut admission, EvidenceCut? permit, EvidenceCut? terminal)
        {
            Request = request;
            Kind = kind;
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Permit = permit;
            Terminal = terminal;
        }

        public RequestId Request { get; }

        public ReplayEntryKind Kind { get; }

        public EvidenceCut Admission { get; }

        public EvidenceCut? Permit { get; }

        public EvidenceCut? Terminal { get; }
    }

    public enum ReplayStopKind
    {
        Contamination,

        WaitTiming,

        PredicateFault,

        CancellationTiming,

        OutcomeUnknown,

        PreEffectFault,

        RecordedUnevaluable,

        SecretUnresolvable,
    }

    public sealed class PlannedStop
    {
        public PlannedStop(EvidenceSequence position, ReplayStopKind kind, OutcomeReason? incomparability)
        {
            Position = position;
            Kind = kind;
            Incomparability = incomparability;
        }

        public EvidenceSequence Position { get; }

        public ReplayStopKind Kind { get; }

        public OutcomeReason? Incomparability { get; }
    }

    public sealed class ReplayPlan
    {
        public ReplayPlan(EvidenceCut opened, ReplayComparisonProfile profile, ArtifactClassification classification, ImmutableArray<ReplayEntry> entries, PlannedStop? stop, ArtifactReadResult reading)
        {
            Opened = opened ?? throw new ArgumentNullException(nameof(opened));
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            Classification = classification ?? throw new ArgumentNullException(nameof(classification));
            Entries = entries;
            Stop = stop;
            Reading = reading ?? throw new ArgumentNullException(nameof(reading));
        }

        public EvidenceCut Opened { get; }

        public ReplayComparisonProfile Profile { get; }

        public ArtifactClassification Classification { get; }

        public ImmutableArray<ReplayEntry> Entries { get; }

        public PlannedStop? Stop { get; }

        public ArtifactReadResult Reading { get; }
    }

    public sealed class PreScanResult
    {
        private PreScanResult(ReplayRefusal? refusal, OutcomeReason? incomparability, ReplayPlan? plan)
        {
            Refusal = refusal;
            Incomparability = incomparability;
            Plan = plan;
        }

        public ReplayRefusal? Refusal { get; }

        public OutcomeReason? Incomparability { get; }

        public ReplayPlan? Plan { get; }

        public static PreScanResult Refused(ReplayRefusal refusal) => new PreScanResult(refusal ?? throw new ArgumentNullException(nameof(refusal)), null, null);

        public static PreScanResult Incomparable(OutcomeReason reason) => new PreScanResult(null, reason, null);

        public static PreScanResult Planned(ReplayPlan plan) => new PreScanResult(null, null, plan ?? throw new ArgumentNullException(nameof(plan)));
    }
}
