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
        private readonly InteractionOutcome terminal;
        private readonly RejectionReason rejectionReason;

        private QueryAnswer(QueryAnswerKind kind, InteractionOutcome terminal)
            : this(kind, terminal, default) { }

        private QueryAnswer(
            QueryAnswerKind kind,
            InteractionOutcome terminal,
            RejectionReason rejectionReason
        )
        {
            Kind = kind;
            this.terminal = terminal;
            this.rejectionReason = rejectionReason;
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
                ? terminal
                : throw new InvalidOperationException(
                    "Only a Terminal answer carries an interaction outcome."
                );

        public RejectionReason RejectionReason =>
            Kind == QueryAnswerKind.Terminal
            && terminal == InteractionOutcome.Rejected
            && !rejectionReason.IsDefault
                ? rejectionReason
                : throw new InvalidOperationException(
                    "Only a rejected terminal answer carries a rejection reason."
                );

        public bool Equals(QueryAnswer other) =>
            Kind == other.Kind
            && terminal == other.terminal
            && rejectionReason == other.rejectionReason;

        public override bool Equals(object? obj) => obj is QueryAnswer other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(
                ContractGrammar.CombineHashes((int)Kind, (int)terminal),
                rejectionReason.GetHashCode()
            );

        public override string ToString() =>
            Kind == QueryAnswerKind.Terminal
                ? rejectionReason.IsDefault
                    ? $"Terminal({terminal})"
                    : $"Terminal({terminal}:{rejectionReason.Value})"
                : Kind.ToString();

        public static bool operator ==(QueryAnswer left, QueryAnswer right) => left.Equals(right);

        public static bool operator !=(QueryAnswer left, QueryAnswer right) => !left.Equals(right);
    }
}
