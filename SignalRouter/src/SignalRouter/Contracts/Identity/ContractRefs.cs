using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public readonly struct CapabilityRef : IEquatable<CapabilityRef>
    {
        public CapabilityRef(CapabilityId id, ContractVersion version)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("Contract reference requires a non-default id.", nameof(id));
            }

            Id = id;
            Version = version;
        }

        public CapabilityId Id { get; }

        public ContractVersion Version { get; }

        public bool IsDefault => Id.IsDefault;

        public bool Equals(CapabilityRef other) => Id.Equals(other.Id) && Version.Equals(other.Version);

        public override bool Equals(object? obj) => obj is CapabilityRef other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Id.GetHashCode(), Version.GetHashCode());

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(CapabilityRef left, CapabilityRef right) => left.Equals(right);

        public static bool operator !=(CapabilityRef left, CapabilityRef right) => !left.Equals(right);
    }

    public readonly struct CompletionProfileRef : IEquatable<CompletionProfileRef>
    {
        public CompletionProfileRef(CompletionProfileId id, ContractVersion version)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("Contract reference requires a non-default id.", nameof(id));
            }

            Id = id;
            Version = version;
        }

        public CompletionProfileId Id { get; }

        public ContractVersion Version { get; }

        public bool IsDefault => Id.IsDefault;

        public bool Equals(CompletionProfileRef other) => Id.Equals(other.Id) && Version.Equals(other.Version);

        public override bool Equals(object? obj) => obj is CompletionProfileRef other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Id.GetHashCode(), Version.GetHashCode());

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(CompletionProfileRef left, CompletionProfileRef right) => left.Equals(right);

        public static bool operator !=(CompletionProfileRef left, CompletionProfileRef right) => !left.Equals(right);
    }

    public readonly struct ViewContractRef : IEquatable<ViewContractRef>
    {
        public ViewContractRef(ViewContractId id, ContractVersion version)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("Contract reference requires a non-default id.", nameof(id));
            }

            Id = id;
            Version = version;
        }

        public ViewContractId Id { get; }

        public ContractVersion Version { get; }

        public bool IsDefault => Id.IsDefault;

        public bool Equals(ViewContractRef other) => Id.Equals(other.Id) && Version.Equals(other.Version);

        public override bool Equals(object? obj) => obj is ViewContractRef other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Id.GetHashCode(), Version.GetHashCode());

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(ViewContractRef left, ViewContractRef right) => left.Equals(right);

        public static bool operator !=(ViewContractRef left, ViewContractRef right) => !left.Equals(right);
    }

    public readonly struct StateSourceContractRef : IEquatable<StateSourceContractRef>
    {
        public StateSourceContractRef(StateSourceContractId id, ContractVersion version)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("Contract reference requires a non-default id.", nameof(id));
            }

            Id = id;
            Version = version;
        }

        public StateSourceContractId Id { get; }

        public ContractVersion Version { get; }

        public bool IsDefault => Id.IsDefault;

        public bool Equals(StateSourceContractRef other) => Id.Equals(other.Id) && Version.Equals(other.Version);

        public override bool Equals(object? obj) => obj is StateSourceContractRef other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Id.GetHashCode(), Version.GetHashCode());

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(StateSourceContractRef left, StateSourceContractRef right) => left.Equals(right);

        public static bool operator !=(StateSourceContractRef left, StateSourceContractRef right) => !left.Equals(right);
    }

    public readonly struct RecordedPredicateRef : IEquatable<RecordedPredicateRef>
    {
        public RecordedPredicateRef(RecordedPredicateId id, ContractVersion version)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("Contract reference requires a non-default id.", nameof(id));
            }

            Id = id;
            Version = version;
        }

        public RecordedPredicateId Id { get; }

        public ContractVersion Version { get; }

        public bool IsDefault => Id.IsDefault;

        public bool Equals(RecordedPredicateRef other) => Id.Equals(other.Id) && Version.Equals(other.Version);

        public override bool Equals(object? obj) => obj is RecordedPredicateRef other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Id.GetHashCode(), Version.GetHashCode());

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(RecordedPredicateRef left, RecordedPredicateRef right) => left.Equals(right);

        public static bool operator !=(RecordedPredicateRef left, RecordedPredicateRef right) => !left.Equals(right);
    }

    public readonly struct ReplayComparisonProfileRef : IEquatable<ReplayComparisonProfileRef>
    {
        public ReplayComparisonProfileRef(ReplayComparisonProfileId id, ContractVersion version)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("Contract reference requires a non-default id.", nameof(id));
            }

            Id = id;
            Version = version;
        }

        public ReplayComparisonProfileId Id { get; }

        public ContractVersion Version { get; }

        public bool IsDefault => Id.IsDefault;

        public bool Equals(ReplayComparisonProfileRef other) => Id.Equals(other.Id) && Version.Equals(other.Version);

        public override bool Equals(object? obj) => obj is ReplayComparisonProfileRef other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Id.GetHashCode(), Version.GetHashCode());

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(ReplayComparisonProfileRef left, ReplayComparisonProfileRef right) => left.Equals(right);

        public static bool operator !=(ReplayComparisonProfileRef left, ReplayComparisonProfileRef right) => !left.Equals(right);
    }
}
