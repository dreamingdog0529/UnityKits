using System;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    public sealed class ObservationBasis : IEquatable<ObservationBasis>
    {
        public ObservationBasis(string instanceId, long revision, string viewId, string domain, string scope, string viewVersion = ContractGrammar.DefaultVersion)
        {
            if (revision < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(revision), "Revision must be non-negative.");
            }

            InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));
            Revision = revision;
            ViewId = ContractGrammar.ValidateIdentifier(viewId, nameof(viewId));
            ViewVersion = ContractGrammar.ValidateVersion(viewVersion, nameof(viewVersion));
            Domain = ContractGrammar.ValidateIdentifier(domain, nameof(domain));
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
        }

        public string InstanceId { get; }

        public long Revision { get; }

        public string ViewId { get; }

        public string ViewVersion { get; }

        public string Domain { get; }

        public string Scope { get; }

        public bool Equals(ObservationBasis? other) =>
            other != null
            && string.Equals(InstanceId, other.InstanceId, StringComparison.Ordinal)
            && Revision == other.Revision
            && string.Equals(ViewId, other.ViewId, StringComparison.Ordinal)
            && string.Equals(ViewVersion, other.ViewVersion, StringComparison.Ordinal)
            && string.Equals(Domain, other.Domain, StringComparison.Ordinal)
            && string.Equals(Scope, other.Scope, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as ObservationBasis);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(InstanceId), Revision.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(ViewId));
            hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(ViewVersion));
            hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Domain));
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Scope));
        }

        public override string ToString() => $"{InstanceId}@{Revision.ToString(CultureInfo.InvariantCulture)}/{ViewId}@{ViewVersion}/{Domain}/{Scope}";
    }
}
