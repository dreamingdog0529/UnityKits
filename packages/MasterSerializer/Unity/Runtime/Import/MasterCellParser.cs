using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

internal static class MasterCellParser
{
    const int RegexTimeoutMilliseconds = 250;
    const int MaxRegexCacheSize = 256;
    const char ArraySeparator = ',';

    static readonly TimeSpan _regexTimeout = TimeSpan.FromMilliseconds(RegexTimeoutMilliseconds);
    static readonly ConcurrentDictionary<string, Regex> _regexCache = new(StringComparer.Ordinal);

    public static bool TryValidateCell(
        CellValue cell,
        MasterColumn column,
        out string? errorCode,
        out string? errorMessage
    )
    {
        errorCode = null;
        errorMessage = null;

        var text = cell.RawText.Trim();
        var isBlank = text.Length == 0;
        var constraints = column.Constraints;

        if (isBlank)
        {
            if (constraints.IsRequired)
            {
                errorCode = "Required";
                errorMessage = $"Column '{column.Name}' is required.";
                return false;
            }

            if (
                column.IsNullable
                || column.ValueType
                    is MasterValueType.String
                        or MasterValueType.StringArray
                        or MasterValueType.Int32Array
            )
            {
                return true;
            }

            errorCode = "TypeMismatch";
            errorMessage = $"Column '{column.Name}' expects {column.ValueType} but cell is blank.";
            return false;
        }

        double? numericValue = null;
        switch (column.ValueType)
        {
            case MasterValueType.String:
                break;

            case MasterValueType.Int32:
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var int32Val))
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as Int32.";
                    return false;
                }

                numericValue = int32Val;
                break;

            case MasterValueType.Int64:
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var int64Val))
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as Int64.";
                    return false;
                }

                numericValue = int64Val;
                break;

            case MasterValueType.Single:
                if (
                    !float.TryParse(
                        text,
                        NumberStyles.Float | NumberStyles.AllowThousands,
                        CultureInfo.InvariantCulture,
                        out var singleVal
                    )
                    || float.IsNaN(singleVal)
                    || float.IsInfinity(singleVal)
                )
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as Single.";
                    return false;
                }

                numericValue = singleVal;
                break;

            case MasterValueType.Double:
                if (
                    !double.TryParse(
                        text,
                        NumberStyles.Float | NumberStyles.AllowThousands,
                        CultureInfo.InvariantCulture,
                        out var doubleVal
                    )
                    || double.IsNaN(doubleVal)
                    || double.IsInfinity(doubleVal)
                )
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as Double.";
                    return false;
                }

                numericValue = doubleVal;
                break;

            case MasterValueType.Decimal:
                if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var decimalVal))
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as Decimal.";
                    return false;
                }

                numericValue = (double)decimalVal;
                break;

            case MasterValueType.Boolean:
                if (!TryParseBoolean(text, out _))
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as Boolean.";
                    return false;
                }

                break;

            case MasterValueType.DateTime:
                if (
                    !DateTime.TryParse(
                        text,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces,
                        out _
                    )
                )
                {
                    errorCode = "TypeMismatch";
                    errorMessage = $"Column '{column.Name}' could not parse '{text}' as DateTime.";
                    return false;
                }

                break;

            case MasterValueType.Enum:
                if (column.EnumValues != null && column.EnumValues.Count > 0)
                {
                    var matchedEnum = false;
                    for (var i = 0; i < column.EnumValues.Count; i++)
                    {
                        if (string.Equals(column.EnumValues[i], text, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedEnum = true;
                            break;
                        }
                    }

                    if (!matchedEnum)
                    {
                        errorCode = "TypeMismatch";
                        errorMessage =
                            $"Column '{column.Name}' could not parse '{text}' as Enum ({string.Join(", ", column.EnumValues)}).";
                        return false;
                    }
                }

                break;

            case MasterValueType.StringArray:
                break;

            case MasterValueType.Int32Array:
            {
                var parts = text.Split(ArraySeparator);
                for (var i = 0; i < parts.Length; i++)
                {
                    if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    {
                        errorCode = "TypeMismatch";
                        errorMessage =
                            $"Column '{column.Name}' could not parse element '{parts[i].Trim()}' in '{text}' as Int32.";
                        return false;
                    }
                }

                break;
            }
        }

        if (numericValue.HasValue && (constraints.MinValue.HasValue || constraints.MaxValue.HasValue))
        {
            var min = constraints.MinValue ?? double.NegativeInfinity;
            var max = constraints.MaxValue ?? double.PositiveInfinity;
            if (!(numericValue.Value >= min && numericValue.Value <= max))
            {
                errorCode = "Range";
                errorMessage =
                    $"Column '{column.Name}' value {numericValue.Value.ToString(CultureInfo.InvariantCulture)} is outside [{min.ToString(CultureInfo.InvariantCulture)}, {max.ToString(CultureInfo.InvariantCulture)}].";
                return false;
            }
        }

        if (constraints.Choices != null && constraints.Choices.Count > 0)
        {
            var matched = false;
            for (var i = 0; i < constraints.Choices.Count; i++)
            {
                if (string.Equals(constraints.Choices[i], text, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                errorCode = "Choices";
                errorMessage =
                    $"Column '{column.Name}' value '{text}' is not one of: {string.Join(", ", constraints.Choices)}.";
                return false;
            }
        }

        if (constraints.Pattern != null)
        {
            bool matched;
            try
            {
                var regex = GetOrCreateRegex(constraints.Pattern);
                matched = regex.IsMatch(text);
            }
            catch (RegexMatchTimeoutException)
            {
                errorCode = "Pattern";
                errorMessage = $"Column '{column.Name}' pattern '{constraints.Pattern}' timed out.";
                return false;
            }
            catch (ArgumentException)
            {
                errorCode = "Pattern";
                errorMessage = $"Column '{column.Name}' pattern '{constraints.Pattern}' is invalid.";
                return false;
            }

            if (!matched)
            {
                errorCode = "Pattern";
                errorMessage = $"Column '{column.Name}' value '{text}' does not match pattern '{constraints.Pattern}'.";
                return false;
            }
        }

        return true;
    }

    public static bool TryNormalizeKey(MasterColumn column, string? rawText, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            normalized = string.Empty;
            return false;
        }

        var text = rawText!.Trim();
        switch (column.ValueType)
        {
            case MasterValueType.Int32:
                normalized = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i32)
                    ? i32.ToString(CultureInfo.InvariantCulture)
                    : text;
                return true;

            case MasterValueType.Int64:
                normalized = long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i64)
                    ? i64.ToString(CultureInfo.InvariantCulture)
                    : text;
                return true;

            case MasterValueType.Single:
                normalized = float.TryParse(
                    text,
                    NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture,
                    out var f32
                )
                    ? f32.ToString("R", CultureInfo.InvariantCulture)
                    : text;
                return true;

            case MasterValueType.Double:
                normalized = double.TryParse(
                    text,
                    NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture,
                    out var f64
                )
                    ? f64.ToString("R", CultureInfo.InvariantCulture)
                    : text;
                return true;

            case MasterValueType.Decimal:
                normalized = decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var dec)
                    ? dec.ToString("G29", CultureInfo.InvariantCulture)
                    : text;
                return true;

            case MasterValueType.Boolean:
                normalized = TryParseBoolean(text, out var b) ? (b ? "True" : "False") : text;
                return true;

            case MasterValueType.DateTime:
                normalized = DateTime.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces,
                    out var dt
                )
                    ? dt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)
                    : text;
                return true;

            case MasterValueType.Enum:
                if (column.EnumValues != null)
                {
                    for (var i = 0; i < column.EnumValues.Count; i++)
                    {
                        if (string.Equals(column.EnumValues[i], text, StringComparison.OrdinalIgnoreCase))
                        {
                            normalized = column.EnumValues[i];
                            return true;
                        }
                    }
                }

                normalized = text.ToUpperInvariant();
                return true;

            default:
                normalized = text;
                return true;
        }
    }

    static Regex GetOrCreateRegex(string pattern)
    {
        if (_regexCache.TryGetValue(pattern, out var cached))
        {
            return cached;
        }

        var created = new Regex(pattern, RegexOptions.Compiled, _regexTimeout);
        if (_regexCache.Count < MaxRegexCacheSize)
        {
            _regexCache.TryAdd(pattern, created);
        }

        return created;
    }

    static bool TryParseBoolean(string text, out bool value)
    {
        if (bool.TryParse(text, out value))
        {
            return true;
        }

        if (text == "1")
        {
            value = true;
            return true;
        }

        if (text == "0")
        {
            value = false;
            return true;
        }

        value = false;
        return false;
    }
}
