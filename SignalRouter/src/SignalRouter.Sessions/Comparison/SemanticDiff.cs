using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public sealed class SemanticDiffEntry : IEquatable<SemanticDiffEntry>
    {
        public const int MaxPathLength = 4 * ContractGrammar.MaxIdentifierLength;

        public SemanticDiffEntry(string path, string detailCode, string recorded, string actual)
        {
            Path = ValidatePath(path, nameof(path));
            DetailCode = ContractGrammar.ValidateCode(detailCode, nameof(detailCode));
            Recorded = ContractGrammar.ValidateScalarText(recorded, nameof(recorded));
            Actual = ContractGrammar.ValidateScalarText(actual, nameof(actual));
        }

        private static string ValidatePath(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("A diff path must not be empty.", parameterName);
            }

            if (value.Length > MaxPathLength)
            {
                throw new ArgumentException($"A diff path must not exceed {MaxPathLength} characters.", parameterName);
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    throw new ArgumentException("A diff path must not contain control characters.", parameterName);
                }
            }

            return ContractGrammar.ValidateScalarText(value, parameterName);
        }

        public string Path { get; }

        public string DetailCode { get; }

        public string Recorded { get; }

        public string Actual { get; }

        public bool Equals(SemanticDiffEntry? other) => other != null && string.Equals(Path, other.Path, StringComparison.Ordinal) && string.Equals(DetailCode, other.DetailCode, StringComparison.Ordinal) && string.Equals(Recorded, other.Recorded, StringComparison.Ordinal) && string.Equals(Actual, other.Actual, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as SemanticDiffEntry);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Path), StringComparer.Ordinal.GetHashCode(DetailCode));
            hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Recorded));
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Actual));
        }
    }

    public sealed class SemanticDiff
    {
        public SemanticDiff(ImmutableArray<SemanticDiffEntry> entries)
        {
            if (entries.Length == 0)
            {
                throw new ArgumentException("A diff carries at least one entry.", nameof(entries));
            }

            for (var index = 0; index < entries.Length; index++)
            {
                if (entries[index] == null)
                {
                    throw new ArgumentException("Diff entries must be non-null.", nameof(entries));
                }
            }

            Entries = entries;
        }

        public ImmutableArray<SemanticDiffEntry> Entries { get; }
    }
}
