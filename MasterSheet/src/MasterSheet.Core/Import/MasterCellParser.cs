using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MasterSheet.Core;

public static class MasterCellParser
{
    static readonly TimeSpan _regexTimeout = TimeSpan.FromMilliseconds(250);

    public static bool TryParse(
        CellValue cell,
        MasterColumn column,
        out object? value,
        out string? errorCode,
        out string? errorMessage
    )
    {
        value = null;
        errorCode = null;
        errorMessage = null;

        var text = cell.Text?.Trim();
        var isBlank = string.IsNullOrEmpty(text);

        if (isBlank)
        {
            if (
                column.Validation?.Sources.Any(s => s.Kind == MasterFieldValidationKind.NotBlank)
                == true
            )
            {
                errorCode = "Required";
                errorMessage = $"Column '{column.Name}' is required.";
                return false;
            }

            if (IsNullable(column.ClrType))
            {
                value = null;
                return true;
            }

            if (column.ClrType == typeof(string))
            {
                value = string.Empty;
                return true;
            }

            errorCode = "TypeMismatch";
            errorMessage = $"Column '{column.Name}' expects {column.TypeLabel} but cell is blank.";
            return false;
        }

        try
        {
            value = ParseNonBlank(text!, column);
        }
        catch (Exception ex)
            when (ex
                    is FormatException
                        or OverflowException
                        or ArgumentException
                        or InvalidCastException
            )
        {
            errorCode = "TypeMismatch";
            errorMessage =
                $"Column '{column.Name}' could not parse '{text}' as {column.TypeLabel}.";
            return false;
        }

        if (!TryValidateValue(value, column, text!, out errorCode, out errorMessage))
        {
            return false;
        }

        return true;
    }

    // 一意性・参照チェック用に、セルテキストをパース後の値へ寄せる。パースできない値はトリム済みテキストのまま比べる。
    internal static bool TryNormalizeForComparison(
        MasterColumn column,
        string? rawText,
        out object? normalized
    )
    {
        normalized = null;
        var text = rawText?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            normalized = ParseNonBlank(text!, column);
        }
        catch (Exception ex)
            when (ex
                    is FormatException
                        or OverflowException
                        or ArgumentException
                        or InvalidCastException
            )
        {
            normalized = text;
        }

        return true;
    }

    static object ParseNonBlank(string text, MasterColumn column)
    {
        var targetType = Nullable.GetUnderlyingType(column.ClrType) ?? column.ClrType;

        if (targetType == typeof(string))
        {
            return text;
        }

        if (targetType == typeof(int))
        {
            return int.Parse(text, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(long))
        {
            return long.Parse(text, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(float))
        {
            return float.Parse(text, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(double))
        {
            return double.Parse(text, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(bool))
        {
            if (bool.TryParse(text, out var b))
            {
                return b;
            }

            if (text == "1" || text.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (text == "0" || text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            throw new FormatException();
        }

        if (targetType == typeof(DateTime))
        {
            return DateTime.Parse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces
            );
        }

        if (targetType.IsEnum)
        {
            return Enum.Parse(targetType, text, ignoreCase: true);
        }

        return Convert.ChangeType(text, targetType, CultureInfo.InvariantCulture);
    }

    static bool TryValidateValue(
        object? value,
        MasterColumn column,
        string text,
        out string? errorCode,
        out string? errorMessage
    )
    {
        errorCode = null;
        errorMessage = null;
        if (column.Validation == null)
        {
            return true;
        }

        foreach (var source in column.Validation.Sources)
        {
            switch (source.Kind)
            {
                case MasterFieldValidationKind.NotBlank:
                    break;

                case MasterFieldValidationKind.NumberBetween:
                    var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    if (number < source.Min || number > source.Max)
                    {
                        errorCode = "Range";
                        errorMessage =
                            $"Column '{column.Name}' value {number} is outside [{source.Min}, {source.Max}].";
                        return false;
                    }

                    break;

                case MasterFieldValidationKind.CustomRegex:
                    if (source.Pattern == null)
                    {
                        errorCode = "Pattern";
                        errorMessage =
                            $"Column '{column.Name}' value '{text}' does not match pattern '{source.Pattern}'.";
                        return false;
                    }

                    bool matched;
                    try
                    {
                        matched = Regex.IsMatch(
                            text,
                            source.Pattern,
                            RegexOptions.None,
                            _regexTimeout
                        );
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        errorCode = "Pattern";
                        errorMessage =
                            $"Column '{column.Name}' pattern '{source.Pattern}' timed out.";
                        return false;
                    }
                    catch (ArgumentException)
                    {
                        errorCode = "Pattern";
                        errorMessage =
                            $"Column '{column.Name}' pattern '{source.Pattern}' is invalid.";
                        return false;
                    }

                    if (!matched)
                    {
                        errorCode = "Pattern";
                        errorMessage =
                            $"Column '{column.Name}' value '{text}' does not match pattern '{source.Pattern}'.";
                        return false;
                    }

                    break;

                case MasterFieldValidationKind.OneOfList:
                    if (source.Choices == null)
                    {
                        break;
                    }

                    var match = false;
                    foreach (var choice in source.Choices)
                    {
                        if (
                            string.Equals(choice, text, StringComparison.OrdinalIgnoreCase)
                            || (
                                value != null
                                && string.Equals(
                                    choice,
                                    value.ToString(),
                                    StringComparison.OrdinalIgnoreCase
                                )
                            )
                        )
                        {
                            match = true;
                            break;
                        }
                    }

                    if (!match)
                    {
                        errorCode = "Choices";
                        errorMessage =
                            $"Column '{column.Name}' value '{text}' is not one of: {string.Join(", ", source.Choices)}.";
                        return false;
                    }

                    break;

                case MasterFieldValidationKind.Boolean:
                case MasterFieldValidationKind.DateIsValid:
                case MasterFieldValidationKind.UniqueValue:
                    break;
            }
        }

        return true;
    }

    static bool IsNullable(Type type) =>
        !type.IsValueType || Nullable.GetUnderlyingType(type) != null;
}
