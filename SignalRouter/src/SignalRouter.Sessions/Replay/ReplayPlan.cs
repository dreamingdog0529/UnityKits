using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public sealed class ReplayRefusal
    {
        public ReplayRefusal(string code)
        {
            Code = ContractGrammar.ValidateCode(code, nameof(code));
        }

        public string Code { get; }
    }

    public static class ReplayRefusalCodes
    {
        public const string SessionIntegrity = "SessionIntegrity";

        public const string ResourceLimit = "ResourceLimit";

        public const string UntrustedProvenance = "UntrustedProvenance";

        public const string ContractAllowlist = "ContractAllowlist";

        public const string PredicateDigestMismatch = "PredicateDigestMismatch";

        public const string OpenFailed = "OpenFailed";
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
        public PlannedStop(ReplayStopKind kind, long position, string detailCode)
        {
            Kind = kind;
            Position = position;
            DetailCode = ContractGrammar.ValidateCode(detailCode, nameof(detailCode));
        }

        public ReplayStopKind Kind { get; }

        public long Position { get; }

        public string DetailCode { get; }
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
        public ReplayEntry(OperationId operationId, ReplayEntryKind kind, EvidenceCheckpoint admission, EvidenceCheckpoint? dispatch, EvidenceCheckpoint? terminal)
        {
            OperationId = operationId;
            Kind = kind;
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Dispatch = dispatch;
            Terminal = terminal;
        }

        public OperationId OperationId { get; }

        public ReplayEntryKind Kind { get; }

        public EvidenceCheckpoint Admission { get; }

        public EvidenceCheckpoint? Dispatch { get; }

        public EvidenceCheckpoint? Terminal { get; }
    }

    public sealed class ReplayPlan
    {
        internal ReplayPlan(bool isExecutable, ReplayRefusal? refusal, OutcomeReason? incomparability, IReadOnlyList<StaticReplayHazard> hazards, ReplayVerificationResult verification, IReadOnlyList<SecretReference> requiredSecrets, EvidenceCheckpoint? opened, ReplayComparisonProfile? profile, SessionClassification? classification, ImmutableArray<ReplayEntry> entries, PlannedStop? stop, SessionReadResult? reading, ReplayOptions options)
        {
            IsExecutable = isExecutable;
            Refusal = refusal;
            Incomparability = incomparability;
            Hazards = hazards;
            Verification = verification;
            RequiredSecrets = requiredSecrets;
            Opened = opened;
            Profile = profile;
            Classification = classification;
            Entries = entries;
            Stop = stop;
            Reading = reading;
            Options = options;
        }

        public bool IsExecutable { get; }

        public ReplayRefusal? Refusal { get; }

        public OutcomeReason? Incomparability { get; }

        public IReadOnlyList<StaticReplayHazard> Hazards { get; }

        public ReplayVerificationResult Verification { get; }

        public IReadOnlyList<SecretReference> RequiredSecrets { get; }

        public EvidenceCheckpoint? Opened { get; }

        public ReplayComparisonProfile? Profile { get; }

        public SessionClassification? Classification { get; }

        public ImmutableArray<ReplayEntry> Entries { get; }

        public PlannedStop? Stop { get; }

        public SessionReadResult? Reading { get; }

        internal ReplayOptions Options { get; }
    }
}
