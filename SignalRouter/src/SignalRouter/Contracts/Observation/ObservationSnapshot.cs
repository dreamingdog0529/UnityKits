using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class ObservationSnapshot : IEquatable<ObservationSnapshot>
    {
        public ObservationSnapshot(ObservationBasis basis, ContentId contentId, CoverageMap coverage)
        {
            Basis = basis ?? throw new ArgumentNullException(nameof(basis));
            ContentId = contentId;
            Coverage = coverage ?? throw new ArgumentNullException(nameof(coverage));
        }

        public ObservationBasis Basis { get; }

        public ContentId ContentId { get; }

        public bool IsAddressed => !ContentId.IsDefault;

        public CoverageMap Coverage { get; }

        public bool Equals(ObservationSnapshot? other) => other != null && Basis.Equals(other.Basis) && ContentId.Equals(other.ContentId) && Coverage.Equals(other.Coverage);

        public override bool Equals(object? obj) => Equals(obj as ObservationSnapshot);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Basis.GetHashCode(), ContentId.GetHashCode());
            return ContractGrammar.CombineHashes(hash, Coverage.GetHashCode());
        }

        public override string ToString() => IsAddressed ? $"{Basis} [{ContentId}]" : $"{Basis} [unaddressed]";
    }
}
