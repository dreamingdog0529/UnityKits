using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace UnityKits.MasterSerializer.SourceGenerator;

[Generator]
public sealed class MasterSerializerGenerator : IIncrementalGenerator
{
    const string MemoryTableAttributeMetadataName = "MasterMemory.MemoryTableAttribute";
    const string MessagePackObjectAttributeMetadataName = "MessagePack.MessagePackObjectAttribute";
    const string IgnoreMemberAttributeName = "MessagePack.IgnoreMemberAttribute";
    const string PrimaryKeyAttributeName = "MasterMemory.PrimaryKeyAttribute";
    const string DescriptionAttributeName = "UnityKits.MasterSerializer.MasterDescriptionAttribute";
    const string RequiredAttributeName = "UnityKits.MasterSerializer.MasterRequiredAttribute";
    const string RangeAttributeName = "UnityKits.MasterSerializer.MasterRangeAttribute";
    const string ChoicesAttributeName = "UnityKits.MasterSerializer.MasterChoicesAttribute";
    const string PatternAttributeName = "UnityKits.MasterSerializer.MasterPatternAttribute";
    const string ReferenceAttributeName = "UnityKits.MasterSerializer.MasterReferenceAttribute";
    const int RegexTimeoutMilliseconds = 250;

    static readonly SymbolDisplayFormat _fullyQualifiedWithNullabilityFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions
                | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var configuredTablesNamespace = context.CompilationProvider.Select(
            static (compilation, _) => ResolveConfiguredTablesNamespace(compilation)
        );

