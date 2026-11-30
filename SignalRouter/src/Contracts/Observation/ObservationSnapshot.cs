using System;

namespace SignalRouter.Contracts
{
    public sealed class ObservationSnapshot : IEquatable<ObservationSnapshot>
    {
        public ObservationSnapshot(
            ObservationBasis basis,
            ContentId contentId,
            CompletenessMap completeness
        )
        {
            Basis = basis ?? throw new ArgumentNullException(nameof(basis));
            ContentId = contentId;
            Completeness = completeness ?? throw new ArgumentNullException(nameof(completeness));
        }

        public ObservationBasis Basis { get; }

        public ContentId ContentId { get; }

        public bool IsAddressed => !ContentId.IsDefault;

        public CompletenessMap Completeness { get; }

        public bool Equals(ObservationSnapshot? other) =>
            other != null
            && Basis.Equals(other.Basis)
            && ContentId.Equals(other.ContentId)
            && Completeness.Equals(other.Completeness);

        public override bool Equals(object? obj) => Equals(obj as ObservationSnapshot);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Basis.GetHashCode(), ContentId.GetHashCode());
            return ContractGrammar.CombineHashes(hash, Completeness.GetHashCode());
        }

        public override string ToString() =>
            IsAddressed ? $"{Basis} [{ContentId}]" : $"{Basis} [unaddressed]";
    }
}
