using System;

namespace SignalRouter.Contracts
{
    public enum CausalityKind
    {
        Root,

        Continuation,

        ExternalTrigger,
    }

    public sealed class Causality : IEquatable<Causality>
    {
        private static readonly Causality _rootInstance = new Causality(
            CausalityKind.Root,
            null,
            null
        );

        private readonly ContinuationLink? _continuation;

        private Causality(
            CausalityKind kind,
            ContinuationLink? continuation,
            string? externalTriggerHint
        )
        {
            Kind = kind;
            this._continuation = continuation;
            ExternalTriggerHint = externalTriggerHint;
        }

        public CausalityKind Kind { get; }

        public ContinuationLink? Continuation => _continuation;

        public string? ExternalTriggerHint { get; }

        public static Causality Root() => _rootInstance;

        public static Causality OfContinuation(ContinuationLink link)
        {
            if (link.IsDefault)
            {
                throw new ArgumentException(
                    "Continuation causality requires a non-default link.",
                    nameof(link)
                );
            }

            return new Causality(CausalityKind.Continuation, link, null);
        }

        public static Causality OfExternalTrigger(string? hint)
        {
            if (hint != null)
            {
                ContractGrammar.ValidateIdentifier(hint, nameof(hint));
            }

            return new Causality(CausalityKind.ExternalTrigger, null, hint);
        }

        public bool Equals(Causality? other) =>
            other != null
            && Kind == other.Kind
            && Nullable.Equals(_continuation, other._continuation)
            && string.Equals(
                ExternalTriggerHint,
                other.ExternalTriggerHint,
                StringComparison.Ordinal
            );

        public override bool Equals(object? obj) => Equals(obj as Causality);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _continuation?.GetHashCode() ?? 0);
            return ContractGrammar.CombineHashes(
                hash,
                ExternalTriggerHint == null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(ExternalTriggerHint)
            );
        }

        public override string ToString() =>
            Kind == CausalityKind.Continuation ? $"Continuation({_continuation})" : Kind.ToString();
    }
}
