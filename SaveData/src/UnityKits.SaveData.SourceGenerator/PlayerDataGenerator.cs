using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace UnityKits.SaveData.SourceGenerator;

[Generator]
public sealed class PlayerDataGenerator : IIncrementalGenerator
{
    private const string SingleAttributeMetadataName = "UnityKits.SaveData.Schema.PlayerDataSingleAttribute";
    private const string CollectionAttributeMetadataName = "UnityKits.SaveData.Schema.PlayerDataCollectionAttribute";
    private const string SessionAttributeMetadataName = "UnityKits.SaveData.Schema.PlayerDataSessionAttribute";
    private const string KeyAttributeMetadataName = "UnityKits.SaveData.Schema.PlayerDataKeyAttribute";
    private const string MemoryPackableAttributeMetadataName = "MemoryPack.MemoryPackableAttribute";

    private static readonly HashSet<string> _reservedPropertyNames = new(StringComparer.Ordinal)
    {
        "IsDirty",
        "IsLoaded",
        "LastLoadedFormatVersion",
        "DocumentKeys",
        "GetDirtyDocumentKeys",
        "ResetToDefaults",
        "Loaded",
        "Committed",
        "DirtyChanged",
        "LoadAsync",
        "CommitAsync",
        "SuppressNotifications",
        "AddValidator",
        "DisposeAsync",
        "OpenAsync",
        "AddDocument",
        "AddCollection",
        "CurrentFormatVersion",
    };

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var sessionTargets = context.SyntaxProvider.ForAttributeWithMetadataName(
            SessionAttributeMetadataName,
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (ctx, _) => ctx
        );

