using System;

namespace UnityKits.SignalRouter
{
    public sealed class InvocationContext : IEquatable<InvocationContext>
    {
        public const string DefaultOrigin = "in-process";

        public InvocationContext(Principal? principal = null, string? origin = null, Provenance provenance = Provenance.Automation, Causality? causality = null, string? correlationId = null)
        {
            Principal = principal ?? Principal.Default;
            Origin = origin == null ? DefaultOrigin : ContractGrammar.ValidateIdentifier(origin, nameof(origin));
            Provenance = provenance;
            Causality = causality ?? Causality.Root();
            CorrelationId = correlationId == null ? null : ContractGrammar.ValidateIdentifier(correlationId, nameof(correlationId));
        }

        public static InvocationContext Default { get; } = new InvocationContext();

        public Principal Principal { get; }

        public string Origin { get; }

        public Provenance Provenance { get; }

        public Causality Causality { get; }

        public string? CorrelationId { get; }

        public bool Equals(InvocationContext? other) =>
            other != null
            && Principal.Equals(other.Principal)
            && string.Equals(Origin, other.Origin, StringComparison.Ordinal)
            && Provenance == other.Provenance
            && Causality.Equals(other.Causality)
            && string.Equals(CorrelationId, other.CorrelationId, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as InvocationContext);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Principal.GetHashCode(), StringComparer.Ordinal.GetHashCode(Origin));
            hash = ContractGrammar.CombineHashes(hash, (int)Provenance);
            hash = ContractGrammar.CombineHashes(hash, Causality.GetHashCode());
            return ContractGrammar.CombineHashes(hash, CorrelationId == null ? 0 : StringComparer.Ordinal.GetHashCode(CorrelationId));
        }
    }
}
