using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.MasterSerializer.Schema;

public static class MasterSchemaManifest
{
    const int CurrentFormatVersion = 1;

    static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(IReadOnlyList<MasterSchema> schemas)
    {
        if (schemas == null)
        {
            throw new ArgumentNullException(nameof(schemas));
        }

        var tables = new List<TableDto>(schemas.Count);
        for (var i = 0; i < schemas.Count; i++)
        {
            var schema = schemas[i]
                ?? throw new ArgumentException("Schemas must not contain null entries.", nameof(schemas));
            var columns = new List<ColumnDto>(schema.Columns.Count);
            for (var c = 0; c < schema.Columns.Count; c++)
            {
                var col = schema.Columns[c];
                columns.Add(
                    new ColumnDto
                    {
                        Name = col.Name,
                        ValueType = col.ValueType,
                        IsPrimaryKey = col.IsPrimaryKey,
                        IsNullable = col.IsNullable,
                        Constraints = HasAnyConstraint(col.Constraints)
                            ? new ConstraintsDto
                            {
                                IsRequired = col.Constraints.IsRequired,
                                MinValue = col.Constraints.MinValue,
                                MaxValue = col.Constraints.MaxValue,
                                Choices =
                                    col.Constraints.Choices != null ? new List<string>(col.Constraints.Choices) : null,
                                Pattern = col.Constraints.Pattern,
                                ReferenceTable = col.Constraints.ReferenceTable,
                                ReferenceColumn = col.Constraints.ReferenceColumn,
                            }
                            : null,
                        EnumValues = col.EnumValues != null ? new List<string>(col.EnumValues) : null,
                        Description = col.Description,
                        Example = col.Example,
                        Hint = col.Hint,
                    }
                );
            }

            tables.Add(
                new TableDto
                {
                    TableName = schema.TableName,
                    PrimaryKeyColumn = schema.PrimaryKeyColumn,
                    Columns = columns,
                }
            );
        }

        var manifest = new ManifestDto { FormatVersion = CurrentFormatVersion, Tables = tables };
        return JsonSerializer.Serialize(manifest, _jsonOptions);
    }

    public static IReadOnlyList<MasterSchema> Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("Manifest JSON must not be empty.", nameof(json));
        }

        var manifest = JsonSerializer.Deserialize<ManifestDto>(json, _jsonOptions)
            ?? throw new InvalidOperationException("Manifest JSON could not be deserialized.");
        if (manifest.FormatVersion != CurrentFormatVersion)
        {
            throw new NotSupportedException(
                $"Unsupported manifest format version '{manifest.FormatVersion}'. Expected '{CurrentFormatVersion}'."
            );
        }

        if (manifest.Tables == null)
        {
            return Array.Empty<MasterSchema>();
        }

        var schemas = new List<MasterSchema>(manifest.Tables.Count);
        foreach (var table in manifest.Tables)
        {
            if (table == null)
            {
                throw new InvalidOperationException("Manifest contains a null table entry.");
            }

            if (table.Columns == null || table.Columns.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Manifest table '{table.TableName}' must contain at least one column."
                );
            }

            var columns = new List<MasterColumn>(table.Columns.Count);
            foreach (var col in table.Columns)
            {
                if (col == null)
                {
                    throw new InvalidOperationException(
                        $"Manifest table '{table.TableName}' contains a null column entry."
                    );
                }

                var constraints =
                    col.Constraints == null
                        ? MasterFieldConstraints.None
                        : new MasterFieldConstraints(
                            IsRequired: col.Constraints.IsRequired,
                            MinValue: col.Constraints.MinValue,
                            MaxValue: col.Constraints.MaxValue,
                            Choices: col.Constraints.Choices,
                            Pattern: col.Constraints.Pattern,
                            ReferenceTable: col.Constraints.ReferenceTable,
                            ReferenceColumn: col.Constraints.ReferenceColumn
                        );

                columns.Add(
                    new MasterColumn(
                        name: col.Name
                            ?? throw new InvalidOperationException(
                                $"Manifest table '{table.TableName}' has a column without a name."
                            ),
                        valueType: col.ValueType,
                        isPrimaryKey: col.IsPrimaryKey,
                        isNullable: col.IsNullable,
                        constraints: constraints,
                        enumValues: col.EnumValues,
                        description: col.Description,
                        example: col.Example,
                        hint: col.Hint
                    )
                );
            }

            schemas.Add(
                new MasterSchema(
                    tableName: table.TableName
                        ?? throw new InvalidOperationException("Manifest contains a table without a tableName."),
                    primaryKeyColumn: table.PrimaryKeyColumn
                        ?? throw new InvalidOperationException(
                            $"Manifest table '{table.TableName}' is missing primaryKeyColumn."
                        ),
                    columns: columns
                )
            );
        }

        return schemas;
    }

    static bool HasAnyConstraint(MasterFieldConstraints constraints) =>
        constraints.IsRequired
        || constraints.MinValue.HasValue
        || constraints.MaxValue.HasValue
        || constraints.Choices != null
        || constraints.Pattern != null
        || constraints.ReferenceTable != null
        || constraints.ReferenceColumn != null;

    sealed class ManifestDto
    {
        public int FormatVersion { get; set; }

        public List<TableDto>? Tables { get; set; }
    }

    sealed class TableDto
    {
        public string? TableName { get; set; }

        public string? PrimaryKeyColumn { get; set; }

        public List<ColumnDto>? Columns { get; set; }
    }

    sealed class ColumnDto
    {
        public string? Name { get; set; }

        public MasterValueType ValueType { get; set; }

        public bool IsPrimaryKey { get; set; }

        public bool IsNullable { get; set; }

        public ConstraintsDto? Constraints { get; set; }

        public List<string>? EnumValues { get; set; }

        public string? Description { get; set; }

        public string? Example { get; set; }

        public string? Hint { get; set; }
    }

    sealed class ConstraintsDto
    {
        public bool IsRequired { get; set; }

        public double? MinValue { get; set; }

        public double? MaxValue { get; set; }

        public List<string>? Choices { get; set; }

        public string? Pattern { get; set; }

        public string? ReferenceTable { get; set; }

        public string? ReferenceColumn { get; set; }
    }
}
