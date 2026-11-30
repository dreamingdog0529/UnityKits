using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MasterSheet.SourceGenerator;

[Generator]
public sealed class MasterSheetGenerator : IIncrementalGenerator
{
    const string MemoryTableAttributeMetadataName = "MasterMemory.MemoryTableAttribute";
    const string PrimaryKeyAttributeName = "MasterMemory.PrimaryKeyAttribute";
    const string SecondaryKeyAttributeName = "MasterMemory.SecondaryKeyAttribute";
    const string NonUniqueAttributeName = "MasterMemory.NonUniqueAttribute";
    const string DescriptionAttributeName = "MasterSheet.Core.MasterDescriptionAttribute";
    const string RequiredAttributeName = "MasterSheet.Core.MasterRequiredAttribute";
    const string RangeAttributeName = "MasterSheet.Core.MasterRangeAttribute";
    const string ChoicesAttributeName = "MasterSheet.Core.MasterChoicesAttribute";
    const string PatternAttributeName = "MasterSheet.Core.MasterPatternAttribute";
    const string HintAttributeName = "MasterSheet.Core.MasterHintAttribute";
    const string ReferenceAttributeName = "MasterSheet.Core.MasterReferenceAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.SyntaxProvider.ForAttributeWithMetadataName(
            MemoryTableAttributeMetadataName,
            predicate: static (node, _) => node is TypeDeclarationSyntax,
            transform: static (ctx, _) => ctx
        );

        context.RegisterSourceOutput(targets, Emit);
    }

    static void Emit(SourceProductionContext context, GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol type)
        {
            return;
        }

        var tableName = GetMemoryTableName(ctx.Attributes) ?? type.Name;
        var properties = type.GetMembers()
            .OfType<IPropertySymbol>()
            .Where(p =>
                p.DeclaredAccessibility == Accessibility.Public
                && !p.IsStatic
                && p.GetMethod != null
                && p.Parameters.Length == 0
            )
            .ToImmutableArray();

        if (properties.Length == 0)
        {
            context.ReportDiagnostic(
                Diagnostic.Create(
                    Diagnostics.NoPublicProperties,
                    type.Locations.FirstOrDefault(),
                    type.Name
                )
            );
            return;
        }

        var hasUnsupported = false;
        foreach (var prop in properties)
        {
            if (!IsSupportedColumnType(prop.Type))
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Diagnostics.UnsupportedPropertyType,
                        prop.Locations.FirstOrDefault() ?? type.Locations.FirstOrDefault(),
                        prop.Name,
                        type.Name,
                        prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                    )
                );
                hasUnsupported = true;
            }
        }

        if (hasUnsupported)
        {
            return;
        }

        var hasInvalidReference = false;
        foreach (var prop in properties)
        {
            if (!TryGetMasterReference(prop, out _, out _, out var referenceError))
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Diagnostics.InvalidMasterReference,
                        prop.Locations.FirstOrDefault() ?? type.Locations.FirstOrDefault(),
                        prop.Name,
                        type.Name,
                        referenceError
                    )
                );
                hasInvalidReference = true;
            }
        }

        if (hasInvalidReference)
        {
            return;
        }

        var hasInvalidValidation = false;
        foreach (var prop in properties)
        {
            if (!TryBuildValidationExpression(prop, out _, out var validationError))
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Diagnostics.InvalidValidationComposition,
                        prop.Locations.FirstOrDefault() ?? type.Locations.FirstOrDefault(),
                        prop.Name,
                        type.Name,
                        validationError
                    )
                );
                hasInvalidValidation = true;
            }
        }

        if (hasInvalidValidation)
        {
            return;
        }

        var ns = type.ContainingNamespace.IsGlobalNamespace
            ? null
            : type.ContainingNamespace.ToDisplayString();

        var typeRef = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var helperName = type.Name + "Sheet";
        var columnNamesArray = string.Join(
            ",\n                    ",
            properties.Select(p => ToLiteral(p.Name))
        );

        var parseLocals = new StringBuilder();
        var parseInits = new StringBuilder();
        var columnInits = new StringBuilder();
        for (var i = 0; i < properties.Length; i++)
        {
            var prop = properties[i];
            var propType = prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            parseLocals.AppendLine($"                object? __v{i} = null;");
            parseLocals.AppendLine(
                $"                if (!global::MasterSheet.Core.MasterCellParser.TryParse(row[{i}], Schema.Columns[{i}], out __v{i}, out var __c{i}, out var __m{i}))"
            );
            parseLocals.AppendLine($"                {{");
            parseLocals.AppendLine(
                $"                    problems.Add(new global::MasterSheet.Core.ValidationProblem(TableName, row.SheetRowNumber, ColumnNames[{i}], __c{i}!, __m{i}!));"
            );
            parseLocals.AppendLine($"                }}");
            parseInits.Append($"                    {prop.Name} = ({propType})__v{i}!,");
            if (i < properties.Length - 1)
            {
                parseInits.AppendLine();
            }

            columnInits.AppendLine(BuildColumnInitializer(prop, i));
            if (i < properties.Length - 1)
            {
                columnInits.AppendLine(",");
            }
        }

        var body = $$"""
            public static partial class {{helperName}}
            {
                public const string TableName = {{ToLiteral(tableName)}};

                public static readonly string[] ColumnNames = new string[]
                {
                    {{columnNamesArray}}
                };

                public static global::MasterSheet.Core.MasterSchema Schema { get; } = CreateSchema(namespaceName: null);

                public static global::MasterSheet.Core.MasterSchema CreateSchema(string? namespaceName = null)
                {
                    var columns = new global::MasterSheet.Core.MasterColumn[]
                    {
            {{columnInits}}
                    };
                    return new global::MasterSheet.Core.MasterSchema(TableName, namespaceName, typeof({{typeRef}}), columns);
                }

                public static bool TryParseRow(global::MasterSheet.Core.SheetRow row, out {{typeRef}}? record, out global::MasterSheet.Core.ValidationReport report)
                {
                    var problems = new global::System.Collections.Generic.List<global::MasterSheet.Core.ValidationProblem>();
            {{parseLocals}}
                    if (problems.Count > 0)
                    {
                        record = default;
                        report = new global::MasterSheet.Core.ValidationReport(problems);
                        return false;
                    }

                    record = new {{typeRef}}
                    {
            {{parseInits}}
                    };
                    report = global::MasterSheet.Core.ValidationReport.Empty;
                    return true;
                }

                public static {{typeRef}} ParseRow(global::MasterSheet.Core.SheetRow row)
                {
                    if (!TryParseRow(row, out var record, out var report))
                    {
                        throw new global::MasterSheet.Core.MasterValidationException(report);
                    }

                    return record!;
                }

                public static global::System.Collections.Generic.IReadOnlyList<{{typeRef}}> ParseAll(global::MasterSheet.Core.SheetTable table, bool validateHeaders = true)
                    => global::MasterSheet.Core.MasterImport.ParseAll<{{typeRef}}>(Schema, table, TryParseRow, validateHeaders);

                public static global::MasterSheet.Core.MasterImportResult<{{typeRef}}> TryParseAll(global::MasterSheet.Core.SheetTable table, bool validateHeaders = true)
                    => global::MasterSheet.Core.MasterImport.TryParseAll<{{typeRef}}>(Schema, table, TryParseRow, validateHeaders);

                public static global::MasterSheet.Core.MasterTableBinding CreateBinding(
                    global::System.Action<global::MasterMemory.DatabaseBuilderBase, global::System.Collections.Generic.IReadOnlyList<{{typeRef}}>> append,
                    string? namespaceName = null)
                {
                    var schema = namespaceName == null ? Schema : CreateSchema(namespaceName);
                    return global::MasterSheet.Core.MasterTableBinding.Create(schema, append, TryParseRow);
                }
            }
            """;

        var source = Wrap(ns, body);
        context.AddSource(
            $"{BuildHintName(type)}.MasterSheet.g.cs",
            SourceText.From(source, Encoding.UTF8)
        );
    }

    static string BuildHintName(INamedTypeSymbol type)
    {
        var qualified = type.ToDisplayString(
            new SymbolDisplayFormat(
                typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces
            )
        );
        var sb = new StringBuilder(qualified.Length);
        foreach (var c in qualified)
        {
            sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return sb.ToString();
    }

    static string BuildColumnInitializer(IPropertySymbol prop, int order)
    {
        var propType = prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var valueType = MapValueType(prop.Type);
        var typeLabel = BuildTypeLabel(prop.Type);
        var isPrimary = HasAttribute(prop, PrimaryKeyAttributeName);
        var isSecondary = HasAttribute(prop, SecondaryKeyAttributeName);
        var description = GetDescription(prop, out var example);
        var hint = GetNamedString(prop, HintAttributeName, "Hint")
            ?? GetConstructorString(prop, HintAttributeName, 0);
        TryBuildValidationExpression(prop, out var validationExpr, out _);

        return $"""
                        new global::MasterSheet.Core.MasterColumn(
                            name: {ToLiteral(prop.Name)},
                            order: {order},
                            clrType: typeof({propType}),
                            valueType: global::MasterSheet.Core.MasterValueType.{valueType},
                            typeLabel: {ToLiteral(typeLabel)},
                            isPrimaryKey: {(isPrimary ? "true" : "false")},
                            isSecondaryKey: {(isSecondary ? "true" : "false")},
                            description: {ToLiteral(description)},
                            example: {ToLiteral(example)},
                            hint: {(hint == null ? "null" : ToLiteral(hint))},
                            validation: {validationExpr})
            """;
    }

    static bool TryBuildValidationExpression(
        IPropertySymbol prop,
        out string expression,
        out string? errorMessage
    )
    {
        var sources = new List<string>();
        var uiSourceCount = 0;
        var underlying = UnwrapNullable(prop.Type);
        var isPrimary = HasAttribute(prop, PrimaryKeyAttributeName);
        var isSecondary = HasAttribute(prop, SecondaryKeyAttributeName);

        if (underlying.TypeKind == TypeKind.Enum)
        {
            var names = underlying
                .GetMembers()
                .OfType<IFieldSymbol>()
                .Where(f => f.IsStatic && f.HasConstantValue)
                .Select(f => ToLiteral(f.Name));
            sources.Add(
                $"new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.OneOfList, choices: new string[] {{ {string.Join(", ", names)} }})"
            );
            uiSourceCount++;
        }
        else if (underlying.SpecialType == SpecialType.System_Boolean)
        {
            sources.Add(
                "new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.Boolean)"
            );
            uiSourceCount++;
        }
        else if (underlying.SpecialType == SpecialType.System_DateTime)
        {
            sources.Add(
                "new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.DateIsValid)"
            );
        }

        var range = GetAttribute(prop, RangeAttributeName);
        if (range != null && range.ConstructorArguments.Length >= 2)
        {
            var min = range.ConstructorArguments[0].Value;
            var max = range.ConstructorArguments[1].Value;
            sources.Add(
                $"new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.NumberBetween, min: {FormatDouble(min)}, max: {FormatDouble(max)})"
            );
        }

        var choices = GetAttribute(prop, ChoicesAttributeName);
        if (choices != null && choices.ConstructorArguments.Length > 0)
        {
            var arr = choices.ConstructorArguments[0];
            if (arr.Kind == TypedConstantKind.Array)
            {
                var items = arr.Values.Select(v => ToLiteral(v.Value?.ToString() ?? string.Empty));
                sources.Add(
                    $"new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.OneOfList, choices: new string[] {{ {string.Join(", ", items)} }})"
                );
                uiSourceCount++;
            }
        }

        var pattern = GetConstructorString(prop, PatternAttributeName, 0);
        if (pattern != null)
        {
            sources.Add(
                $"new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.CustomRegex, pattern: {ToLiteral(pattern)})"
            );
        }

        // Emit の方で hasInvalidReference のチェックを先に済ませているので、ここで失敗することはありません。
        TryGetMasterReference(prop, out var referencedType, out _, out _);
        if (referencedType != null)
        {
            var referencedTableName = ResolveMemoryTableName(referencedType);
            sources.Add(
                $"new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.Reference, referencedTableName: {ToLiteral(referencedTableName)})"
            );
            uiSourceCount++;
        }

        if (HasAttribute(prop, RequiredAttributeName))
        {
            sources.Add(
                "new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.NotBlank)"
            );
        }

        var isUnique = isPrimary || (isSecondary && !HasAttribute(prop, NonUniqueAttributeName));
        if (isUnique)
        {
            sources.Add(
                "new global::MasterSheet.Core.MasterFieldValidationSource(global::MasterSheet.Core.MasterFieldValidationKind.UniqueValue)"
            );
        }

        if (uiSourceCount > 0 && sources.Count > 1)
        {
            expression = "null";
            errorMessage =
                "Dropdown/checkbox validation (OneOfList/Boolean) cannot be combined with other validation sources.";
            return false;
        }

        var hint = GetNamedString(prop, HintAttributeName, "Hint")
            ?? GetConstructorString(prop, HintAttributeName, 0);
        if (hint != null && sources.Count == 0)
        {
            expression = "null";
            errorMessage = "MasterHint requires at least one validation source.";
            return false;
        }

        if (sources.Count == 0)
        {
            expression = "null";
            errorMessage = null;
            return true;
        }

        var hintArg = hint == null ? "null" : ToLiteral(hint);
        expression =
            $"new global::MasterSheet.Core.MasterFieldValidation(new global::MasterSheet.Core.MasterFieldValidationSource[] {{ {string.Join(", ", sources)} }}, {hintArg})";
        errorMessage = null;
        return true;
    }

    static string FormatDouble(object? value)
    {
        if (value is double d)
        {
            return d.ToString(System.Globalization.CultureInfo.InvariantCulture) + "d";
        }

        if (value is float f)
        {
            return ((double)f).ToString(System.Globalization.CultureInfo.InvariantCulture) + "d";
        }

        if (value is int i)
        {
            return i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "d";
        }

        return "0d";
    }

    static string GetDescription(IPropertySymbol prop, out string example)
    {
        example = string.Empty;
        var attr = GetAttribute(prop, DescriptionAttributeName);
        if (attr == null)
        {
            return string.Empty;
        }

        var description =
            attr.ConstructorArguments.Length > 0
                ? attr.ConstructorArguments[0].Value as string ?? string.Empty
                : string.Empty;
        foreach (var named in attr.NamedArguments)
        {
            if (named.Key == "Example" && named.Value.Value is string ex)
            {
                example = ex;
            }
        }

        return description;
    }

    static string? GetConstructorString(IPropertySymbol prop, string attributeName, int index)
    {
        var attr = GetAttribute(prop, attributeName);
        if (attr == null || attr.ConstructorArguments.Length <= index)
        {
            return null;
        }

        return attr.ConstructorArguments[index].Value as string;
    }

    static string? GetNamedString(IPropertySymbol prop, string attributeName, string name)
    {
        var attr = GetAttribute(prop, attributeName);
        if (attr == null)
        {
            return null;
        }

        foreach (var named in attr.NamedArguments)
        {
            if (named.Key == name && named.Value.Value is string s)
            {
                return s;
            }
        }

        return null;
    }

    static AttributeData? GetAttribute(ISymbol symbol, string metadataName) =>
        symbol
            .GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == metadataName);

    static bool HasAttribute(ISymbol symbol, string metadataName) =>
        GetAttribute(symbol, metadataName) != null;

    static bool TryGetMasterReference(
        IPropertySymbol prop,
        out INamedTypeSymbol? referencedType,
        out IPropertySymbol? referencedPrimaryKeyProperty,
        out string? errorMessage
    )
    {
        referencedType = null;
        referencedPrimaryKeyProperty = null;

        var referenceAttr = GetAttribute(prop, ReferenceAttributeName);
        if (referenceAttr == null)
        {
            errorMessage = null;
            return true;
        }

        if (
            referenceAttr.ConstructorArguments.Length == 0
            || referenceAttr.ConstructorArguments[0].Value is not INamedTypeSymbol targetType
        )
        {
            errorMessage = "MasterReference requires a valid referenced type.";
            return false;
        }

        if (GetAttribute(targetType, MemoryTableAttributeMetadataName) == null)
        {
            errorMessage =
                $"[MasterReference] target '{targetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' must be a [MemoryTable] record.";
            return false;
        }

        var primaryKeyProperties = targetType
            .GetMembers()
            .OfType<IPropertySymbol>()
            .Where(p => HasAttribute(p, PrimaryKeyAttributeName))
            .ToList();
        if (primaryKeyProperties.Count != 1)
        {
            errorMessage =
                $"[MasterReference] target '{targetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' must have exactly one [PrimaryKey] property (found {primaryKeyProperties.Count}).";
            return false;
        }

        var primaryKeyProperty = primaryKeyProperties[0];
        if (!SymbolEqualityComparer.Default.Equals(primaryKeyProperty.Type, prop.Type))
        {
            errorMessage =
                $"[MasterReference] target's primary key type '{primaryKeyProperty.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' does not match this property's type '{prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'.";
            return false;
        }

        referencedType = targetType;
        referencedPrimaryKeyProperty = primaryKeyProperty;
        errorMessage = null;
        return true;
    }

    static string ResolveMemoryTableName(INamedTypeSymbol type)
    {
        var attr = GetAttribute(type, MemoryTableAttributeMetadataName);
        if (
            attr != null
            && attr.ConstructorArguments.Length > 0
            && attr.ConstructorArguments[0].Value is string name
            && !string.IsNullOrWhiteSpace(name)
        )
        {
            return name;
        }

        return type.Name;
    }

    static string MapValueType(ITypeSymbol type)
    {
        var t = UnwrapNullable(type);
        if (t.TypeKind == TypeKind.Enum)
        {
            return "Enum";
        }

        return t.SpecialType switch
        {
            SpecialType.System_String => "String",
            SpecialType.System_Int32 => "Int32",
            SpecialType.System_Int64 => "Int64",
            SpecialType.System_Single => "Single",
            SpecialType.System_Double => "Double",
            SpecialType.System_Boolean => "Boolean",
            SpecialType.System_DateTime => "DateTime",
            _ => "Other",
        };
    }

    static string BuildTypeLabel(ITypeSymbol type)
    {
        var t = UnwrapNullable(type);
        if (t.TypeKind == TypeKind.Enum)
        {
            var names = t.GetMembers()
                .OfType<IFieldSymbol>()
                .Where(f => f.IsStatic && f.HasConstantValue)
                .Select(f => f.Name);
            return $"{t.Name} ({string.Join("/", names)})";
        }

        return t.SpecialType switch
        {
            SpecialType.System_Int32 => "int",
            SpecialType.System_Single => "float",
            SpecialType.System_String => "string",
            SpecialType.System_Boolean => "bool",
            SpecialType.System_Int64 => "long",
            SpecialType.System_Double => "double",
            SpecialType.System_DateTime => "DateTime",
            _ => t.Name,
        };
    }

    static ITypeSymbol UnwrapNullable(ITypeSymbol type)
    {
        if (
            type is INamedTypeSymbol named
            && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
        )
        {
            return named.TypeArguments[0];
        }

        return type;
    }

    static string? GetMemoryTableName(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attr in attributes)
        {
            if (attr.AttributeClass?.ToDisplayString() != MemoryTableAttributeMetadataName)
            {
                continue;
            }

            if (
                attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string name
            )
            {
                return name;
            }
        }

        return null;
    }

    static string Wrap(string? ns, string body)
    {
        if (ns == null)
        {
            return $$"""
                // <auto-generated />
                #nullable enable
                {{body}}
                """;
        }

        return $$"""
            // <auto-generated />
            #nullable enable
            namespace {{ns}}
            {
            {{Indent(body, 1)}}
            }
            """;
    }

    static string Indent(string text, int levels)
    {
        var pad = new string(' ', levels * 4);
        var lines = text.Replace("\r\n", "\n").Split('\n');
        return string.Join("\n", lines.Select(l => string.IsNullOrEmpty(l) ? l : pad + l));
    }

    static string ToLiteral(string value) =>
        Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Literal(value).ToString();

    static bool IsSupportedColumnType(ITypeSymbol type)
    {
        type = UnwrapNullable(type);

        if (type.TypeKind == TypeKind.Enum)
        {
            return true;
        }

        return type.SpecialType
            is SpecialType.System_String
                or SpecialType.System_Int32
                or SpecialType.System_Int64
                or SpecialType.System_Single
                or SpecialType.System_Double
                or SpecialType.System_Boolean
                or SpecialType.System_DateTime;
    }
}
