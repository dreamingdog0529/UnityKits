using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public readonly struct OutcomeReason : IEquatable<OutcomeReason>
    {
        private readonly string? _value;

        public OutcomeReason(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static OutcomeReason RequestIdConflict => new OutcomeReason("RequestIdConflict");

        public static OutcomeReason CapacityExhausted => new OutcomeReason("CapacityExhausted");

        public static OutcomeReason ReentrantDispatch => new OutcomeReason("ReentrantDispatch");

        public static OutcomeReason TargetNotFound => new OutcomeReason("TargetNotFound");

        public static OutcomeReason CapabilityUnavailable => new OutcomeReason("CapabilityUnavailable");

        public static OutcomeReason PreconditionFailed => new OutcomeReason("PreconditionFailed");

        public static OutcomeReason IncarnationMismatch => new OutcomeReason("IncarnationMismatch");

        public static OutcomeReason UnkeyedTarget => new OutcomeReason("UnkeyedTarget");

        public static OutcomeReason SizeLimit => new OutcomeReason("SizeLimit");

        public static OutcomeReason ExternalMutation => new OutcomeReason("ExternalMutation");

        public static OutcomeReason SinkFault => new OutcomeReason("SinkFault");

        public static OutcomeReason ContractChanged => new OutcomeReason("ContractChanged");

        public static OutcomeReason IncarnationChanged => new OutcomeReason("IncarnationChanged");

        public static OutcomeReason Redacted => new OutcomeReason("Redacted");

        public static OutcomeReason OutOfScope => new OutcomeReason("OutOfScope");

        public static OutcomeReason Incoverage => new OutcomeReason("Incoverage");

        public static OutcomeReason UnsupportedContract => new OutcomeReason("UnsupportedContract");

        public static OutcomeReason SourceUnavailable => new OutcomeReason("SourceUnavailable");

        public static OutcomeReason Stale => new OutcomeReason("Stale");

        public static OutcomeReason UnsupportedProfileVersion => new OutcomeReason("UnsupportedProfileVersion");

        public static OutcomeReason UnknownMandatoryExtension => new OutcomeReason("UnknownMandatoryExtension");

        public static OutcomeReason MissingMigration => new OutcomeReason("MissingMigration");

        public static OutcomeReason Contamination => new OutcomeReason("Contamination");

        public static OutcomeReason CancellationTiming => new OutcomeReason("CancellationTiming");

        public static OutcomeReason TemporalPredicate => new OutcomeReason("TemporalPredicate");

        public static OutcomeReason PredicateFault => new OutcomeReason("PredicateFault");

        public static OutcomeReason CompletionPostconditionNotSatisfied => new OutcomeReason("CompletionPostconditionNotSatisfied");

        public static OutcomeReason EvidenceUnavailable => new OutcomeReason("EvidenceUnavailable");

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default OutcomeReason carries no value.");

        public bool IsCanonical => Equals(RequestIdConflict) || Equals(CapacityExhausted) || Equals(ReentrantDispatch) || Equals(TargetNotFound) || Equals(CapabilityUnavailable) || Equals(PreconditionFailed) || Equals(IncarnationMismatch) || Equals(UnkeyedTarget) || Equals(SizeLimit) || Equals(ExternalMutation) || Equals(SinkFault) || Equals(ContractChanged) || Equals(IncarnationChanged) || Equals(Redacted) || Equals(OutOfScope) || Equals(Incoverage) || Equals(UnsupportedContract) || Equals(SourceUnavailable) || Equals(Stale) || Equals(UnsupportedProfileVersion) || Equals(UnknownMandatoryExtension) || Equals(MissingMigration) || Equals(Contamination) || Equals(CancellationTiming) || Equals(TemporalPredicate) || Equals(PredicateFault) || Equals(CompletionPostconditionNotSatisfied) || Equals(EvidenceUnavailable);

        public bool Equals(OutcomeReason other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is OutcomeReason other && Equals(other);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(OutcomeReason left, OutcomeReason right) => left.Equals(right);

        public static bool operator !=(OutcomeReason left, OutcomeReason right) => !left.Equals(right);
    }
}
