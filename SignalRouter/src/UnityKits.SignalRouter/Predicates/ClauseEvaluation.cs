using System;

namespace UnityKits.SignalRouter.Predicates
{
    public readonly struct ClauseEvaluation : IEquatable<ClauseEvaluation>
    {
        public ClauseEvaluation(string clauseId, string expected, string actual)
        {
            ClauseId = ContractGrammar.ValidateIdentifier(clauseId, nameof(clauseId));
            Expected = ContractGrammar.ValidateIdentifier(expected, nameof(expected));
            Actual = ContractGrammar.ValidateIdentifier(actual, nameof(actual));
        }

        public string ClauseId { get; }

        public string Expected { get; }

        public string Actual { get; }

        public bool Equals(ClauseEvaluation other) => string.Equals(ClauseId, other.ClauseId, StringComparison.Ordinal) && string.Equals(Expected, other.Expected, StringComparison.Ordinal) && string.Equals(Actual, other.Actual, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ClauseEvaluation other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(ClauseId), StringComparer.Ordinal.GetHashCode(Expected));
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Actual));
        }

        public override string ToString() => $"{ClauseId}: expected {Expected}, actual {Actual}";

        public static bool operator ==(ClauseEvaluation left, ClauseEvaluation right) => left.Equals(right);

        public static bool operator !=(ClauseEvaluation left, ClauseEvaluation right) => !left.Equals(right);
    }
}
