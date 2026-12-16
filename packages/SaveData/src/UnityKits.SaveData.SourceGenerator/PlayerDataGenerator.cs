using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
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
    private const string SessionBaseMetadataName = "UnityKits.SaveData.Sessions.SaveSession";

    // 生成クラス自身が足すメンバーだけを置く。基底のメンバーをここへ写すと、基底へ足すたびに人手の追随が要るため。
    private static readonly HashSet<string> _generatedMemberNames = new(StringComparer.Ordinal) { "OpenAsync" };

    private static readonly HashSet<string> _shortNames = new(StringComparer.Ordinal)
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

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var sessionModels = context.SyntaxProvider.ForAttributeWithMetadataName(
            SessionAttributeMetadataName,
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (ctx, cancellationToken) => BuildSessionModel(ctx, cancellationToken)
        );

        context.RegisterSourceOutput(sessionModels, static (spc, model) => Emit(spc, model));
    }

    private static SessionModel BuildSessionModel(
        GeneratorAttributeSyntaxContext sessionCtx,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sessionType = (INamedTypeSymbol)sessionCtx.TargetSymbol;
        var compilation = sessionCtx.SemanticModel.Compilation;
        var diagnostics = new List<DiagnosticData>();

        if (
            sessionCtx.TargetNode is not ClassDeclarationSyntax classSyntax
            || !classSyntax.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
        )
        {
            diagnostics.Add(
                CreateDiagnostic(
                    DiagnosticKind.SessionClassNotPartial,
                    sessionType.Locations.FirstOrDefault(),
                    sessionType.Name
                )
            );
            return SessionModel.Invalid(new EquatableArray<DiagnosticData>(diagnostics.ToArray()));
        }

        if (sessionType.ContainingType is not null || sessionType.TypeParameters.Length > 0)
        {
            diagnostics.Add(
                CreateDiagnostic(
                    DiagnosticKind.SessionClassNestedOrGeneric,
                    sessionType.Locations.FirstOrDefault(),
                    sessionType.Name
                )
            );
            return SessionModel.Invalid(new EquatableArray<DiagnosticData>(diagnostics.ToArray()));
        }

        var reservedPropertyNames = GetReservedPropertyNames(compilation, sessionType);
        var autoCommit = GetAutoCommitOnDispose(sessionCtx.Attributes);
        var documents = new List<DocumentModel>();
        var seenPropertyNames = new HashSet<string>(StringComparer.Ordinal);
        var seenFieldNames = new HashSet<string>(StringComparer.Ordinal);
        var seenStorageKeys = new HashSet<string>(StringComparer.Ordinal);
        var useShortNames = true;

        foreach (var attribute in sessionType.GetAttributes())
        {
            cancellationToken.ThrowIfCancellationRequested();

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
                diagnostics.Add(
                    CreateDiagnostic(
                        DiagnosticKind.InvalidEntityType,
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
                attribute.ConstructorArguments.Length > 1 ? attribute.ConstructorArguments[1].Value as string : null;
            var propertyName = string.IsNullOrEmpty(rawPropertyName) ? entityType.Name : rawPropertyName!;

            if (
                !SyntaxFacts.IsValidIdentifier(propertyName)
                || SyntaxFacts.GetKeywordKind(propertyName) != SyntaxKind.None
            )
            {
                diagnostics.Add(
                    CreateDiagnostic(
                        DiagnosticKind.InvalidPropertyNameIdentifier,
                        location,
                        sessionType.Name,
                        propertyName
                    )
                );
                continue;
            }

            if (!seenPropertyNames.Add(propertyName))
            {
                diagnostics.Add(
                    CreateDiagnostic(DiagnosticKind.DuplicatePropertyName, location, sessionType.Name, propertyName)
                );
                continue;
            }

            if (
                reservedPropertyNames.Contains(propertyName)
                || string.Equals(propertyName, sessionType.Name, StringComparison.Ordinal)
                || _shortNames.Contains(propertyName)
                || !seenFieldNames.Add(ToFieldName(propertyName))
            )
            {
                diagnostics.Add(
                    CreateDiagnostic(DiagnosticKind.ReservedPropertyName, location, sessionType.Name, propertyName)
                );
                continue;
            }

            if (!HasVersionTolerantMemoryPackable(entityType))
            {
                diagnostics.Add(
                    CreateDiagnostic(
                        DiagnosticKind.MissingVersionTolerantMemoryPackable,
                        entityType.Locations.FirstOrDefault() ?? location,
                        entityType.Name
                    )
                );
                continue;
            }

            var storageKey = GetNamedArgument(attribute, "Key") ?? propertyName;
            if (string.IsNullOrWhiteSpace(storageKey))
            {
                diagnostics.Add(
                    CreateDiagnostic(DiagnosticKind.EmptyDocumentKey, location, sessionType.Name, propertyName)
                );
                continue;
            }

            if (isCollection)
            {
                var keyResult = TryGetKeyMember(
                    compilation,
                    sessionType,
                    entityType,
                    out var keyMember,
                    out var keyType,
                    out var keyCount
                );
                if (keyResult == KeyMemberValidationResult.InvalidCount)
                {
                    diagnostics.Add(
                        CreateDiagnostic(
                            DiagnosticKind.InvalidPlayerDataKeyCount,
                            entityType.Locations.FirstOrDefault() ?? location,
                            entityType.Name,
                            keyCount.ToString(CultureInfo.InvariantCulture)
                        )
                    );
                    continue;
                }

                if (keyResult == KeyMemberValidationResult.InvalidMember)
                {
                    diagnostics.Add(
                        CreateDiagnostic(
                            DiagnosticKind.InvalidPlayerDataKeyMember,
                            keyMember.Locations.FirstOrDefault() ?? entityType.Locations.FirstOrDefault() ?? location,
                            keyMember.Name,
                            entityType.Name
                        )
                    );
                    continue;
                }

                if (!seenStorageKeys.Add(storageKey))
                {
                    diagnostics.Add(
                        CreateDiagnostic(DiagnosticKind.DuplicateDocumentKey, location, sessionType.Name, storageKey)
                    );
                    continue;
                }

                if (_shortNames.Contains(entityType.Name) || _shortNames.Contains(keyType.Name))
                    useShortNames = false;

                documents.Add(
                    DocumentModel.Collection(
                        propertyName,
                        entityType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        keyType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        keyMember.Name,
                        storageKey
                    )
                );
            }
            else
            {
                if (!TryResolveDefaultFactory(compilation, sessionType, entityType, attribute, out var defaultExpr))
                {
                    diagnostics.Add(
                        CreateDiagnostic(
                            DiagnosticKind.MissingDefaultFactory,
                            location,
                            propertyName,
                            entityType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                        )
                    );
                    continue;
                }

                if (!seenStorageKeys.Add(storageKey))
                {
                    diagnostics.Add(
                        CreateDiagnostic(DiagnosticKind.DuplicateDocumentKey, location, sessionType.Name, storageKey)
                    );
                    continue;
                }

                if (_shortNames.Contains(entityType.Name))
                    useShortNames = false;

                documents.Add(
                    DocumentModel.Single(
                        propertyName,
                        entityType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        storageKey,
                        defaultExpr
                    )
                );
            }
        }

        var sessionNs = sessionType.ContainingNamespace.IsGlobalNamespace
            ? null
            : sessionType.ContainingNamespace.ToDisplayString();

        var accessibility = sessionType.DeclaredAccessibility switch
        {
            Accessibility.Public => "public ",
            Accessibility.Internal => "internal ",
            Accessibility.ProtectedAndInternal => "private protected ",
            Accessibility.ProtectedOrInternal => "protected internal ",
            Accessibility.Protected => "protected ",
            Accessibility.Private => "private ",
            _ => "",
        };

        return new SessionModel(
            ShouldEmit: true,
            HintName: GetHintName(sessionNs, sessionType.Name),
            Namespace: sessionNs,
            SessionName: sessionType.Name,
            AccessibilityKeyword: accessibility,
            AutoCommitOnDispose: autoCommit,
            UseShortNames: useShortNames,
            Documents: new EquatableArray<DocumentModel>(documents.ToArray()),
            Diagnostics: new EquatableArray<DiagnosticData>(diagnostics.ToArray())
        );
    }

    private static void Emit(SourceProductionContext context, SessionModel model)
    {
        foreach (var diag in model.Diagnostics)
        {
            var descriptor = GetDescriptor(diag.Kind);
            var location = diag.Location?.ToLocation() ?? Location.None;
            object[] args = new object[diag.Args.Length];
            for (var i = 0; i < diag.Args.Length; i++)
                args[i] = diag.Args[i];
            context.ReportDiagnostic(Diagnostic.Create(descriptor, location, args));
        }

        if (!model.ShouldEmit)
            return;

        var source = GenerateSession(model);
        context.AddSource(model.HintName, SourceText.From(source, Encoding.UTF8));
    }

    private static string GenerateSession(SessionModel model)
    {
        var sessionNs = model.Namespace;
        var indent = sessionNs is null ? "" : "    ";

        var useShortNames = model.UseShortNames;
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

        foreach (var doc in model.Documents)
        {
            var propName = doc.PropertyName;
            var fieldName = ToFieldName(propName);
            var keyLiteral = ToLiteral(doc.StorageKey);

            if (doc.IsCollection)
            {
                var keyRef = doc.KeyTypeFullyQualified!;
                var typeRef = doc.EntityTypeFullyQualified;
                var keyAccess = "." + doc.KeyMemberName!;
                fields.Add($"private readonly {bagName}<{keyRef}, {typeRef}> {fieldName};");
                props.Add($"public {bagName}<{keyRef}, {typeRef}> {propName} => {fieldName};");
                ctorBody.Add(
                    $"{fieldName} = AddCollection<{keyRef}, {typeRef}>({keyLiteral}, static e => e{keyAccess});"
                );
            }
            else
            {
                var typeRef = doc.EntityTypeFullyQualified;
                fields.Add($"private readonly {docName}<{typeRef}> {fieldName};");
                props.Add($"public {docName}<{typeRef}> {propName} => {fieldName};");
                ctorBody.Add($"{fieldName} = AddDocument({keyLiteral}, {doc.DefaultFactoryExpression});");
            }
        }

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

        sb.AppendLine($"{indent}{model.AccessibilityKeyword}partial class {model.SessionName} : {baseName}");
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
            $"{indent}    public {model.SessionName}({backendName} backend, {enumerableName}<{migrationName}>? migrations = null) : base(backend, migrations)"
        );
        sb.AppendLine($"{indent}    {{");
        foreach (var line in ctorBody)
            sb.AppendLine($"{indent}        {line}");
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine();
        sb.AppendLine(
            $"{indent}    public static async {valueTaskName}<{model.SessionName}> OpenAsync({backendName} backend, {cancellationName} cancellationToken = default, {enumerableName}<{migrationName}>? migrations = null)"
        );
        sb.AppendLine($"{indent}    {{");
        sb.AppendLine($"{indent}        var session = new {model.SessionName}(backend, migrations);");
        sb.AppendLine($"{indent}        await session.LoadAsync(cancellationToken).ConfigureAwait(false);");
        sb.AppendLine($"{indent}        return session;");
        sb.AppendLine($"{indent}    }}");
        if (model.AutoCommitOnDispose)
        {
            sb.AppendLine();
            sb.AppendLine($"{indent}    /// <summary>");
            sb.AppendLine(
                $"{indent}    /// 破棄時に未保存の変更があればコミットする。PlayerDataSession 属性の AutoCommitOnDispose で宣言された動作"
            );
            sb.AppendLine($"{indent}    /// </summary>");
            sb.AppendLine($"{indent}    protected override bool AutoCommitOnDispose => true;");
        }

        sb.AppendLine($"{indent}}}");

        if (sessionNs is not null)
            sb.AppendLine("}");

        return sb.ToString();
    }

    private static HashSet<string> GetReservedPropertyNames(Compilation compilation, INamedTypeSymbol sessionType)
    {
        var names = new HashSet<string>(_generatedMemberNames, StringComparer.Ordinal);
        var baseType = compilation.GetTypeByMetadataName(SessionBaseMetadataName);
        if (baseType is null)
            return names;

        var sameAssembly = SymbolEqualityComparer.Default.Equals(
            baseType.ContainingAssembly,
            sessionType.ContainingAssembly
        );
        foreach (var member in baseType.GetMembers())
        {
            if (member is IMethodSymbol { MethodKind: not MethodKind.Ordinary })
                continue;
            var accessible = member.DeclaredAccessibility switch
            {
                Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal => true,
                Accessibility.Internal or Accessibility.ProtectedAndInternal => sameAssembly,
                _ => false,
            };
            if (accessible)
                names.Add(member.Name);
        }
        return names;
    }

    private static string GetHintName(string? sessionNamespace, string sessionName) =>
        sessionNamespace is null
            ? $"{sessionName}.PlayerDataSession.g.cs"
            : $"{sessionNamespace}.{sessionName}.PlayerDataSession.g.cs";

    private static bool IsValidEntityType(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsUnboundGenericType: false };

    private static string ToFieldName(string propertyName) =>
        "_" + char.ToLowerInvariant(propertyName[0]) + propertyName.Substring(1);

    private static Location? GetAttributeLocation(AttributeData attribute) =>
        attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation();

    private static bool TryResolveDefaultFactory(
        Compilation compilation,
        INamedTypeSymbol sessionType,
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
                    && !m.IsGenericMethod
                    && m.DeclaredAccessibility == Accessibility.Public
                    && compilation.IsSymbolAccessibleWithin(m, sessionType)
                    && m.Parameters.Length == 0
                    && SymbolEqualityComparer.Default.Equals(m.ReturnType, docType)
                );
            if (method is null)
                return false;
            expression = $"static () => {typeRef}.{method.Name}()";
            return true;
        }

        var ctor = docType.InstanceConstructors.FirstOrDefault(c =>
            c.Parameters.Length == 0
            && c.DeclaredAccessibility == Accessibility.Public
            && compilation.IsSymbolAccessibleWithin(c, sessionType)
        );
        if (ctor is not null)
        {
            expression = $"static () => new {typeRef}()";
            return true;
        }

        return false;
    }

    private static KeyMemberValidationResult TryGetKeyMember(
        Compilation compilation,
        INamedTypeSymbol sessionType,
        INamedTypeSymbol entityType,
        out ISymbol keyMember,
        out ITypeSymbol keyType,
        out int count
    )
    {
        keyMember = null!;
        keyType = null!;
        var keyMembers = entityType
            .GetMembers()
            .Where(m => m is IPropertySymbol or IFieldSymbol)
            .Where(m => HasAttribute(m, KeyAttributeMetadataName))
            .ToList();

        count = keyMembers.Count;
        if (count != 1)
            return KeyMemberValidationResult.InvalidCount;

        keyMember = keyMembers[0];
        if (keyMember.IsStatic)
            return KeyMemberValidationResult.InvalidMember;

        switch (keyMember)
        {
            case IPropertySymbol p:
                if (
                    p.GetMethod is null
                    || !compilation.IsSymbolAccessibleWithin(p, sessionType)
                    || !compilation.IsSymbolAccessibleWithin(p.GetMethod, sessionType)
                )
                    return KeyMemberValidationResult.InvalidMember;
                keyType = p.Type;
                break;

            case IFieldSymbol f:
                if (!compilation.IsSymbolAccessibleWithin(f, sessionType))
                    return KeyMemberValidationResult.InvalidMember;
                keyType = f.Type;
                break;

            default:
                return KeyMemberValidationResult.InvalidMember;
        }

        if (
            keyType.NullableAnnotation == NullableAnnotation.Annotated
            || keyType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }
        )
        {
            return KeyMemberValidationResult.InvalidMember;
        }

        return KeyMemberValidationResult.Valid;
    }

    private static bool HasAttribute(ISymbol symbol, string metadataName) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == metadataName);

    private static bool HasVersionTolerantMemoryPackable(INamedTypeSymbol type)
    {
        var attribute = type.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == MemoryPackableAttributeMetadataName);
        if (attribute is null)
            return false;
        if (attribute.ConstructorArguments.Length < 1)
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

    private static string ToLiteral(string value) => SyntaxFactory.Literal(value).ToString();

    private static DiagnosticData CreateDiagnostic(DiagnosticKind kind, Location? location, params string[] args) =>
        new(kind, DiagnosticLocation.From(location), new EquatableArray<string>(args));

    private static DiagnosticDescriptor GetDescriptor(DiagnosticKind kind) =>
        kind switch
        {
            DiagnosticKind.MissingVersionTolerantMemoryPackable => Diagnostics.MissingVersionTolerantMemoryPackable,
            DiagnosticKind.InvalidPlayerDataKeyCount => Diagnostics.InvalidPlayerDataKeyCount,
            DiagnosticKind.MissingDefaultFactory => Diagnostics.MissingDefaultFactory,
            DiagnosticKind.DuplicateDocumentKey => Diagnostics.DuplicateDocumentKey,
            DiagnosticKind.InvalidPropertyNameIdentifier => Diagnostics.InvalidPropertyNameIdentifier,
            DiagnosticKind.DuplicatePropertyName => Diagnostics.DuplicatePropertyName,
            DiagnosticKind.ReservedPropertyName => Diagnostics.ReservedPropertyName,
            DiagnosticKind.InvalidEntityType => Diagnostics.InvalidEntityType,
            DiagnosticKind.SessionClassNotPartial => Diagnostics.SessionClassNotPartial,
            DiagnosticKind.SessionClassNestedOrGeneric => Diagnostics.SessionClassNestedOrGeneric,
            DiagnosticKind.InvalidPlayerDataKeyMember => Diagnostics.InvalidPlayerDataKeyMember,
            DiagnosticKind.EmptyDocumentKey => Diagnostics.EmptyDocumentKey,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    private enum KeyMemberValidationResult
    {
        Valid,
        InvalidCount,
        InvalidMember,
    }

    private enum DiagnosticKind
    {
        MissingVersionTolerantMemoryPackable,
        InvalidPlayerDataKeyCount,
        MissingDefaultFactory,
        DuplicateDocumentKey,
        InvalidPropertyNameIdentifier,
        DuplicatePropertyName,
        ReservedPropertyName,
        InvalidEntityType,
        SessionClassNotPartial,
        SessionClassNestedOrGeneric,
        InvalidPlayerDataKeyMember,
        EmptyDocumentKey,
    }

    private readonly record struct DiagnosticLocation(string FilePath, TextSpan TextSpan, LinePositionSpan LineSpan)
    {
        public static DiagnosticLocation? From(Location? location)
        {
            if (location is null || !location.IsInSource)
                return null;
            var lineSpan = location.GetLineSpan();
            return new DiagnosticLocation(lineSpan.Path ?? string.Empty, location.SourceSpan, lineSpan.Span);
        }

        public Location ToLocation() => Location.Create(FilePath, TextSpan, LineSpan);
    }

    private readonly record struct DiagnosticData(
        DiagnosticKind Kind,
        DiagnosticLocation? Location,
        EquatableArray<string> Args
    );

    private sealed record DocumentModel(
        string PropertyName,
        string EntityTypeFullyQualified,
        string StorageKey,
        bool IsCollection,
        string? KeyTypeFullyQualified,
        string? KeyMemberName,
        string? DefaultFactoryExpression
    )
    {
        public static DocumentModel Single(
            string propertyName,
            string entityTypeFullyQualified,
            string storageKey,
            string defaultFactoryExpression
        ) =>
            new(
                propertyName,
                entityTypeFullyQualified,
                storageKey,
                IsCollection: false,
                KeyTypeFullyQualified: null,
                KeyMemberName: null,
                defaultFactoryExpression
            );

        public static DocumentModel Collection(
            string propertyName,
            string entityTypeFullyQualified,
            string keyTypeFullyQualified,
            string keyMemberName,
            string storageKey
        ) =>
            new(
                propertyName,
                entityTypeFullyQualified,
                storageKey,
                IsCollection: true,
                keyTypeFullyQualified,
                keyMemberName,
                DefaultFactoryExpression: null
            );
    }

    private sealed record SessionModel(
        bool ShouldEmit,
        string HintName,
        string? Namespace,
        string SessionName,
        string AccessibilityKeyword,
        bool AutoCommitOnDispose,
        bool UseShortNames,
        EquatableArray<DocumentModel> Documents,
        EquatableArray<DiagnosticData> Diagnostics
    )
    {
        public static SessionModel Invalid(EquatableArray<DiagnosticData> diagnostics) =>
            new(
                ShouldEmit: false,
                HintName: string.Empty,
                Namespace: null,
                SessionName: string.Empty,
                AccessibilityKeyword: string.Empty,
                AutoCommitOnDispose: false,
                UseShortNames: true,
                Documents: default,
                Diagnostics: diagnostics
            );
    }

    private readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T>
        where T : IEquatable<T>
    {
        private readonly T[]? _array;

        public EquatableArray(T[]? array) => _array = array;

        public int Length => _array?.Length ?? 0;

        public T this[int index] => (_array ?? Array.Empty<T>())[index];

        public bool Equals(EquatableArray<T> other)
        {
            var left = _array ?? Array.Empty<T>();
            var right = other._array ?? Array.Empty<T>();
            if (ReferenceEquals(left, right))
                return true;
            if (left.Length != right.Length)
                return false;
            for (var i = 0; i < left.Length; i++)
            {
                if (!left[i].Equals(right[i]))
                    return false;
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            var array = _array ?? Array.Empty<T>();
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < array.Length; i++)
                    hash = hash * 31 + array[i].GetHashCode();
                return hash;
            }
        }

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(_array ?? Array.Empty<T>())).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