        var targets = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                MemoryTableAttributeMetadataName,
                predicate: static (node, _) => node is TypeDeclarationSyntax,
                transform: static (ctx, _) => ExtractTableModel(ctx)
            )
            .Where(static result => result is not null);

        context.RegisterSourceOutput(targets.Combine(configuredTablesNamespace), static (spc, pair) =>
            Emit(spc, pair.Left!, pair.Right)
        );
    }

    static TableGenerationResult? ExtractTableModel(GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol type)
        {
            return null;
        }

        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        var typeLocation = LocationInfo.From(type.Locations.FirstOrDefault());

        if (IsGenericOrInGenericType(type))
        {
            diagnostics.Add(DiagnosticInfo.Create(Diagnostics.GenericTypeNotSupported, typeLocation, type.Name));
            return new TableGenerationResult(null, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
        }

        if (!IsDeclaredPartial(type))
        {
            diagnostics.Add(DiagnosticInfo.Create(Diagnostics.TypeMustBePartial, typeLocation, type.Name));
            return new TableGenerationResult(null, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
        }

        var properties = GetSerializableProperties(type);

        var primaryKeys = properties.Where(p => HasAttribute(p, PrimaryKeyAttributeName)).ToImmutableArray();
        if (primaryKeys.Length != 1)
        {
            diagnostics.Add(
                DiagnosticInfo.Create(
                    Diagnostics.InvalidPrimaryKey,
                    typeLocation,
                    type.Name,
                    primaryKeys.Length.ToString(CultureInfo.InvariantCulture)
                )
            );
            return new TableGenerationResult(null, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
        }

        var primaryKeyName = primaryKeys[0].Name;
        var hasErrors = false;
        var columnInfos = new List<ExtractedColumn>(properties.Length);

        for (var i = 0; i < properties.Length; i++)
        {
            var prop = properties[i];
            var location = LocationInfo.From(prop.Locations.FirstOrDefault() ?? type.Locations.FirstOrDefault());

            if (!TryMapColumnType(prop.Type, out var valueType, out var underlyingType, out var isNullable))
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.UnsupportedColumnType,
                        location,
                        prop.Name,
                        type.Name,
                        prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                    )
                );
                hasErrors = true;
                continue;
            }

            if (
                !TryExtractConstraints(
                    diagnostics,
                    prop,
                    type,
                    location,
                    valueType,
                    underlyingType,
                    out var constraints
                )
            )
            {
                hasErrors = true;
                continue;
            }

            EquatableArray<string>? enumValues = null;
            if (valueType == "Enum")
            {
                var members = underlyingType
                    .GetMembers()
                    .OfType<IFieldSymbol>()
                    .Where(f => f.IsStatic && f.HasConstantValue)
                    .Select(f => f.Name)
                    .ToImmutableArray();
                enumValues = new EquatableArray<string>(members);
            }

            GetDescription(prop, out var description, out var example, out var hint);
            var model = new ColumnModel(
                Name: prop.Name,
                Index: i,
                ValueType: valueType,
                PropertyTypeRef: prop.Type.ToDisplayString(_fullyQualifiedWithNullabilityFormat),
                UnderlyingTypeRef: underlyingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                IsNullable: isNullable,
                IsPrimaryKey: prop.Name == primaryKeyName,
                Constraints: constraints,
                EnumValues: enumValues,
                Description: description,
                Example: example,
                Hint: hint
            );
            columnInfos.Add(new ExtractedColumn(prop, model));
        }

        if (hasErrors)
        {
            return new TableGenerationResult(null, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
        }

        var tableName = GetMemoryTableName(ctx.Attributes) ?? type.Name;
        var ns = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString();
        var typeRef = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var hintName = BuildHintName(type);
        var helperAccessibility = type.DeclaredAccessibility == Accessibility.Internal ? "internal" : "public";
        var creationExpr = BuildObjectCreationExpression(type, columnInfos);
        var emitMessagePackObject =
            type.ContainingType == null && !HasAttribute(type, MessagePackObjectAttributeMetadataName);
        var messagePackObjectSource = emitMessagePackObject ? BuildMessagePackObjectSource(type, ns) : null;

        var columnsBuilder = ImmutableArray.CreateBuilder<ColumnModel>(columnInfos.Count);
        for (var i = 0; i < columnInfos.Count; i++)
        {
            columnsBuilder.Add(columnInfos[i].Model);
        }

        var tableModel = new TableModel(
            TableName: tableName,
            TypeName: type.Name,
            ContainingNamespace: ns,
            TypeRef: typeRef,
            HintName: hintName,
            AccessibilityKeyword: helperAccessibility,
            PrimaryKeyName: primaryKeyName,
            CreationExpression: creationExpr,
            EmitMessagePackObject: emitMessagePackObject,
            MessagePackObjectSource: messagePackObjectSource,
            Columns: new EquatableArray<ColumnModel>(columnsBuilder.ToImmutable())
        );

        return new TableGenerationResult(tableModel, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
    }

    static void Emit(SourceProductionContext context, TableGenerationResult result, string? configuredTablesNamespace)
    {
        for (var i = 0; i < result.Diagnostics.Length; i++)
        {
            context.ReportDiagnostic(result.Diagnostics[i].ToDiagnostic());
        }

        var model = result.Model;
        if (model == null)
        {
            return;
        }

        var tableNamespace = configuredTablesNamespace
            ?? (string.IsNullOrEmpty(model.ContainingNamespace) ? "Tables" : model.ContainingNamespace + ".Tables");
        var helperName = model.TypeName + "Table";

        var regexFields = new StringBuilder();
        var columnInits = new StringBuilder();
        var parseBody = new StringBuilder();

        for (var i = 0; i < model.Columns.Length; i++)
        {
            var col = model.Columns[i];
            if (col.Constraints.Pattern != null)
            {
                regexFields.AppendLine(
                    $"    private static readonly global::System.Text.RegularExpressions.Regex _pattern{i} = new({ToLiteral(col.Constraints.Pattern)}, global::System.Text.RegularExpressions.RegexOptions.Compiled, global::System.TimeSpan.FromMilliseconds({RegexTimeoutMilliseconds}));"
                );
            }

            columnInits.Append(BuildColumnInitializer(col));
            if (i < model.Columns.Length - 1)
            {
                columnInits.AppendLine(",");
            }
            else
            {
                columnInits.AppendLine();
            }

            AppendColumnParser(parseBody, col);
        }

        var regexSection = regexFields.Length > 0 ? "\n" + regexFields.ToString() : string.Empty;

        // Emit as a non-static sealed partial class in MasterMemory's Tables namespace so it merges with
        // MasterMemory.SourceGenerator's generated {Record}Table without shadowing or CS0104 ambiguity.
        var body = $$"""
            {{model.AccessibilityKeyword}} sealed partial class {{helperName}}
            {
                public const string TableName = {{ToLiteral(model.TableName)}};
            {{regexSection}}
                public static global::UnityKits.MasterSerializer.Schema.MasterSchema Schema { get; } = new(
                    TableName,
                    {{ToLiteral(model.PrimaryKeyName)}},
                    new global::UnityKits.MasterSerializer.Schema.MasterColumn[]
                    {
            {{columnInits}}        });

                public static global::UnityKits.MasterSerializer.MasterTableDefinition<{{model.TypeRef}}> Definition { get; } = new(Schema, TryParseRow);

                public static bool TryParseRow(
                    in global::UnityKits.MasterSerializer.TableRow row,
                    out {{model.TypeRef}} value,
                    global::System.Collections.Generic.ICollection<global::UnityKits.MasterSerializer.ValidationProblem> problems)
                {
                    if (problems is null)
                    {
                        throw new global::System.ArgumentNullException(nameof(problems));
                    }

                    var initialProblemCount = problems.Count;
            {{parseBody}}        if (problems.Count > initialProblemCount)
                    {
                        value = default!;
                        return false;
                    }

                    value = {{model.CreationExpression}};
                    return true;
                }
            }
            """;

        var source = Wrap(tableNamespace, body);
        context.AddSource($"{model.HintName}.MasterSerializer.g.cs", SourceText.From(source, Encoding.UTF8));

        if (model.EmitMessagePackObject && model.MessagePackObjectSource != null)
        {
            context.AddSource(
                $"{model.HintName}.MasterSerializer.MessagePack.g.cs",
                SourceText.From(model.MessagePackObjectSource, Encoding.UTF8)
            );
        }
    }

    static string? ResolveConfiguredTablesNamespace(Compilation compilation)
    {
        foreach (var attr in compilation.Assembly.GetAttributes())
        {
            var className = attr.AttributeClass?.Name;
            if (className is not ("MasterMemoryGeneratorOptionsAttribute" or "MasterMemoryGeneratorOptions"))
            {
                continue;
            }

            foreach (var named in attr.NamedArguments)
            {
                if (
                    named.Key == "Namespace"
                    && named.Value.Value is string configuredNs
                    && !string.IsNullOrWhiteSpace(configuredNs)
                )
                {
                    return configuredNs + ".Tables";
                }
            }

            // MasterMemoryGeneratorOptionsAttribute is emitted by MasterMemory.SourceGenerator in parallel,
            // so its symbol may be unresolved in this generator pass; read the string literal from syntax directly.
            if (
                attr.ApplicationSyntaxReference?.GetSyntax() is AttributeSyntax attrSyntax
                && attrSyntax.ArgumentList != null
            )
            {
                foreach (var arg in attrSyntax.ArgumentList.Arguments)
                {
                    if (
                        arg.NameEquals?.Name.Identifier.ValueText == "Namespace"
                        && arg.Expression is LiteralExpressionSyntax literal
                        && literal.Token.Value is string syntaxNs
                        && !string.IsNullOrWhiteSpace(syntaxNs)
                    )
                    {
                        return syntaxNs + ".Tables";
                    }
                }
            }
        }

        return null;
    }

    static bool IsGenericOrInGenericType(INamedTypeSymbol type)
    {
        for (var current = type; current != null; current = current.ContainingType)
        {
            if (current.IsGenericType || current.TypeParameters.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    static ImmutableArray<IPropertySymbol> GetSerializableProperties(INamedTypeSymbol type)
    {
        var candidateCtors = type
            .InstanceConstructors.Where(c =>
                !c.IsStatic
                && c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
                && c.Parameters.Length > 0
                && !(c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, type))
            )
            .ToList();

        return type.GetMembers()
            .OfType<IPropertySymbol>()
            .Where(p =>
                p.DeclaredAccessibility == Accessibility.Public
                && !p.IsStatic
                && p.GetMethod != null
                && p.Parameters.Length == 0
                && !HasAttribute(p, IgnoreMemberAttributeName)
                && IsWritableOrCtorInitialized(p, candidateCtors)
            )
            .ToImmutableArray();
    }

    static bool IsWritableOrCtorInitialized(IPropertySymbol property, List<IMethodSymbol> candidateCtors)
    {
        if (
            property.SetMethod != null
            && property.SetMethod.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
        )
        {
            return true;
        }

        foreach (var ctor in candidateCtors)
        {
            foreach (var param in ctor.Parameters)
            {
                if (
                    string.Equals(property.Name, param.Name, StringComparison.OrdinalIgnoreCase)
                    && SymbolEqualityComparer.Default.Equals(property.Type, param.Type)
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    static bool IsDeclaredPartial(INamedTypeSymbol type)
    {
        foreach (var syntaxRef in type.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax() is TypeDeclarationSyntax decl && decl.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }

    static bool TryMapColumnType(
        ITypeSymbol type,
        out string valueType,
        out ITypeSymbol underlyingType,
        out bool isNullable
    )
    {
        if (type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            underlyingType = named.TypeArguments[0];
            isNullable = true;
        }
        else if (type.IsReferenceType)
        {
            underlyingType = type;
            isNullable = type.NullableAnnotation == NullableAnnotation.Annotated;
        }
        else
        {
            underlyingType = type;
            isNullable = false;
        }

        if (underlyingType.TypeKind == TypeKind.Enum)
        {
            valueType = "Enum";
            return true;
        }

        if (underlyingType is IArrayTypeSymbol arrayType && arrayType.Rank == 1)
        {
            if (arrayType.ElementType.SpecialType == SpecialType.System_String)
            {
                valueType = "StringArray";
                return true;
            }

            if (arrayType.ElementType.SpecialType == SpecialType.System_Int32)
            {
                valueType = "Int32Array";
                return true;
            }

            valueType = string.Empty;
            return false;
        }

        switch (underlyingType.SpecialType)
        {
            case SpecialType.System_String:
                valueType = "String";
                return true;
            case SpecialType.System_Int32:
                valueType = "Int32";
                return true;
            case SpecialType.System_Int64:
                valueType = "Int64";
                return true;
            case SpecialType.System_Single:
                valueType = "Single";
                return true;
            case SpecialType.System_Double:
                valueType = "Double";
                return true;
            case SpecialType.System_Decimal:
                valueType = "Decimal";
                return true;
            case SpecialType.System_Boolean:
                valueType = "Boolean";
                return true;
            case SpecialType.System_DateTime:
                valueType = "DateTime";
                return true;
            default:
                valueType = string.Empty;
                return false;
        }
    }

    static bool TryExtractConstraints(
        ImmutableArray<DiagnosticInfo>.Builder diagnostics,
        IPropertySymbol prop,
        INamedTypeSymbol ownerType,
        LocationInfo? location,
        string valueType,
        ITypeSymbol underlyingType,
        out ConstraintsModel result
    )
    {
        var ok = true;
        var isRequired = HasAttribute(prop, RequiredAttributeName);
        double? minValue = null;
        double? maxValue = null;
        EquatableArray<string>? choices = null;
        string? pattern = null;
        string? referenceTable = null;
        string? referenceColumn = null;

        var rangeAttr = GetAttribute(prop, RangeAttributeName);
        if (rangeAttr != null)
        {
            if (!IsNumericValueType(valueType))
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeTargetType,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterRange] can only be applied to numeric properties."
                    )
                );
                ok = false;
            }
            else if (
                rangeAttr.ConstructorArguments.Length >= 2
                && TryGetDouble(rangeAttr.ConstructorArguments[0].Value, out var min)
                && TryGetDouble(rangeAttr.ConstructorArguments[1].Value, out var max)
            )
            {
                if (
                    double.IsNaN(min)
                    || double.IsNaN(max)
                    || double.IsInfinity(min)
                    || double.IsInfinity(max)
                    || min > max
                )
                {
                    diagnostics.Add(
                        DiagnosticInfo.Create(
                            Diagnostics.InvalidAttributeArgument,
                            location,
                            prop.Name,
                            ownerType.Name,
                            $"[MasterRange] requires finite bounds with Min <= Max (got Min={min.ToString(CultureInfo.InvariantCulture)}, Max={max.ToString(CultureInfo.InvariantCulture)})."
                        )
                    );
                    ok = false;
                }
                else
                {
                    minValue = min;
                    maxValue = max;
                }
            }
            else
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeArgument,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterRange] arguments are invalid."
                    )
                );
                ok = false;
            }
        }

        var choicesAttr = GetAttribute(prop, ChoicesAttributeName);
        if (choicesAttr != null)
        {
            if (valueType != "String")
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeTargetType,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterChoices] can only be applied to string properties."
                    )
                );
                ok = false;
            }
            else if (
                choicesAttr.ConstructorArguments.Length > 0
                && choicesAttr.ConstructorArguments[0].Kind == TypedConstantKind.Array
            )
            {
                var values = choicesAttr.ConstructorArguments[0].Values;
                if (values.Length == 0 || values.Any(v => v.Value is not string s || string.IsNullOrWhiteSpace(s)))
                {
                    diagnostics.Add(
                        DiagnosticInfo.Create(
                            Diagnostics.InvalidAttributeArgument,
                            location,
                            prop.Name,
                            ownerType.Name,
                            "[MasterChoices] must specify at least one non-empty choice."
                        )
                    );
                    ok = false;
                }
                else
                {
                    choices = new EquatableArray<string>(values.Select(v => (string)v.Value!).ToImmutableArray());
                }
            }
            else
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeArgument,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterChoices] arguments are invalid."
                    )
                );
                ok = false;
            }
        }

        var patternAttr = GetAttribute(prop, PatternAttributeName);
        if (patternAttr != null)
        {
            if (valueType != "String")
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeTargetType,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterPattern] can only be applied to string properties."
                    )
                );
                ok = false;
            }
            else if (
                patternAttr.ConstructorArguments.Length > 0
                && patternAttr.ConstructorArguments[0].Value is string rawPattern
                && !string.IsNullOrEmpty(rawPattern)
            )
            {
                try
                {
                    _ = new Regex(rawPattern);
                    pattern = rawPattern;
                }
                catch (ArgumentException ex)
                {
                    diagnostics.Add(
                        DiagnosticInfo.Create(
                            Diagnostics.InvalidAttributeArgument,
                            location,
                            prop.Name,
                            ownerType.Name,
                            $"[MasterPattern] regular expression is invalid: {ex.Message}"
                        )
                    );
                    ok = false;
                }
            }
            else
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeArgument,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterPattern] requires a non-empty regular expression."
                    )
                );
                ok = false;
            }
        }

        var referenceAttr = GetAttribute(prop, ReferenceAttributeName);
        if (referenceAttr != null)
        {
            if (valueType is "StringArray" or "Int32Array")
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.InvalidAttributeTargetType,
                        location,
                        prop.Name,
                        ownerType.Name,
                        "[MasterReference] cannot be applied to array properties."
                    )
                );
                ok = false;
            }
            else if (
                !TryValidateMasterReference(
                    referenceAttr,
                    underlyingType,
                    out referenceTable,
                    out referenceColumn,
                    out var refError
                )
            )
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(Diagnostics.InvalidReference, location, prop.Name, ownerType.Name, refError!)
                );
                ok = false;
            }
        }

        result = new ConstraintsModel(
            isRequired,
            minValue,
            maxValue,
            choices,
            pattern,
            referenceTable,
            referenceColumn
        );
        return ok;
    }

    static bool TryValidateMasterReference(
        AttributeData referenceAttr,
        ITypeSymbol sourceUnderlyingType,
        out string? targetTableName,
        out string? targetColumnName,
        out string? errorMessage
    )
    {
        targetTableName = null;
        targetColumnName = null;

        if (
            referenceAttr.ConstructorArguments.Length == 0
            || referenceAttr.ConstructorArguments[0].Value is not INamedTypeSymbol targetType
        )
        {
            errorMessage = "[MasterReference] requires a valid target table type.";
            return false;
        }

        if (GetAttribute(targetType, MemoryTableAttributeMetadataName) == null)
        {
            errorMessage =
                $"[MasterReference] target '{targetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' must be marked with [MemoryTable].";
            return false;
        }

        var specifiedColumn =
            referenceAttr.ConstructorArguments.Length >= 2
                ? referenceAttr.ConstructorArguments[1].Value as string
                : null;
        var targetProps = GetSerializableProperties(targetType);

        IPropertySymbol targetProp;
        if (!string.IsNullOrEmpty(specifiedColumn))
        {
            var found = targetProps.FirstOrDefault(p =>
                string.Equals(p.Name, specifiedColumn, StringComparison.Ordinal)
            );
            if (found == null)
            {
                errorMessage =
                    $"[MasterReference] target column '{specifiedColumn}' was not found on '{targetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'.";
                return false;
            }

            targetProp = found;
            targetColumnName = specifiedColumn;
        }
        else
        {
            var pks = targetProps.Where(p => HasAttribute(p, PrimaryKeyAttributeName)).ToList();
            if (pks.Count != 1)
            {
                errorMessage =
                    $"[MasterReference] target '{targetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' must declare exactly one [PrimaryKey] property (found {pks.Count}).";
                return false;
            }

            targetProp = pks[0];
        }

        var targetUnderlying = UnwrapNullable(targetProp.Type);
        if (!SymbolEqualityComparer.Default.Equals(targetUnderlying, sourceUnderlyingType))
        {
            errorMessage =
                $"[MasterReference] target column '{targetProp.Name}' type '{targetUnderlying.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' does not match property type '{sourceUnderlyingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'.";
            return false;
        }

        targetTableName = ResolveMemoryTableName(targetType);
        errorMessage = null;
        return true;
    }

    static string BuildColumnInitializer(ColumnModel col)
    {
        var constraintsExpr = BuildConstraintsExpression(col.Constraints);
        var enumValuesExpr = !col.EnumValues.HasValue
            ? "null"
            : $"new string[] {{ {string.Join(", ", col.EnumValues.Value.Select(ToLiteral))} }}";
        var descriptionExpr = col.Description == null ? "null" : ToLiteral(col.Description);
        var exampleExpr = col.Example == null ? "null" : ToLiteral(col.Example);
        var hintExpr = col.Hint == null ? "null" : ToLiteral(col.Hint);

        return $$"""
                        new global::UnityKits.MasterSerializer.Schema.MasterColumn(
                            name: {{ToLiteral(col.Name)}},
                            valueType: global::UnityKits.MasterSerializer.Schema.MasterValueType.{{col.ValueType}},
                            isPrimaryKey: {{(col.IsPrimaryKey ? "true" : "false")}},
                            isNullable: {{(col.IsNullable ? "true" : "false")}},
                            constraints: {{constraintsExpr}},
                            enumValues: {{enumValuesExpr}},
                            description: {{descriptionExpr}},
                            example: {{exampleExpr}},
                            hint: {{hintExpr}})
            """;
    }

    static string BuildConstraintsExpression(ConstraintsModel c)
    {
        if (!c.HasAny)
        {
            return "global::UnityKits.MasterSerializer.Schema.MasterFieldConstraints.None";
        }

        var args = new List<string>();
        if (c.IsRequired)
        {
            args.Add("IsRequired: true");
        }

        if (c.MinValue.HasValue)
        {
            args.Add($"MinValue: {FormatDouble(c.MinValue.Value)}");
        }

        if (c.MaxValue.HasValue)
        {
            args.Add($"MaxValue: {FormatDouble(c.MaxValue.Value)}");
        }

        if (c.Choices.HasValue)
        {
            args.Add($"Choices: new string[] {{ {string.Join(", ", c.Choices.Value.Select(ToLiteral))} }}");
        }

        if (c.Pattern != null)
        {
            args.Add($"Pattern: {ToLiteral(c.Pattern)}");
        }

        if (c.ReferenceTable != null)
        {
            args.Add($"ReferenceTable: {ToLiteral(c.ReferenceTable)}");
        }

        if (c.ReferenceColumn != null)
        {
            args.Add($"ReferenceColumn: {ToLiteral(c.ReferenceColumn)}");
        }

        return $"new global::UnityKits.MasterSerializer.Schema.MasterFieldConstraints({string.Join(", ", args)})";
    }

    static void AppendColumnParser(StringBuilder sb, ColumnModel col)
    {
        var i = col.Index;
        var propTypeRef = col.PropertyTypeRef;
        var underlyingRef = col.UnderlyingTypeRef;
        var colNameLit = ToLiteral(col.Name);
        var defaultInit = GetDefaultInitializer(col);

        sb.AppendLine($"        {propTypeRef} __v{i} = {defaultInit};");
        sb.AppendLine($"        {{");
        sb.AppendLine($"            var __raw = row[{i}].RawText.Trim();");
        sb.AppendLine($"            if (__raw.Length == 0)");
        sb.AppendLine($"            {{");
        if (col.Constraints.IsRequired)
        {
            sb.AppendLine(
                $"                problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"Required\", {ToLiteral($"Column '{col.Name}' is required.")}));"
            );
        }
        else if (col.IsNullable)
        {
            sb.AppendLine($"                __v{i} = null;");
        }
        else if (col.ValueType == "String")
        {
            sb.AppendLine($"                __v{i} = string.Empty;");
        }
        else if (col.ValueType == "StringArray")
        {
            sb.AppendLine($"                __v{i} = global::System.Array.Empty<string>();");
        }
        else if (col.ValueType == "Int32Array")
        {
            sb.AppendLine($"                __v{i} = global::System.Array.Empty<int>();");
        }
        else
        {
            sb.AppendLine(
                $"                problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", {ToLiteral($"Column '{col.Name}' expects {col.ValueType} but cell is blank.")}));"
            );
        }

        sb.AppendLine($"            }}");
        sb.AppendLine($"            else");
        sb.AppendLine($"            {{");

        switch (col.ValueType)
        {
            case "String":
                sb.AppendLine($"                __v{i} = __raw;");
                AppendStringConstraintChecks(sb, col, "__raw");
                break;

            case "Int32":
                sb.AppendLine(
                    $"                if (!int.TryParse(__raw, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var __parsed))"
                );
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Int32.\"));"
                );
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                AppendRangeCheck(sb, col, "__parsed", "(double)__parsed");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                break;

            case "Int64":
                sb.AppendLine(
                    $"                if (!long.TryParse(__raw, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var __parsed))"
                );
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Int64.\"));"
                );
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                AppendRangeCheck(sb, col, "__parsed", "(double)__parsed");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                break;

            case "Single":
                sb.AppendLine(
                    $"                if (!float.TryParse(__raw, global::System.Globalization.NumberStyles.Float | global::System.Globalization.NumberStyles.AllowThousands, global::System.Globalization.CultureInfo.InvariantCulture, out var __parsed) || float.IsNaN(__parsed) || float.IsInfinity(__parsed))"
                );
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Single.\"));"
                );
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                AppendRangeCheck(sb, col, "__parsed", "(double)__parsed");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                break;

            case "Double":
                sb.AppendLine(
                    $"                if (!double.TryParse(__raw, global::System.Globalization.NumberStyles.Float | global::System.Globalization.NumberStyles.AllowThousands, global::System.Globalization.CultureInfo.InvariantCulture, out var __parsed) || double.IsNaN(__parsed) || double.IsInfinity(__parsed))"
                );
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Double.\"));"
                );
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                AppendRangeCheck(sb, col, "__parsed", "__parsed");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                break;

            case "Decimal":
                sb.AppendLine(
                    $"                if (!decimal.TryParse(__raw, global::System.Globalization.NumberStyles.Number, global::System.Globalization.CultureInfo.InvariantCulture, out var __parsed))"
                );
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Decimal.\"));"
                );
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                AppendRangeCheck(sb, col, "__parsed", "(double)__parsed");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                break;

            case "Boolean":
                sb.AppendLine($"                if (bool.TryParse(__raw, out var __parsed))");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else if (__raw == \"1\")");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    __v{i} = true;");
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else if (__raw == \"0\")");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    __v{i} = false;");
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Boolean.\"));"
                );
                sb.AppendLine($"                }}");
                break;

            case "DateTime":
                sb.AppendLine(
                    $"                if (!global::System.DateTime.TryParse(__raw, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.AssumeUniversal | global::System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var __parsed))"
                );
                sb.AppendLine($"                {{");
                sb.AppendLine(
                    $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as DateTime.\"));"
                );
                sb.AppendLine($"                }}");
                sb.AppendLine($"                else");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    __v{i} = __parsed;");
                sb.AppendLine($"                }}");
                break;

            case "Enum":
                if (col.EnumValues is { Length: > 0 } enumValues)
                {
                    for (var e = 0; e < enumValues.Length; e++)
                    {
                        var memberName = enumValues[e];
                        var prefix = e == 0 ? "if" : "else if";
                        var memberAccess = EscapeIdentifier(memberName);
                        sb.AppendLine(
                            $"                {prefix} (string.Equals(__raw, {ToLiteral(memberName)}, global::System.StringComparison.OrdinalIgnoreCase))"
                        );
                        sb.AppendLine($"                {{");
                        sb.AppendLine($"                    __v{i} = {underlyingRef}.{memberAccess};");
                        sb.AppendLine($"                }}");
                    }

                    sb.AppendLine($"                else");
                    sb.AppendLine($"                {{");
                    sb.AppendLine(
                        $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Enum.\"));"
                    );
                    sb.AppendLine($"                }}");
                }
                else
                {
                    sb.AppendLine(
                        $"                problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse '{{__raw}}' as Enum.\"));"
                    );
                }

                break;

            case "StringArray":
                sb.AppendLine($"                var __parts = __raw.Split(',');");
                sb.AppendLine($"                var __arr = new string[__parts.Length];");
                sb.AppendLine($"                for (var __k = 0; __k < __parts.Length; __k++)");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    __arr[__k] = __parts[__k].Trim();");
                sb.AppendLine($"                }}");
                sb.AppendLine($"                __v{i} = __arr;");
                break;

            case "Int32Array":
                sb.AppendLine($"                var __parts = __raw.Split(',');");
                sb.AppendLine($"                var __arr = new int[__parts.Length];");
                sb.AppendLine($"                var __arrOk = true;");
                sb.AppendLine($"                for (var __k = 0; __k < __parts.Length; __k++)");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    var __part = __parts[__k].Trim();");
                sb.AppendLine(
                    $"                    if (!int.TryParse(__part, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out __arr[__k]))"
                );
                sb.AppendLine($"                    {{");
                sb.AppendLine(
                    $"                        problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"TypeMismatch\", $\"Column '{EscapeForInterpolated(col.Name)}' could not parse element '{{__part}}' as Int32.\"));"
                );
                sb.AppendLine($"                        __arrOk = false;");
                sb.AppendLine($"                        break;");
                sb.AppendLine($"                    }}");
                sb.AppendLine($"                }}");
                sb.AppendLine($"                if (__arrOk)");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    __v{i} = __arr;");
                sb.AppendLine($"                }}");
                break;
        }

        sb.AppendLine($"            }}");
        sb.AppendLine($"        }}");
    }

    static void AppendRangeCheck(StringBuilder sb, ColumnModel col, string valueExpr, string doubleExpr)
    {
        if (!col.Constraints.MinValue.HasValue && !col.Constraints.MaxValue.HasValue)
        {
            return;
        }

        var min = col.Constraints.MinValue ?? double.NegativeInfinity;
        var max = col.Constraints.MaxValue ?? double.PositiveInfinity;
        var colNameLit = ToLiteral(col.Name);
        var minStr = min.ToString(CultureInfo.InvariantCulture);
        var maxStr = max.ToString(CultureInfo.InvariantCulture);

        sb.AppendLine(
            $"                    if (!({doubleExpr} >= {FormatDouble(min)} && {doubleExpr} <= {FormatDouble(max)}))"
        );
        sb.AppendLine($"                    {{");
        sb.AppendLine(
            $"                        problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"Range\", $\"Column '{EscapeForInterpolated(col.Name)}' value {{{valueExpr}.ToString(global::System.Globalization.CultureInfo.InvariantCulture)}} is outside [{minStr}, {maxStr}].\"));"
        );
        sb.AppendLine($"                    }}");
    }

    static void AppendStringConstraintChecks(StringBuilder sb, ColumnModel col, string textVar)
    {
        var colNameLit = ToLiteral(col.Name);

        if (col.Constraints.Choices.HasValue)
        {
            var conditions = string.Join(
                " && ",
                col.Constraints.Choices.Value.Select(choice =>
                    $"!string.Equals({textVar}, {ToLiteral(choice)}, global::System.StringComparison.OrdinalIgnoreCase)"
                )
            );
            var joinedChoices = EscapeForInterpolated(string.Join(", ", col.Constraints.Choices.Value));
            sb.AppendLine($"                if ({conditions})");
            sb.AppendLine($"                {{");
            sb.AppendLine(
                $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"Choices\", $\"Column '{EscapeForInterpolated(col.Name)}' value '{{{textVar}}}' is not one of: {joinedChoices}.\"));"
            );
            sb.AppendLine($"                }}");
        }

        if (col.Constraints.Pattern != null)
        {
            var patternEsc = EscapeForInterpolated(col.Constraints.Pattern);
            sb.AppendLine($"                try");
            sb.AppendLine($"                {{");
            sb.AppendLine($"                    if (!_pattern{col.Index}.IsMatch({textVar}))");
            sb.AppendLine($"                    {{");
            sb.AppendLine(
                $"                        problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"Pattern\", $\"Column '{EscapeForInterpolated(col.Name)}' value '{{{textVar}}}' does not match pattern '{patternEsc}'.\"));"
            );
            sb.AppendLine($"                    }}");
            sb.AppendLine($"                }}");
            sb.AppendLine($"                catch (global::System.Text.RegularExpressions.RegexMatchTimeoutException)");
            sb.AppendLine($"                {{");
            sb.AppendLine(
                $"                    problems.Add(new global::UnityKits.MasterSerializer.ValidationProblem(TableName, row.RowNumber, {colNameLit}, \"Pattern\", {ToLiteral($"Column '{col.Name}' pattern '{col.Constraints.Pattern}' timed out.")}));"
            );
            sb.AppendLine($"                }}");
        }
    }

    static string BuildObjectCreationExpression(INamedTypeSymbol type, List<ExtractedColumn> columns)
    {
        var typeRef = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var hasParameterlessCtor = type.InstanceConstructors.Any(c =>
            !c.IsStatic
            && c.Parameters.Length == 0
            && c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
        );
        var allWritable = columns.All(c =>
            c.Property.SetMethod != null
            && c.Property.SetMethod.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
        );

        if (hasParameterlessCtor && allWritable)
        {
            var inits = string.Join(", ", columns.Select(c => $"{c.Property.Name} = __v{c.Model.Index}"));
            return $"new {typeRef} {{ {inits} }}";
        }

        IMethodSymbol? bestCtor = null;
        List<int>? bestArgIndices = null;
        foreach (var ctor in type.InstanceConstructors)
        {
            if (ctor.IsStatic || ctor.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
            {
                continue;
            }

            if (ctor.Parameters.Length == 0)
            {
                continue;
            }

            // Skip record copy constructors
            if (ctor.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(ctor.Parameters[0].Type, type))
            {
                continue;
            }

            var argIndices = new List<int>(ctor.Parameters.Length);
            var matchedAll = true;
            foreach (var param in ctor.Parameters)
            {
                var match = columns.FirstOrDefault(c =>
                    string.Equals(c.Property.Name, param.Name, StringComparison.OrdinalIgnoreCase)
                    && SymbolEqualityComparer.Default.Equals(c.Property.Type, param.Type)
                );
                if (match == null)
                {
                    matchedAll = false;
                    break;
                }

                argIndices.Add(match.Model.Index);
            }

            if (matchedAll && (bestCtor == null || ctor.Parameters.Length > bestCtor.Parameters.Length))
            {
                bestCtor = ctor;
                bestArgIndices = argIndices;
            }
        }

        if (bestCtor != null && bestArgIndices != null)
        {
            var usedSet = new HashSet<int>(bestArgIndices);
            var ctorArgs = string.Join(", ", bestArgIndices.Select(idx => $"__v{idx}"));
            var remaining = columns
                .Where(c =>
                    !usedSet.Contains(c.Model.Index)
                    && c.Property.SetMethod != null
                    && c.Property.SetMethod.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
                )
                .ToList();
            if (remaining.Count == 0)
            {
                return $"new {typeRef}({ctorArgs})";
            }

            var extraInits = string.Join(", ", remaining.Select(c => $"{c.Property.Name} = __v{c.Model.Index}"));
            return $"new {typeRef}({ctorArgs}) {{ {extraInits} }}";
        }

        var fallbackInits = string.Join(", ", columns.Select(c => $"{c.Property.Name} = __v{c.Model.Index}"));
        return $"new {typeRef} {{ {fallbackInits} }}";
    }

    static string GetDefaultInitializer(ColumnModel col)
    {
        if (col.IsNullable)
        {
            return "null";
        }

        return col.ValueType switch
        {
            "String" => "string.Empty",
            "StringArray" => "global::System.Array.Empty<string>()",
            "Int32Array" => "global::System.Array.Empty<int>()",
            _ => "default",
        };
    }

    static string BuildMessagePackObjectSource(INamedTypeSymbol type, string? ns)
    {
        var accessibility = type.DeclaredAccessibility switch
        {
            Accessibility.Public => "public",
            Accessibility.Internal => "internal",
            _ => "public",
        };
        var readonlyModifier = type.IsReadOnly ? "readonly " : string.Empty;
        var kind = type.IsRecord
            ? (type.TypeKind == TypeKind.Struct ? "record struct" : "record")
            : type.TypeKind switch
            {
                TypeKind.Struct => "struct",
                _ => "class",
            };
        var body =
            $"[global::MessagePack.MessagePackObject(keyAsPropertyName: true)]\n{accessibility} {readonlyModifier}partial {kind} {type.Name}\n{{\n}}";
        return Wrap(ns, body);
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

    static bool IsNumericValueType(string valueType) =>
        valueType is "Int32" or "Int64" or "Single" or "Double" or "Decimal";

    static bool TryGetDouble(object? value, out double result)
    {
        switch (value)
        {
            case double d:
                result = d;
                return true;
            case float f:
                result = f;
                return true;
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case decimal m:
                result = (double)m;
                return true;
            default:
                result = 0d;
                return false;
        }
    }

    static string FormatDouble(double value)
    {
        if (double.IsNegativeInfinity(value))
        {
            return "double.NegativeInfinity";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "double.PositiveInfinity";
        }

        return value.ToString("R", CultureInfo.InvariantCulture) + "d";
    }

    static void GetDescription(IPropertySymbol prop, out string? description, out string? example, out string? hint)
    {
        description = null;
        example = null;
        hint = null;

        var attr = GetAttribute(prop, DescriptionAttributeName);
        if (attr == null)
        {
            return;
        }

        if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string desc)
        {
            description = desc;
        }

        foreach (var named in attr.NamedArguments)
        {
            if (named.Key == "Example" && named.Value.Value is string ex)
            {
                example = ex;
            }
            else if (named.Key == "Hint" && named.Value.Value is string h)
            {
                hint = h;
            }
        }
    }

    static AttributeData? GetAttribute(ISymbol symbol, string metadataName) =>
        symbol.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == metadataName);

    static bool HasAttribute(ISymbol symbol, string metadataName) => GetAttribute(symbol, metadataName) != null;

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

    static ITypeSymbol UnwrapNullable(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            return named.TypeArguments[0];
        }

        return type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
    }

    static string? GetMemoryTableName(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attr in attributes)
        {
            if (attr.AttributeClass?.ToDisplayString() != MemoryTableAttributeMetadataName)
            {
                continue;
            }

            if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string name)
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

    static string ToLiteral(string value) => SyntaxFactory.Literal(value).ToString();

    static string EscapeIdentifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    static string EscapeForInterpolated(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("{", "{{")
            .Replace("}", "}}");

    sealed class ExtractedColumn
    {
        public ExtractedColumn(IPropertySymbol property, ColumnModel model)
        {
            Property = property;
            Model = model;
        }

        public IPropertySymbol Property { get; }

        public ColumnModel Model { get; }
    }

    sealed record LocationInfo(string FilePath, TextSpan TextSpan, LinePositionSpan LineSpan)
    {
        public static LocationInfo? From(Location? location)
        {
            if (location == null || location.SourceTree == null)
            {
                return null;
            }

            return new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span);
        }

        public Location ToLocation() => Location.Create(FilePath, TextSpan, LineSpan);
    }

    sealed record DiagnosticInfo(
        DiagnosticDescriptor Descriptor,
        LocationInfo? Location,
        EquatableArray<string> MessageArgs
    )
    {
        public static DiagnosticInfo Create(
            DiagnosticDescriptor descriptor,
            LocationInfo? location,
            params string[] messageArgs
        ) => new(descriptor, location, new EquatableArray<string>(messageArgs.ToImmutableArray()));

        public Diagnostic ToDiagnostic()
        {
            var args = new object[MessageArgs.Length];
            for (var i = 0; i < MessageArgs.Length; i++)
            {
                args[i] = MessageArgs[i];
            }

            return Diagnostic.Create(Descriptor, Location?.ToLocation(), args);
        }
    }

    sealed record ConstraintsModel(
        bool IsRequired,
        double? MinValue,
        double? MaxValue,
        EquatableArray<string>? Choices,
        string? Pattern,
        string? ReferenceTable,
        string? ReferenceColumn
    )
    {
        public bool HasAny =>
            IsRequired
            || MinValue.HasValue
            || MaxValue.HasValue
            || Choices.HasValue
            || Pattern != null
            || ReferenceTable != null
            || ReferenceColumn != null;
    }

    sealed record ColumnModel(
        string Name,
        int Index,
        string ValueType,
        string PropertyTypeRef,
        string UnderlyingTypeRef,
        bool IsNullable,
        bool IsPrimaryKey,
        ConstraintsModel Constraints,
        EquatableArray<string>? EnumValues,
        string? Description,
        string? Example,
        string? Hint
    );

    sealed record TableModel(
        string TableName,
        string TypeName,
        string? ContainingNamespace,
        string TypeRef,
        string HintName,
        string AccessibilityKeyword,
        string PrimaryKeyName,
        string CreationExpression,
        bool EmitMessagePackObject,
        string? MessagePackObjectSource,
        EquatableArray<ColumnModel> Columns
    );

    sealed record TableGenerationResult(TableModel? Model, EquatableArray<DiagnosticInfo> Diagnostics);

    readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T>
        where T : IEquatable<T>
    {
        readonly ImmutableArray<T> _array;

        public EquatableArray(ImmutableArray<T> array)
        {
            _array = array.IsDefault ? ImmutableArray<T>.Empty : array;
        }

        public int Length => _array.IsDefault ? 0 : _array.Length;

        public T this[int index] => _array[index];

        public ImmutableArray<T>.Enumerator GetEnumerator() =>
            (_array.IsDefault ? ImmutableArray<T>.Empty : _array).GetEnumerator();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() =>
            ((IEnumerable<T>)(_array.IsDefault ? ImmutableArray<T>.Empty : _array)).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() =>
            ((IEnumerable)(_array.IsDefault ? ImmutableArray<T>.Empty : _array)).GetEnumerator();

        public bool Equals(EquatableArray<T> other)
        {
            var left = _array.IsDefault ? ImmutableArray<T>.Empty : _array;
            var right = other._array.IsDefault ? ImmutableArray<T>.Empty : other._array;
            if (left.Length != right.Length)
            {
                return false;
            }

            for (var i = 0; i < left.Length; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(left[i], right[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            if (_array.IsDefaultOrEmpty)
            {
                return 0;
            }
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < _array.Length; i++)
                {
                    hash = (hash * 31) + EqualityComparer<T>.Default.GetHashCode(_array[i]);
                }

                return hash;
            }
        }

        public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

        public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);
    }
}
