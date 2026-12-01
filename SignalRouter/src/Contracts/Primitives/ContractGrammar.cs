using System;

namespace SignalRouter.Contracts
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
                throw new ArgumentException(
                    $"Identifier must not exceed {MaxIdentifierLength} characters.",
                    parameterName
                );
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    throw new ArgumentException(
                        "Identifier must not contain control characters.",
                        parameterName
                    );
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
                        throw new ArgumentException(
                            "Text must not contain unpaired surrogates.",
                            parameterName
                        );
                    }

                    i++;
                }
                else if (char.IsLowSurrogate(value[i]))
                {
                    throw new ArgumentException(
                        "Text must not contain unpaired surrogates.",
                        parameterName
                    );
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
                throw new ArgumentException(
                    $"Code must not exceed {MaxCodeLength} characters.",
                    parameterName
                );
            }

            foreach (var character in value)
            {
                var isAsciiLetterOrDigit =
                    (character >= 'A' && character <= 'Z')
                    || (character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9');
                if (!isAsciiLetterOrDigit)
                {
                    throw new ArgumentException(
                        "Code must contain only ASCII letters and digits.",
                        parameterName
                    );
                }
            }

            return value;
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
