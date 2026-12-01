using System;

namespace SignalRouter.Contracts
{
    public enum QueryAnswerKind
    {
        Pending,
        Terminal,
        RuntimeUnavailable,
        OutcomeUnknown,
    }

    public readonly struct QueryAnswer : IEquatable<QueryAnswer>
    {
        private readonly InteractionOutcome _terminal;
        private readonly RejectionReason _rejectionReason;

        private QueryAnswer(QueryAnswerKind kind, InteractionOutcome terminal)
            : this(kind, terminal, default) { }

        private QueryAnswer(
            QueryAnswerKind kind,
            InteractionOutcome terminal,
            RejectionReason rejectionReason
        )
        {
            Kind = kind;
            this._terminal = terminal;
            this._rejectionReason = rejectionReason;
        }

        public static QueryAnswer Pending => new QueryAnswer(QueryAnswerKind.Pending, default);

        public static QueryAnswer RuntimeUnavailable =>
            new QueryAnswer(QueryAnswerKind.RuntimeUnavailable, default);

        public static QueryAnswer OutcomeUnknown =>
            new QueryAnswer(QueryAnswerKind.OutcomeUnknown, default);

        public static QueryAnswer Terminal(InteractionOutcome outcome)
        {
            if (outcome == InteractionOutcome.OutcomeUnknown)
            {
                throw new ArgumentException(
                    "A terminal answer never carries OutcomeUnknown; answer OutcomeUnknown itself instead.",
                    nameof(outcome)
                );
            }

            return new QueryAnswer(QueryAnswerKind.Terminal, outcome);
        }

        public static QueryAnswer Rejected(RejectionReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "A rejected answer requires a non-default rejection reason.",
                    nameof(reason)
                );
            }

            return new QueryAnswer(QueryAnswerKind.Terminal, InteractionOutcome.Rejected, reason);
        }

        public QueryAnswerKind Kind { get; }

        public InteractionOutcome TerminalOutcome =>
            Kind == QueryAnswerKind.Terminal
                ? _terminal
                : throw new InvalidOperationException(
                    "Only a Terminal answer carries an interaction outcome."
                );

        public RejectionReason RejectionReason =>
            Kind == QueryAnswerKind.Terminal
            && _terminal == InteractionOutcome.Rejected
            && !_rejectionReason.IsDefault
                ? _rejectionReason
                : throw new InvalidOperationException(
                    "Only a rejected terminal answer carries a rejection reason."
                );

        public bool Equals(QueryAnswer other) =>
            Kind == other.Kind
            && _terminal == other._terminal
            && _rejectionReason == other._rejectionReason;

        public override bool Equals(object? obj) => obj is QueryAnswer other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(
                ContractGrammar.CombineHashes((int)Kind, (int)_terminal),
                _rejectionReason.GetHashCode()
            );

        public override string ToString() =>
            Kind == QueryAnswerKind.Terminal
                ? _rejectionReason.IsDefault
                    ? $"Terminal({_terminal})"
                    : $"Terminal({_terminal}:{_rejectionReason.Value})"
                : Kind.ToString();

        public static bool operator ==(QueryAnswer left, QueryAnswer right) => left.Equals(right);

        public static bool operator !=(QueryAnswer left, QueryAnswer right) => !left.Equals(right);
    }
}
