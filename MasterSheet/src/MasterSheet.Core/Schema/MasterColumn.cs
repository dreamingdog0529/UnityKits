using System;

namespace MasterSheet.Core;

public sealed class MasterColumn
{
    public MasterColumn(
        string name,
        int order,
        Type clrType,
        MasterValueType valueType,
        string typeLabel,
        bool isPrimaryKey,
        bool isSecondaryKey,
        string description,
        string example,
        string? hint,
        MasterFieldValidation? validation
    )
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Order = order;
        ClrType = clrType ?? throw new ArgumentNullException(nameof(clrType));
        ValueType = valueType;
        TypeLabel = typeLabel ?? throw new ArgumentNullException(nameof(typeLabel));
        IsPrimaryKey = isPrimaryKey;
        IsSecondaryKey = isSecondaryKey;
        Description = description ?? string.Empty;
        Example = example ?? string.Empty;
        Hint = hint;
        Validation = validation;
    }

    public string Name { get; }

    public int Order { get; }

    public Type ClrType { get; }

    public MasterValueType ValueType { get; }

    public string TypeLabel { get; }

    public bool IsPrimaryKey { get; }

    public bool IsSecondaryKey { get; }

    public string Description { get; }

    public string Example { get; }

    public string? Hint { get; }

    public MasterFieldValidation? Validation { get; }

    public string HeaderLabel => string.IsNullOrWhiteSpace(Description) ? Name : Description;

    public MasterFieldMetadata ToMetadata() =>
        new(
            name: Name,
            description: Description,
            example: Example,
            isPrimaryKey: IsPrimaryKey,
            isSecondaryKey: IsSecondaryKey,
            typeLabel: TypeLabel,
            validation: Validation
        );
}
