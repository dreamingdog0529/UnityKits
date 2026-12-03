using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public static class ContractGrammar
    {
        public const int MaxIdentifierLength = 1024;

        public const int MaxCodeLength = 128;

        public static string ValidateIdentifier(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Identifier must not be empty.", parameterName);
            }

            if (value.Length > MaxIdentifierLength)
            {
                throw new ArgumentException($"Identifier must not exceed {MaxIdentifierLength} characters.", parameterName);
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    throw new ArgumentException("Identifier must not contain control characters.", parameterName);
                }
            }

            ValidateScalarText(value, parameterName);
            return value;
        }

        public static string ValidateScalarText(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsHighSurrogate(value[i]))
                {
                    if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                    {
                        throw new ArgumentException("Text must not contain unpaired surrogates.", parameterName);
                    }

                    i++;
                }
                else if (char.IsLowSurrogate(value[i]))
                {
                    throw new ArgumentException("Text must not contain unpaired surrogates.", parameterName);
                }
            }

            return value;
        }

        public static string ValidateCode(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Code must not be empty.", parameterName);
            }

            if (value.Length > MaxCodeLength)
            {
                throw new ArgumentException($"Code must not exceed {MaxCodeLength} characters.", parameterName);
            }

            foreach (var character in value)
            {
                var isAsciiLetterOrDigit = (character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z') || (character >= '0' && character <= '9');
                if (!isAsciiLetterOrDigit)
                {
                    throw new ArgumentException("Code must contain only ASCII letters and digits.", parameterName);
                }
            }

            return value;
        }

        internal static bool SequenceEquals<T>(System.Collections.Immutable.ImmutableArray<T> left, System.Collections.Immutable.ImmutableArray<T> right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            var comparer = System.Collections.Generic.EqualityComparer<T>.Default;
            for (var index = 0; index < left.Length; index++)
            {
                if (!comparer.Equals(left[index], right[index]))
                {
                    return false;
                }
            }

            return true;
        }

        internal static int SequenceHash<T>(System.Collections.Immutable.ImmutableArray<T> values)
        {
            var comparer = System.Collections.Generic.EqualityComparer<T>.Default;
            var hash = 17;
            foreach (var value in values)
            {
                hash = CombineHashes(hash, value == null ? 0 : comparer.GetHashCode(value));
            }

            return hash;
        }

        public static int CombineHashes(int first, int second)
        {
            unchecked
            {
                return (first * 397) ^ second;
            }
        }
    }
}
