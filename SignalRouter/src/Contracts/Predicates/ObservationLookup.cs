using System;

namespace SignalRouter.Contracts
{
    public sealed class ObservationBasis : IEquatable<ObservationBasis>
    {
        public ObservationBasis(
            RuntimeIncarnationId incarnation,
            SourceRevision revision,
            ViewContractRef view,
            SecurityDomainId domain,
            string scope
        )
        {
            if (incarnation.IsDefault)
            {
                throw new ArgumentException(
                    "ObservationBasis requires a non-default incarnation.",
                    nameof(incarnation)
                );
            }

            if (view.IsDefault)
            {
                throw new ArgumentException(
                    "ObservationBasis requires a non-default view contract.",
                    nameof(view)
                );
            }

            if (domain.IsDefault)
            {
                throw new ArgumentException(
                    "ObservationBasis requires a non-default security domain.",
                    nameof(domain)
                );
            }

            Incarnation = incarnation;
            Revision = revision;
            View = view;
            Domain = domain;
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
        }

        public RuntimeIncarnationId Incarnation { get; }

        public SourceRevision Revision { get; }

        public ViewContractRef View { get; }

        public SecurityDomainId Domain { get; }

        public string Scope { get; }

        public bool Equals(ObservationBasis? other) =>
            other != null
            && Incarnation.Equals(other.Incarnation)
            && Revision.Equals(other.Revision)
            && View.Equals(other.View)
            && Domain.Equals(other.Domain)
            && string.Equals(Scope, other.Scope, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as ObservationBasis);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(
                Incarnation.GetHashCode(),
                Revision.GetHashCode()
            );
            hash = ContractGrammar.CombineHashes(hash, View.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, Domain.GetHashCode());
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Scope));
        }

        public override string ToString() => $"{Incarnation}@{Revision}/{View}/{Domain}/{Scope}";
    }

    public enum FieldLookupKind
    {
        Present,

        Absent,

        Redacted,

        OutOfScope,

        Incomplete,
    }

    public readonly struct FieldLookup : IEquatable<FieldLookup>
    {
        private readonly FieldValue _value;
        private readonly CompletenessReason _reason;

        private FieldLookup(FieldLookupKind kind, FieldValue value, CompletenessReason reason)
        {
            Kind = kind;
            this._value = value;
            this._reason = reason;
        }

        public static FieldLookup Present(FieldValue value)
        {
            if (value.IsDefault)
            {
                throw new ArgumentException("A present lookup requires a value.", nameof(value));
            }

            return new FieldLookup(FieldLookupKind.Present, value, default);
        }

        public static FieldLookup Absent =>
            new FieldLookup(FieldLookupKind.Absent, default, default);

        public static FieldLookup Redacted =>
            new FieldLookup(FieldLookupKind.Redacted, default, default);

        public static FieldLookup OutOfScope =>
            new FieldLookup(FieldLookupKind.OutOfScope, default, default);

        public static FieldLookup Incomplete(CompletenessReason reason) =>
            new FieldLookup(FieldLookupKind.Incomplete, default, reason);

        public FieldLookupKind Kind { get; }

        public FieldValue Value =>
            Kind == FieldLookupKind.Present
                ? _value
                : throw new InvalidOperationException("Only a present lookup carries a value.");

        public CompletenessReason IncompleteReason =>
            Kind == FieldLookupKind.Incomplete
                ? _reason
                : throw new InvalidOperationException(
                    "Only an incomplete lookup carries a reason."
                );

        public UnevaluableReason ToUnevaluable()
        {
            switch (Kind)
            {
                case FieldLookupKind.Redacted:
                    return UnevaluableReason.Redacted;
                case FieldLookupKind.OutOfScope:
                    return UnevaluableReason.OutOfScope;
                case FieldLookupKind.Incomplete:
                    return CompletenessReasons.ToUnevaluable(_reason);
                default:
                    throw new InvalidOperationException(
                        "Present and absent lookups are evaluable; they map to no Unevaluable reason."
                    );
            }
        }

        public bool Equals(FieldLookup other) =>
            Kind == other.Kind && _value.Equals(other._value) && _reason == other._reason;

        public override bool Equals(object? obj) => obj is FieldLookup other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _value.GetHashCode());
            return ContractGrammar.CombineHashes(hash, (int)_reason);
        }

        public override string ToString() =>
            Kind == FieldLookupKind.Present ? $"Present({_value})"
            : Kind == FieldLookupKind.Incomplete ? $"Incomplete({_reason})"
            : Kind.ToString();

        public static bool operator ==(FieldLookup left, FieldLookup right) => left.Equals(right);

        public static bool operator !=(FieldLookup left, FieldLookup right) => !left.Equals(right);
    }

    public readonly struct CollectionCountLookup : IEquatable<CollectionCountLookup>
    {
        private readonly int _count;
        private readonly CompletenessReason _reason;

        private CollectionCountLookup(FieldLookupKind kind, int count, CompletenessReason reason)
        {
            Kind = kind;
            this._count = count;
            this._reason = reason;
        }

        public static CollectionCountLookup Present(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            return new CollectionCountLookup(FieldLookupKind.Present, count, default);
        }

        public static CollectionCountLookup Absent =>
            new CollectionCountLookup(FieldLookupKind.Absent, 0, default);

        public static CollectionCountLookup Redacted =>
            new CollectionCountLookup(FieldLookupKind.Redacted, 0, default);

        public static CollectionCountLookup OutOfScope =>
            new CollectionCountLookup(FieldLookupKind.OutOfScope, 0, default);

        public static CollectionCountLookup Incomplete(CompletenessReason reason) =>
            new CollectionCountLookup(FieldLookupKind.Incomplete, 0, reason);

        public FieldLookupKind Kind { get; }

        public int Count =>
            Kind == FieldLookupKind.Present
                ? _count
                : throw new InvalidOperationException("Only a present lookup carries a count.");

        public CompletenessReason IncompleteReason =>
            Kind == FieldLookupKind.Incomplete
                ? _reason
                : throw new InvalidOperationException(
                    "Only an incomplete lookup carries a reason."
                );

        public UnevaluableReason ToUnevaluable()
        {
            switch (Kind)
            {
                case FieldLookupKind.Redacted:
                    return UnevaluableReason.Redacted;
                case FieldLookupKind.OutOfScope:
                    return UnevaluableReason.OutOfScope;
                case FieldLookupKind.Incomplete:
                    return CompletenessReasons.ToUnevaluable(_reason);
                default:
                    throw new InvalidOperationException(
                        "Present and absent lookups are evaluable; they map to no Unevaluable reason."
                    );
            }
        }

        public bool Equals(CollectionCountLookup other) =>
            Kind == other.Kind && _count == other._count && _reason == other._reason;

        public override bool Equals(object? obj) =>
            obj is CollectionCountLookup other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _count);
            return ContractGrammar.CombineHashes(hash, (int)_reason);
        }

        public static bool operator ==(CollectionCountLookup left, CollectionCountLookup right) =>
            left.Equals(right);

        public static bool operator !=(CollectionCountLookup left, CollectionCountLookup right) =>
            !left.Equals(right);
    }

    public interface IObservationLookup
    {
        ObservationBasis Basis { get; }

        FieldLookup Lookup(FieldPath path);

        CollectionCountLookup CountCollection(FieldPath path);
    }
}
