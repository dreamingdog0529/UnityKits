using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MasterMemory;

namespace MasterSheet.Core;

public static class MasterFieldMetadataExtractor
{
    public static IReadOnlyList<MasterFieldMetadata> Extract(
        Type recordType,
        IReadOnlyList<string> columnNames
    )
    {
        var result = new List<MasterFieldMetadata>(columnNames.Count);
        foreach (var columnName in columnNames)
        {
            var property = recordType.GetProperty(
                columnName,
                BindingFlags.Public | BindingFlags.Instance
            );
            if (property == null)
            {
                throw new ArgumentException(
                    $"Property '{columnName}' was not found on type '{recordType.FullName}'.",
                    nameof(columnNames)
                );
            }

            var descriptionAttribute = property.GetCustomAttribute<MasterDescriptionAttribute>();

            result.Add(
                new MasterFieldMetadata(
                    name: columnName,
                    description: descriptionAttribute?.Description ?? string.Empty,
                    example: descriptionAttribute?.Example ?? string.Empty,
                    isPrimaryKey: IsPrimaryKey(property),
                    isSecondaryKey: IsSecondaryKey(property),
                    typeLabel: BuildTypeLabel(property.PropertyType),
                    validation: BuildValidation(property)
                )
            );
        }

        return result;
    }

    public static IReadOnlyList<MasterFieldMetadata> Extract(MasterSchema schema)
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        return schema.ToFieldMetadata();
    }

    static MasterFieldValidation? BuildValidation(PropertyInfo property)
    {
        var propertyType = property.PropertyType;
        var effectiveType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        var sources = new List<MasterFieldValidationSource>();

        if (effectiveType.IsEnum)
        {
            sources.Add(
                new MasterFieldValidationSource(
                    MasterFieldValidationKind.OneOfList,
                    choices: Enum.GetNames(effectiveType)
                )
            );
        }
        else if (effectiveType == typeof(bool))
        {
            sources.Add(new MasterFieldValidationSource(MasterFieldValidationKind.Boolean));
        }
        else if (effectiveType == typeof(DateTime))
        {
            sources.Add(new MasterFieldValidationSource(MasterFieldValidationKind.DateIsValid));
        }

        var rangeAttribute = property.GetCustomAttribute<MasterRangeAttribute>();
        if (rangeAttribute != null)
        {
            sources.Add(
                new MasterFieldValidationSource(
                    MasterFieldValidationKind.NumberBetween,
                    min: rangeAttribute.Min,
                    max: rangeAttribute.Max
                )
            );
        }

        var choicesAttribute = property.GetCustomAttribute<MasterChoicesAttribute>();
        if (choicesAttribute != null)
        {
            sources.Add(
                new MasterFieldValidationSource(
                    MasterFieldValidationKind.OneOfList,
                    choices: choicesAttribute.Choices
                )
            );
        }

        var patternAttribute = property.GetCustomAttribute<MasterPatternAttribute>();
        if (patternAttribute != null)
        {
            sources.Add(
                new MasterFieldValidationSource(
                    MasterFieldValidationKind.CustomRegex,
                    pattern: patternAttribute.Pattern
                )
            );
        }

        var referenceAttribute = property.GetCustomAttribute<MasterReferenceAttribute>();
        if (referenceAttribute != null)
        {
            sources.Add(
                new MasterFieldValidationSource(
                    MasterFieldValidationKind.Reference,
                    referencedTableName: ResolveReferencedTableName(
                        property,
                        referenceAttribute.ReferencedType,
                        propertyType
                    )
                )
            );
        }

        if (property.GetCustomAttribute<MasterRequiredAttribute>() != null)
        {
            sources.Add(new MasterFieldValidationSource(MasterFieldValidationKind.NotBlank));
        }

        if (IsUniqueKey(property))
        {
            sources.Add(new MasterFieldValidationSource(MasterFieldValidationKind.UniqueValue));
        }

        if (!MasterFieldValidationRules.TryValidateComposition(sources, out var compositionError))
        {
            throw new ArgumentException(
                $"Property '{property.Name}' on type '{property.DeclaringType?.FullName}': {compositionError}",
                nameof(property)
            );
        }

        var hintAttribute = property.GetCustomAttribute<MasterHintAttribute>();
        if (
            !MasterFieldValidationRules.TryValidateHint(
                hintAttribute != null,
                sources.Count,
                out var hintError
            )
        )
        {
            throw new ArgumentException(
                $"Property '{property.Name}' on type '{property.DeclaringType?.FullName}': {hintError}",
                nameof(property)
            );
        }

        if (sources.Count == 0)
        {
            return null;
        }

        return new MasterFieldValidation(sources, hintAttribute?.Hint);
    }

    static string ResolveReferencedTableName(
        PropertyInfo property,
        Type referencedType,
        Type propertyType
    )
    {
        if (!Attribute.IsDefined(referencedType, typeof(MemoryTableAttribute)))
        {
            throw new ArgumentException(
                $"Property '{property.Name}' on type '{property.DeclaringType?.FullName}': [MasterReference] target '{referencedType.FullName}' must be a [MemoryTable] record.",
                nameof(property)
            );
        }

        var referencedPrimaryKeyProperties = referencedType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(IsPrimaryKey)
            .ToList();
        if (referencedPrimaryKeyProperties.Count != 1)
        {
            throw new ArgumentException(
                $"Property '{property.Name}' on type '{property.DeclaringType?.FullName}': [MasterReference] target '{referencedType.FullName}' must have exactly one [PrimaryKey] property (found {referencedPrimaryKeyProperties.Count}).",
                nameof(property)
            );
        }

        var referencedPrimaryKeyProperty = referencedPrimaryKeyProperties[0];
        if (referencedPrimaryKeyProperty.PropertyType != propertyType)
        {
            throw new ArgumentException(
                $"Property '{property.Name}' on type '{property.DeclaringType?.FullName}': [MasterReference] target's primary key type '{referencedPrimaryKeyProperty.PropertyType.FullName}' does not match this property's type '{propertyType.FullName}'.",
                nameof(property)
            );
        }

        return MasterSchemaFactory.ResolveTableName(referencedType);
    }

    static bool IsPrimaryKey(PropertyInfo property) =>
        Attribute.IsDefined(property, typeof(PrimaryKeyAttribute));

    static bool IsSecondaryKey(PropertyInfo property) =>
        Attribute.IsDefined(property, typeof(SecondaryKeyAttribute));

    static bool IsUniqueKey(PropertyInfo property) =>
        IsPrimaryKey(property)
        || (IsSecondaryKey(property) && !Attribute.IsDefined(property, typeof(NonUniqueAttribute)));

    static string BuildTypeLabel(Type propertyType)
    {
        var effectiveType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (effectiveType.IsEnum)
        {
            return $"{effectiveType.Name} ({string.Join("/", Enum.GetNames(effectiveType))})";
        }

        if (effectiveType == typeof(int))
        {
            return "int";
        }

        if (effectiveType == typeof(float))
        {
            return "float";
        }

        if (effectiveType == typeof(string))
        {
            return "string";
        }

        if (effectiveType == typeof(bool))
        {
            return "bool";
        }

        return effectiveType.Name;
    }
}
