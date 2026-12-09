using System;
using System.Collections.Generic;

namespace UnityKits.MasterSerializer.Schema;

public sealed class MasterColumn
{
    public MasterColumn(
        string name,
        MasterValueType valueType,
        bool isPrimaryKey = false,
        bool isNullable = false,
        MasterFieldConstraints? constraints = null,
        IReadOnlyList<string>? enumValues = null,
        string? description = null,
        string? example = null,
        string? hint = null
    )
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Column name must not be empty.", nameof(name));
        }

        Name = name;
        ValueType = valueType;
        IsPrimaryKey = isPrimaryKey;
        IsNullable = isNullable;
        Constraints = constraints ?? MasterFieldConstraints.None;
        EnumValues = enumValues;
        Description = description;
        Example = example;
        Hint = hint;
    }

    public string Name { get; }

    public MasterValueType ValueType { get; }

    public bool IsPrimaryKey { get; }

    public bool IsNullable { get; }

    public MasterFieldConstraints Constraints { get; }

    public IReadOnlyList<string>? EnumValues { get; }

    public string? Description { get; }

    public string? Example { get; }

    public string? Hint { get; }
}