        context.RegisterSourceOutput(sessionTargets.Collect(), static (spc, sessions) => Emit(spc, sessions));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<GeneratorAttributeSyntaxContext> sessions)
    {
        foreach (var sessionCtx in sessions)
        {
            var sessionType = (INamedTypeSymbol)sessionCtx.TargetSymbol;

            if (
                sessionCtx.TargetNode is not ClassDeclarationSyntax classSyntax
                || !classSyntax.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
            )
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Diagnostics.SessionClassNotPartial,
                        sessionType.Locations.FirstOrDefault(),
                        sessionType.Name
                    )
                );
                continue;
            }

            if (sessionType.ContainingType is not null || sessionType.TypeParameters.Length > 0)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Diagnostics.SessionClassNestedOrGeneric,
                        sessionType.Locations.FirstOrDefault(),
                        sessionType.Name
                    )
                );
                continue;
            }

            var autoCommit = GetAutoCommitOnDispose(sessionCtx.Attributes);
            var documents = new List<DocumentInfo>();
            var seenPropertyNames = new HashSet<string>(StringComparer.Ordinal);
            var seenFieldNames = new HashSet<string>(StringComparer.Ordinal);
            var seenStorageKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var attribute in sessionType.GetAttributes())
            {
                var metadataName = attribute.AttributeClass?.ToDisplayString();
                var isCollection = metadataName == CollectionAttributeMetadataName;
                if (!isCollection && metadataName != SingleAttributeMetadataName)
                    continue;

                var location = GetAttributeLocation(attribute) ?? sessionType.Locations.FirstOrDefault();

                if (
                    attribute.ConstructorArguments.Length < 1
                    || attribute.ConstructorArguments[0].Value is not ITypeSymbol entityTypeRaw
                    || !IsValidEntityType(entityTypeRaw)
                )
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.InvalidEntityType,
                            location,
                            attribute.ConstructorArguments.Length > 0
                                ? attribute.ConstructorArguments[0].Value?.ToString() ?? "?"
                                : "?"
                        )
                    );
                    continue;
                }

                var entityType = (INamedTypeSymbol)entityTypeRaw;

                var rawPropertyName =
                    attribute.ConstructorArguments.Length > 1
                        ? attribute.ConstructorArguments[1].Value as string
                        : null;
                var propertyName = string.IsNullOrEmpty(rawPropertyName) ? entityType.Name : rawPropertyName!;

                if (!SyntaxFacts.IsValidIdentifier(propertyName))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.InvalidPropertyNameIdentifier,
                            location,
                            sessionType.Name,
                            propertyName
                        )
                    );
                    continue;
                }

                if (!seenPropertyNames.Add(propertyName))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(Diagnostics.DuplicatePropertyName, location, sessionType.Name, propertyName)
                    );
                    continue;
                }

                if (_reservedPropertyNames.Contains(propertyName) || !seenFieldNames.Add(ToFieldName(propertyName)))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(Diagnostics.ReservedPropertyName, location, sessionType.Name, propertyName)
                    );
                    continue;
                }

                if (!HasVersionTolerantMemoryPackable(entityType))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.MissingVersionTolerantMemoryPackable,
                            entityType.Locations.FirstOrDefault() ?? location,
                            entityType.Name
                        )
                    );
                    continue;
                }

                var storageKey = GetNamedArgument(attribute, "Key") ?? propertyName;

                if (isCollection)
                {
                    if (!TryGetKeyMember(entityType, out var keyMember, out var keyType))
                    {
                        var count = CountKeyMembers(entityType);
                        context.ReportDiagnostic(
                            Diagnostic.Create(
                                Diagnostics.InvalidPlayerDataKeyCount,
                                entityType.Locations.FirstOrDefault() ?? location,
                                entityType.Name,
                                count
                            )
                        );
                        continue;
                    }

                    if (!seenStorageKeys.Add(storageKey))
                    {
                        context.ReportDiagnostic(
                            Diagnostic.Create(Diagnostics.DuplicateDocumentKey, location, sessionType.Name, storageKey)
                        );
                        continue;
                    }

                    documents.Add(DocumentInfo.Collection(propertyName, entityType, keyType, keyMember, storageKey));
                }
                else
                {
                    if (!TryResolveDefaultFactory(entityType, attribute, out var defaultExpr))
                    {
                        context.ReportDiagnostic(
                            Diagnostic.Create(
                                Diagnostics.MissingDefaultFactory,
                                location,
                                propertyName,
                                entityType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                            )
                        );
                        continue;
                    }

                    if (!seenStorageKeys.Add(storageKey))
                    {
                        context.ReportDiagnostic(
                            Diagnostic.Create(Diagnostics.DuplicateDocumentKey, location, sessionType.Name, storageKey)
                        );
                        continue;
                    }

                    documents.Add(DocumentInfo.Single(propertyName, entityType, storageKey, defaultExpr));
                }
            }

            var source = GenerateSession(sessionType, documents, autoCommit);
            context.AddSource($"{sessionType.Name}.PlayerDataSession.g.cs", SourceText.From(source, Encoding.UTF8));
        }
    }

    private static string GenerateSession(INamedTypeSymbol session, List<DocumentInfo> documents, bool autoCommit)
    {
        var sessionNs = session.ContainingNamespace.IsGlobalNamespace
            ? null
            : session.ContainingNamespace.ToDisplayString();
        var indent = sessionNs is null ? "" : "    ";

        var shortNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "IDoc",
            "IBag",
            "ISaveBackend",
            "ISaveMigration",
            "IEnumerable",
            "ValueTask",
            "CancellationToken",
            "SaveSession",
        };
        var useShortNames = documents.All(d =>
            !shortNames.Contains(d.EntityType.Name) && (d.KeyType is null || !shortNames.Contains(d.KeyType.Name))
        );
        var docName = useShortNames ? "IDoc" : "global::UnityKits.SaveData.Documents.IDoc";
        var bagName = useShortNames ? "IBag" : "global::UnityKits.SaveData.Documents.IBag";
        var backendName = useShortNames ? "ISaveBackend" : "global::UnityKits.SaveData.Persistence.ISaveBackend";
        var migrationName = useShortNames ? "ISaveMigration" : "global::UnityKits.SaveData.Migrations.ISaveMigration";
        var enumerableName = useShortNames ? "IEnumerable" : "global::System.Collections.Generic.IEnumerable";
        var valueTaskName = useShortNames ? "ValueTask" : "global::System.Threading.Tasks.ValueTask";
        var cancellationName = useShortNames ? "CancellationToken" : "global::System.Threading.CancellationToken";
        var baseName = useShortNames ? "SaveSession" : "global::UnityKits.SaveData.Sessions.SaveSession";

        var fields = new List<string>();
        var props = new List<string>();
        var ctorBody = new List<string>();

        foreach (var doc in documents)
        {
            var propName = doc.PropertyName;
            var fieldName = ToFieldName(propName);
            var keyLiteral = ToLiteral(doc.StorageKey);

            if (doc.IsCollection)
            {
                var keyRef = doc.KeyType!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var typeRef = doc.EntityType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var keyAccess = FormatKeyAccess(doc.KeyMember!);
                fields.Add($"private readonly {bagName}<{keyRef}, {typeRef}> {fieldName};");
                props.Add($"public {bagName}<{keyRef}, {typeRef}> {propName} => {fieldName};");
                ctorBody.Add(
                    $"{fieldName} = AddCollection<{keyRef}, {typeRef}>({keyLiteral}, static e => e{keyAccess});"
                );
            }
            else
            {
                var typeRef = doc.EntityType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                fields.Add($"private readonly {docName}<{typeRef}> {fieldName};");
                props.Add($"public {docName}<{typeRef}> {propName} => {fieldName};");
                ctorBody.Add($"{fieldName} = AddDocument({keyLiteral}, {doc.DefaultFactoryExpression});");
            }
        }

        var accessibility = session.DeclaredAccessibility switch
        {
            Accessibility.Public => "public ",
            Accessibility.Internal => "internal ",
            Accessibility.ProtectedAndInternal => "private protected ",
            Accessibility.ProtectedOrInternal => "protected internal ",
            Accessibility.Protected => "protected ",
            Accessibility.Private => "private ",
            _ => "",
        };

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        if (useShortNames)
        {
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine("using System.Threading;");
            sb.AppendLine("using System.Threading.Tasks;");
            sb.AppendLine("using UnityKits.SaveData.Documents;");
            sb.AppendLine("using UnityKits.SaveData.Migrations;");
            sb.AppendLine("using UnityKits.SaveData.Persistence;");
            sb.AppendLine("using UnityKits.SaveData.Sessions;");
            sb.AppendLine();
        }
        if (sessionNs is not null)
        {
            sb.AppendLine($"namespace {sessionNs}");
            sb.AppendLine("{");
        }

        sb.AppendLine($"{indent}{accessibility}partial class {session.Name} : {baseName}");
        sb.AppendLine($"{indent}{{");
        foreach (var f in fields)
            sb.AppendLine($"{indent}    {f}");
        if (fields.Count > 0)
            sb.AppendLine();
        foreach (var p2 in props)
            sb.AppendLine($"{indent}    {p2}");
        if (props.Count > 0)
            sb.AppendLine();
        sb.AppendLine(
            $"{indent}    public {session.Name}({backendName} backend, {enumerableName}<{migrationName}>? migrations = null) : base(backend, migrations)"
        );
        sb.AppendLine($"{indent}    {{");
        foreach (var line in ctorBody)
            sb.AppendLine($"{indent}        {line}");
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine();
        sb.AppendLine(
            $"{indent}    public static async {valueTaskName}<{session.Name}> OpenAsync({backendName} backend, {cancellationName} cancellationToken = default, {enumerableName}<{migrationName}>? migrations = null)"
        );
        sb.AppendLine($"{indent}    {{");
        sb.AppendLine($"{indent}        var session = new {session.Name}(backend, migrations);");
        sb.AppendLine($"{indent}        await session.LoadAsync(cancellationToken).ConfigureAwait(false);");
        sb.AppendLine($"{indent}        return session;");
        sb.AppendLine($"{indent}    }}");
        if (autoCommit)
        {
            sb.AppendLine();
            sb.AppendLine($"{indent}    /// <summary>");
            sb.AppendLine(
                $"{indent}    /// 破棄時に未保存の変更があればコミットする。PlayerDataSession 属性の AutoCommitOnDispose で宣言された動作"
            );
            sb.AppendLine($"{indent}    /// </summary>");
            sb.AppendLine($"{indent}    public override async {valueTaskName} DisposeAsync()");
            sb.AppendLine($"{indent}    {{");
            sb.AppendLine($"{indent}        if (IsDirty)");
            sb.AppendLine($"{indent}            await CommitAsync().ConfigureAwait(false);");
            sb.AppendLine($"{indent}    }}");
        }

        sb.AppendLine($"{indent}}}");

        if (sessionNs is not null)
            sb.AppendLine("}");

        return sb.ToString();
    }

    private static bool IsValidEntityType(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsUnboundGenericType: false };

    private static string ToFieldName(string propertyName) =>
        "_" + char.ToLowerInvariant(propertyName[0]) + propertyName.Substring(1);

    private static Location? GetAttributeLocation(AttributeData attribute) =>
        attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation();

    private static bool TryResolveDefaultFactory(
        INamedTypeSymbol docType,
        AttributeData attribute,
        out string expression
    )
    {
        expression = null!;
        var defaultName = GetNamedArgument(attribute, "Default");
        var typeRef = docType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        if (!string.IsNullOrEmpty(defaultName))
        {
            var method = docType
                .GetMembers(defaultName!)
                .OfType<IMethodSymbol>()
                .FirstOrDefault(m =>
                    m.IsStatic
                    && m.Parameters.Length == 0
                    && SymbolEqualityComparer.Default.Equals(m.ReturnType, docType)
                );
            if (method is null)
                return false;
            expression = $"static () => {typeRef}.{method.Name}()";
            return true;
        }

        var ctor = docType.InstanceConstructors.FirstOrDefault(c =>
            c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public
        );
        if (ctor is not null)
        {
            expression = $"static () => new {typeRef}()";
            return true;
        }

        return false;
    }

    private static bool TryGetKeyMember(INamedTypeSymbol entityType, out ISymbol keyMember, out ITypeSymbol keyType)
    {
        keyMember = null!;
        keyType = null!;
        var keyMembers = entityType
            .GetMembers()
            .Where(m => m is IPropertySymbol or IFieldSymbol)
            .Where(m => HasAttribute(m, KeyAttributeMetadataName))
            .ToList();

        if (keyMembers.Count != 1)
            return false;
        keyMember = keyMembers[0];
        keyType = keyMember switch
        {
            IPropertySymbol p => p.Type,
            IFieldSymbol f => f.Type,
            _ => throw new InvalidOperationException("unreachable"),
        };
        return true;
    }

    private static int CountKeyMembers(INamedTypeSymbol entityType) =>
        entityType
            .GetMembers()
            .Where(m => m is IPropertySymbol or IFieldSymbol)
            .Count(m => HasAttribute(m, KeyAttributeMetadataName));

    private static string FormatKeyAccess(ISymbol keyMember) =>
        keyMember switch
        {
            IPropertySymbol p => "." + p.Name,
            IFieldSymbol f => "." + f.Name,
            _ => throw new InvalidOperationException("unreachable"),
        };

    private static bool HasAttribute(ISymbol symbol, string metadataName) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == metadataName);

    private static bool HasVersionTolerantMemoryPackable(INamedTypeSymbol type)
    {
        var attribute = type.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == MemoryPackableAttributeMetadataName);
        if (attribute is null)
            return false;
        if (attribute.ConstructorArguments.Length != 1)
            return false;

        var arg = attribute.ConstructorArguments[0];
        if (arg.Type is not { } enumType)
            return false;

        var versionTolerantMember = enumType
            .GetMembers()
            .OfType<IFieldSymbol>()
            .FirstOrDefault(f => f.Name == "VersionTolerant" && f.HasConstantValue);

        return versionTolerantMember is not null && Equals(versionTolerantMember.ConstantValue, arg.Value);
    }

    private static bool GetAutoCommitOnDispose(ImmutableArray<AttributeData> attributes)
    {
        var attribute = attributes.FirstOrDefault(a =>
            a.AttributeClass?.ToDisplayString() == SessionAttributeMetadataName
        );
        var arg = attribute?.NamedArguments.FirstOrDefault(kv => kv.Key == "AutoCommitOnDispose");
        return arg?.Value.Value is true;
    }

    private static string? GetNamedArgument(AttributeData attribute, string name)
    {
        var arg = attribute.NamedArguments.FirstOrDefault(kv => kv.Key == name);
        return arg.Value.Value as string;
    }

    private static string ToLiteral(string value) =>
        Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Literal(value).ToString();

    private sealed class DocumentInfo
    {
        private DocumentInfo(
            string propertyName,
            INamedTypeSymbol entityType,
            string storageKey,
            bool isCollection,
            ITypeSymbol? keyType,
            ISymbol? keyMember,
            string? defaultFactoryExpression
        )
        {
            PropertyName = propertyName;
            EntityType = entityType;
            StorageKey = storageKey;
            IsCollection = isCollection;
            KeyType = keyType;
            KeyMember = keyMember;
            DefaultFactoryExpression = defaultFactoryExpression;
        }

        public string PropertyName { get; }
        public INamedTypeSymbol EntityType { get; }
        public string StorageKey { get; }
        public bool IsCollection { get; }
        public ITypeSymbol? KeyType { get; }
        public ISymbol? KeyMember { get; }
        public string? DefaultFactoryExpression { get; }

        public static DocumentInfo Single(
            string propertyName,
            INamedTypeSymbol entityType,
            string storageKey,
            string defaultFactoryExpression
        ) =>
            new(
                propertyName,
                entityType,
                storageKey,
                isCollection: false,
                keyType: null,
                keyMember: null,
                defaultFactoryExpression
            );

        public static DocumentInfo Collection(
            string propertyName,
            INamedTypeSymbol entityType,
            ITypeSymbol keyType,
            ISymbol keyMember,
            string storageKey
        ) =>
            new(
                propertyName,
                entityType,
                storageKey,
                isCollection: true,
                keyType,
                keyMember,
                defaultFactoryExpression: null
            );
    }
}
