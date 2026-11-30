using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MasterMemory;

namespace MasterSheet.Core;

public static class MasterSchemaFactory
{
    public static MasterSchema FromRecordType(
        Type recordType,
        string? namespaceName = null,
        IReadOnlyList<string>? columnNames = null
    )
    {
        if (recordType == null)
        {
            throw new ArgumentNullException(nameof(recordType));
        }

        var resolvedColumns = columnNames ?? InferColumnNames(recordType);
        var metadata = MasterFieldMetadataExtractor.Extract(recordType, resolvedColumns);
        var columns = new List<MasterColumn>(metadata.Count);
        for (var i = 0; i < metadata.Count; i++)
        {
            var field = metadata[i];
            var property = recordType.GetProperty(
                field.Name,
                BindingFlags.Public | BindingFlags.Instance
            )
                ?? throw new ArgumentException(
                    $"Property '{field.Name}' was not found on type '{recordType.FullName}'.",
                    nameof(recordType)
                );

            columns.Add(
                new MasterColumn(
                    name: field.Name,
                    order: i,
                    clrType: property.PropertyType,
                    valueType: MapValueType(property.PropertyType),
                    typeLabel: field.TypeLabel,
                    isPrimaryKey: field.IsPrimaryKey,
                    isSecondaryKey: field.IsSecondaryKey,
                    description: field.Description,
                    example: field.Example,
                    hint: field.Validation?.Hint,
                    validation: field.Validation
                )
            );
        }

        var tableName = ResolveTableName(recordType);
        return new MasterSchema(tableName, namespaceName, recordType, columns);
    }

    public static MasterSchema FromRecordType<T>(
        string? namespaceName = null,
        IReadOnlyList<string>? columnNames = null
    ) => FromRecordType(typeof(T), namespaceName, columnNames);

    public static IReadOnlyList<string> InferColumnNames(Type recordType)
    {
        return recordType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .OrderBy(p => p.MetadataToken)
            .Select(p => p.Name)
            .ToList();
    }

    internal static string ResolveTableName(Type recordType)
    {
        var memoryTable = recordType.GetCustomAttribute<MemoryTableAttribute>();
        if (memoryTable != null && !string.IsNullOrWhiteSpace(memoryTable.TableName))
        {
            return memoryTable.TableName;
        }

        return recordType.Name;
    }

    internal static MasterValueType MapValueType(Type propertyType)
    {
        var effectiveType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (effectiveType.IsEnum)
        {
            return MasterValueType.Enum;
        }

        if (effectiveType == typeof(string))
        {
            return MasterValueType.String;
        }

        if (effectiveType == typeof(int))
        {
            return MasterValueType.Int32;
        }

        if (effectiveType == typeof(long))
        {
            return MasterValueType.Int64;
        }

        if (effectiveType == typeof(float))
        {
            return MasterValueType.Single;
        }

        if (effectiveType == typeof(double))
        {
            return MasterValueType.Double;
        }

        if (effectiveType == typeof(bool))
        {
            return MasterValueType.Boolean;
        }

        if (effectiveType == typeof(DateTime))
        {
            return MasterValueType.DateTime;
        }

        return MasterValueType.Other;
    }
}
