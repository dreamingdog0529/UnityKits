using System;

namespace UnityKits.SignalRouter
{
    public sealed class ObservationBasis : IEquatable<ObservationBasis>
    {
        public ObservationBasis(RuntimeIncarnationId incarnation, SourceRevision revision, ViewContractRef view, SecurityDomainId domain, string scope)
        {
            if (incarnation.IsDefault)
            {
                throw new ArgumentException("ObservationBasis requires a non-default incarnation.", nameof(incarnation));
            }

            if (view.IsDefault)
            {
                throw new ArgumentException("ObservationBasis requires a non-default view contract.", nameof(view));
            }

            if (domain.IsDefault)
            {
                throw new ArgumentException("ObservationBasis requires a non-default security domain.", nameof(domain));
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

        public bool Equals(ObservationBasis? other) => other != null && Incarnation.Equals(other.Incarnation) && Revision.Equals(other.Revision) && View.Equals(other.View) && Domain.Equals(other.Domain) && string.Equals(Scope, other.Scope, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as ObservationBasis);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Incarnation.GetHashCode(), Revision.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, View.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, Domain.GetHashCode());
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Scope));
        }

        public override string ToString() => $"{Incarnation}@{Revision}/{View}/{Domain}/{Scope}";
    }
}
