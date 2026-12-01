using System;
using System.Collections.Generic;

namespace MasterSheet.Core;

public enum MasterFieldValidationKind
{
    OneOfList,
    Boolean,
    DateIsValid,
    NumberBetween,
    CustomRegex,
    NotBlank,
    UniqueValue,
    Reference,
}

public sealed class MasterFieldValidationSource
{
    public MasterFieldValidationSource(
        MasterFieldValidationKind kind,
        IReadOnlyList<string>? choices = null,
        double? min = null,
        double? max = null,
        string? pattern = null,
        string? referencedTableName = null
    )
    {
        Kind = kind;
        Choices = choices;
        Min = min;
        Max = max;
        Pattern = pattern;
        ReferencedTableName = referencedTableName;
    }

    public MasterFieldValidationKind Kind { get; }

    public IReadOnlyList<string>? Choices { get; }

    public double? Min { get; }

    public double? Max { get; }

    public string? Pattern { get; }

    public string? ReferencedTableName { get; }
}

public sealed class MasterFieldValidation
{
    public MasterFieldValidation(
        IReadOnlyList<MasterFieldValidationSource> sources,
        string? hint = null
    )
    {
        if (sources == null)
        {
            throw new ArgumentNullException(nameof(sources));
        }

        if (sources.Count == 0)
        {
            throw new ArgumentException(
                "Sources must contain at least one validation source.",
                nameof(sources)
            );
        }

        Sources = sources;
        Hint = hint;
    }

    public IReadOnlyList<MasterFieldValidationSource> Sources { get; }

    public string? Hint { get; }
}
