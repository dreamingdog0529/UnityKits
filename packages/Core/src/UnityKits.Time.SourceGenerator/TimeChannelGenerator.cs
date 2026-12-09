using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace UnityKits.Time.SourceGenerator;

[Generator]
public sealed class TimeChannelGenerator : IIncrementalGenerator
{
    private const string TimeChannelsAttributeMetadataName = "UnityKits.Time.TimeChannelsAttribute";
    private const string TimeChannelMetadataName = "UnityKits.Time.TimeChannel";
    private const string TimeChannelSetMetadataName = "UnityKits.Time.ITimeChannelSet";
    private const string ChannelTypeSuffix = "Channel";
    private const int SpacesPerIndentLevel = 4;
    private const int HashSeed = 17;
    private const int HashMultiplier = 397;

    private static readonly HashSet<string> _fallbackReservedTimeChannelMembers = new(StringComparer.Ordinal)
    {
        "Name",
        "Path",
        "Parent",
        "Children",
        "Scale",
        "EffectiveScale",
        "IsPaused",
        "IsEffectivelyPaused",
        "DeltaTime",
        "ElapsedTime",
        "Elapsed",
        "ScaleChanged",
        "EffectiveScaleChanged",
        "IsPausedChanged",
        "IsEffectivelyPausedChanged",
        "Pause",
        "Resume",
        "Reset",
        "ResetElapsed",
        "PauseScope",
        "ScaleScope",
        "DelayAsync",
        "InitializeChildren",
        "Equals",
        "GetHashCode",
        "GetType",
        "ToString",
        "MemberwiseClone",
        "Finalize",
    };

    private static readonly HashSet<string> _objectMemberNames = new(StringComparer.Ordinal)
    {
        "Equals",
        "GetHashCode",
        "GetType",
        "ToString",
        "MemberwiseClone",
        "Finalize",
    };

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var models = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                TimeChannelsAttributeMetadataName,
                predicate: static (node, _) => node is TypeDeclarationSyntax,
                transform: static (ctx, cancellationToken) => ExtractModel(ctx, cancellationToken)
            )
            .Where(static result => result is not null);

        context.RegisterSourceOutput(models, static (spc, result) => Emit(spc, result!));
    }

    private static GenerationResult? ExtractModel(
        GeneratorAttributeSyntaxContext context,
        CancellationToken cancellationToken
    )
    {
        var rootType = (INamedTypeSymbol)context.TargetSymbol;
        if (!IsPrimaryAttributeTarget(context, rootType, cancellationToken))
        {
            return null;
        }

        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        var hasError = false;

        var containers = new List<INamedTypeSymbol>();
        for (var container = rootType.ContainingType; container is not null; container = container.ContainingType)
        {
            containers.Insert(0, container);
        }

        foreach (var container in containers)
        {
            if (!IsPartial(container, cancellationToken))
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.RootNotPartial,
                        LocationInfo.FromSymbol(container),
                        container.Name
                    )
                );
                hasError = true;
            }

            if (HasInvalidContainingType(container, cancellationToken))
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.RootInvalidShape,
                        LocationInfo.FromSymbol(container),
                        container.Name
                    )
                );
                hasError = true;
            }
        }

        if (!IsPartial(rootType, cancellationToken))
        {
            diagnostics.Add(
                DiagnosticInfo.Create(Diagnostics.RootNotPartial, LocationInfo.FromSymbol(rootType), rootType.Name)
            );
            hasError = true;
        }

        if (HasInvalidRootShape(rootType, context.SemanticModel.Compilation, cancellationToken))
        {
            diagnostics.Add(
                DiagnosticInfo.Create(Diagnostics.RootInvalidShape, LocationInfo.FromSymbol(rootType), rootType.Name)
            );
            hasError = true;
        }

        var timeChannelSymbol = context.SemanticModel.Compilation.GetTypeByMetadataName(TimeChannelMetadataName);
        var reservedTimeChannelMembers = CollectReservedTimeChannelMembers(timeChannelSymbol, rootType);

        var rootChildren = ExtractChildren(
            parentType: rootType,
            rootTypeName: rootType.Name,
            parentPath: null,
            isRoot: true,
            timeChannelSymbol: timeChannelSymbol,
            reservedTimeChannelMembers: reservedTimeChannelMembers,
            diagnostics: diagnostics,
            hasError: ref hasError,
            cancellationToken: cancellationToken
        );

        if (!hasError && rootChildren.Length == 0)
        {
            diagnostics.Add(
                DiagnosticInfo.Create(Diagnostics.EmptyChannelRoot, LocationInfo.FromSymbol(rootType), rootType.Name)
            );
        }

        if (hasError)
        {
            return new GenerationResult(null, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
        }

        var containerModels = ImmutableArray.CreateBuilder<ContainingTypeModel>(containers.Count);
        foreach (var container in containers)
        {
            containerModels.Add(
                new ContainingTypeModel(
                    Accessibility(container),
                    container.IsStatic,
                    container.IsReadOnly,
                    container.IsRefLikeType,
                    TypeKeyword(container),
                    FormatTypeName(container)
                )
            );
        }

        var namespaceName = FormatNamespace(rootType.ContainingNamespace);
        var hintName = BuildHintName(rootType.ContainingNamespace, containers, rootType);

        var rootModel = new RootChannelModel(
            hintName: hintName,
            namespaceName: namespaceName,
            containers: new EquatableArray<ContainingTypeModel>(containerModels.ToImmutable()),
            accessibility: Accessibility(rootType),
            name: rootType.Name,
            children: new EquatableArray<ChannelNodeModel>(rootChildren)
        );

        return new GenerationResult(rootModel, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutable()));
    }

    private static ImmutableArray<ChannelNodeModel> ExtractChildren(
        INamedTypeSymbol parentType,
        string rootTypeName,
        string? parentPath,
        bool isRoot,
        INamedTypeSymbol? timeChannelSymbol,
        HashSet<string> reservedTimeChannelMembers,
        ImmutableArray<DiagnosticInfo>.Builder diagnostics,
        ref bool hasError,
        CancellationToken cancellationToken
    )
    {
        var nestedTypes = parentType.GetTypeMembers();
        if (nestedTypes.Length == 0)
        {
            return ImmutableArray<ChannelNodeModel>.Empty;
        }

        var result = ImmutableArray.CreateBuilder<ChannelNodeModel>(nestedTypes.Length);
        var siblingPropertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var nested in nestedTypes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var nodeValid = true;

            if (nested.TypeKind != TypeKind.Class || nested.IsRecord)
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.NestedInvalidShape,
                        LocationInfo.FromSymbol(nested),
                        nested.Name,
                        rootTypeName
                    )
                );
                hasError = true;
                continue;
            }

            if (!IsPartial(nested, cancellationToken))
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.NestedNotPartial,
                        LocationInfo.FromSymbol(nested),
                        nested.Name,
                        rootTypeName
                    )
                );
                hasError = true;
                nodeValid = false;
            }

            if (HasInvalidNestedShape(nested, isTopLevel: isRoot, timeChannelSymbol: timeChannelSymbol))
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.NestedInvalidShape,
                        LocationInfo.FromSymbol(nested),
                        nested.Name,
                        rootTypeName
                    )
                );
                hasError = true;
                nodeValid = false;
            }

            if (
                !nested.Name.EndsWith(ChannelTypeSuffix, StringComparison.Ordinal)
                || nested.Name.Length <= ChannelTypeSuffix.Length
            )
            {
                diagnostics.Add(
                    DiagnosticInfo.Create(
                        Diagnostics.NestedNameMissingChannelSuffix,
                        LocationInfo.FromSymbol(nested),
                        nested.Name,
                        rootTypeName
                    )
                );
                hasError = true;
                nodeValid = false;
            }

            string? propertyName = null;
            if (
                nested.Name.EndsWith(ChannelTypeSuffix, StringComparison.Ordinal)
                && nested.Name.Length > ChannelTypeSuffix.Length
            )
            {
                propertyName = nested.Name.Substring(0, nested.Name.Length - ChannelTypeSuffix.Length);

                if (
                    HasMemberNameCollision(parentType, propertyName, isRoot, reservedTimeChannelMembers)
                    || !siblingPropertyNames.Add(propertyName)
                )
                {
                    diagnostics.Add(
                        DiagnosticInfo.Create(
                            Diagnostics.MemberNameCollision,
                            LocationInfo.FromSymbol(nested),
                            propertyName,
                            parentType.Name
                        )
                    );
                    hasError = true;
                    nodeValid = false;
                }
            }

            var path = propertyName is null
                ? (parentPath ?? nested.Name)
                : (parentPath is null ? propertyName : parentPath + "." + propertyName);

            var children = ExtractChildren(
                parentType: nested,
                rootTypeName: rootTypeName,
                parentPath: path,
                isRoot: false,
                timeChannelSymbol: timeChannelSymbol,
                reservedTimeChannelMembers: reservedTimeChannelMembers,
                diagnostics: diagnostics,
                hasError: ref hasError,
                cancellationToken: cancellationToken
            );

            if (nodeValid && propertyName is not null)
            {
                var hasExplicitBase =
                    nested.BaseType is not null && IsTimeChannelType(nested.BaseType, timeChannelSymbol);
                result.Add(
                    new ChannelNodeModel(
                        accessibility: Accessibility(nested),
                        typeName: nested.Name,
                        propertyName: propertyName,
                        path: path,
                        hasExplicitTimeChannelBase: hasExplicitBase,
                        children: new EquatableArray<ChannelNodeModel>(children)
                    )
                );
            }
        }

        return result.ToImmutable();
    }

    private static bool IsPrimaryAttributeTarget(
        GeneratorAttributeSyntaxContext context,
        INamedTypeSymbol rootType,
        CancellationToken cancellationToken
    )
    {
        SyntaxNode? firstTarget = null;
        foreach (var attribute in rootType.GetAttributes())
        {
            if (
                attribute.AttributeClass is null
                || attribute.AttributeClass.ToDisplayString() != TimeChannelsAttributeMetadataName
            )
            {
                continue;
            }

            var syntax = attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken);
            var typeDecl = syntax?.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            if (typeDecl is null)
            {
                continue;
            }

            if (firstTarget is null || CompareSyntaxNodes(typeDecl, firstTarget) < 0)
            {
                firstTarget = typeDecl;
            }
        }

        if (firstTarget is null)
        {
            return true;
        }

        return firstTarget.SyntaxTree == context.TargetNode.SyntaxTree && firstTarget.Span == context.TargetNode.Span;
    }

    private static int CompareSyntaxNodes(SyntaxNode left, SyntaxNode right)
    {
        var pathCompare = StringComparer.Ordinal.Compare(left.SyntaxTree.FilePath, right.SyntaxTree.FilePath);
        if (pathCompare != 0)
        {
            return pathCompare;
        }

        return left.SpanStart.CompareTo(right.SpanStart);
    }

    private static bool HasInvalidContainingType(INamedTypeSymbol container, CancellationToken cancellationToken)
    {
        if (container.TypeKind != TypeKind.Class && container.TypeKind != TypeKind.Struct)
        {
            return true;
        }

        if (container.IsRefLikeType || IsFileLocal(container, cancellationToken))
        {
            return true;
        }

        return false;
    }

    private static bool HasInvalidRootShape(
        INamedTypeSymbol rootType,
        Compilation compilation,
        CancellationToken cancellationToken
    )
    {
        if (
            rootType.TypeKind != TypeKind.Class
            || rootType.IsRecord
            || rootType.IsStatic
            || rootType.IsAbstract
            || rootType.Arity > 0
            || IsFileLocal(rootType, cancellationToken)
        )
        {
            return true;
        }

        foreach (var ctor in rootType.InstanceConstructors)
        {
            if (!ctor.IsImplicitlyDeclared && ctor.Parameters.Length == 0)
            {
                return true;
            }
        }

        if (
            rootType.BaseType is not null
            && rootType.BaseType.SpecialType != SpecialType.System_Object
            && !HasAccessibleParameterlessConstructor(rootType.BaseType, rootType, compilation)
        )
        {
            return true;
        }

        return false;
    }

    private static bool HasAccessibleParameterlessConstructor(
        INamedTypeSymbol baseType,
        INamedTypeSymbol derivedType,
        Compilation compilation
    )
    {
        foreach (var ctor in baseType.InstanceConstructors)
        {
            if (ctor.Parameters.Length == 0 && compilation.IsSymbolAccessibleWithin(ctor, derivedType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasInvalidNestedShape(
        INamedTypeSymbol nested,
        bool isTopLevel,
        INamedTypeSymbol? timeChannelSymbol
    )
    {
        if (nested.IsStatic || nested.IsAbstract || nested.Arity > 0)
        {
            return true;
        }

        if (
            nested.BaseType is not null
            && nested.BaseType.SpecialType != SpecialType.System_Object
            && !IsTimeChannelType(nested.BaseType, timeChannelSymbol)
        )
        {
            return true;
        }

        foreach (var ctor in nested.InstanceConstructors)
        {
            if (ctor.IsImplicitlyDeclared)
            {
                continue;
            }

            if (isTopLevel && ctor.Parameters.Length == 0)
            {
                return true;
            }

            if (
                !isTopLevel
                && ctor.Parameters.Length == 1
                && IsTimeChannelType(ctor.Parameters[0].Type, timeChannelSymbol)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTimeChannelType(ITypeSymbol type, INamedTypeSymbol? timeChannelSymbol) =>
        timeChannelSymbol is not null
            ? SymbolEqualityComparer.Default.Equals(type, timeChannelSymbol)
            : type.ToDisplayString() == TimeChannelMetadataName;

    private static bool IsFileLocal(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        foreach (var syntax in type.DeclaringSyntaxReferences)
        {
            if (syntax.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration)
            {
                foreach (var modifier in declaration.Modifiers)
                {
                    if (string.Equals(modifier.ValueText, "file", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static HashSet<string> CollectReservedTimeChannelMembers(
        INamedTypeSymbol? timeChannelSymbol,
        INamedTypeSymbol rootType
    )
    {
        if (timeChannelSymbol is null)
        {
            return _fallbackReservedTimeChannelMembers;
        }

        var reserved = new HashSet<string>(_objectMemberNames, StringComparer.Ordinal);
        var isSameAssembly = SymbolEqualityComparer.Default.Equals(
            timeChannelSymbol.ContainingAssembly,
            rootType.ContainingAssembly
        );

        foreach (var member in timeChannelSymbol.GetMembers())
        {
            if (member.IsImplicitlyDeclared)
            {
                continue;
            }

            var isAccessible = member.DeclaredAccessibility switch
            {
                Microsoft.CodeAnalysis.Accessibility.Public => true,
                Microsoft.CodeAnalysis.Accessibility.Protected => true,
                Microsoft.CodeAnalysis.Accessibility.ProtectedOrInternal => true,
                Microsoft.CodeAnalysis.Accessibility.Internal => isSameAssembly,
                Microsoft.CodeAnalysis.Accessibility.ProtectedAndInternal => isSameAssembly,
                _ => false,
            };

            if (!isAccessible)
            {
                continue;
            }

            if (member is IMethodSymbol method && method.MethodKind != MethodKind.Ordinary)
            {
                continue;
            }

            reserved.Add(member.Name);
        }

        return reserved;
    }

    private static bool HasMemberNameCollision(
        INamedTypeSymbol parentType,
        string propertyName,
        bool isRoot,
        HashSet<string> reservedTimeChannelMembers
    )
    {
        if (string.Equals(parentType.Name, propertyName, StringComparison.Ordinal))
        {
            return true;
        }

        if (isRoot)
        {
            if (_objectMemberNames.Contains(propertyName))
            {
                return true;
            }

            for (
                var baseType = parentType.BaseType;
                baseType is not null && baseType.SpecialType != SpecialType.System_Object;
                baseType = baseType.BaseType
            )
            {
                if (HasAccessibleMemberNamed(baseType, propertyName, parentType))
                {
                    return true;
                }
            }
        }
        else if (reservedTimeChannelMembers.Contains(propertyName))
        {
            return true;
        }

        foreach (var member in parentType.GetMembers(propertyName))
        {
            if (!member.IsImplicitlyDeclared)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAccessibleMemberNamed(INamedTypeSymbol type, string name, INamedTypeSymbol accessingType)
    {
        var isSameAssembly = SymbolEqualityComparer.Default.Equals(
            type.ContainingAssembly,
            accessingType.ContainingAssembly
        );

        foreach (var member in type.GetMembers(name))
        {
            if (member.IsImplicitlyDeclared)
            {
                continue;
            }

            var isAccessible = member.DeclaredAccessibility switch
            {
                Microsoft.CodeAnalysis.Accessibility.Public => true,
                Microsoft.CodeAnalysis.Accessibility.Protected => true,
                Microsoft.CodeAnalysis.Accessibility.ProtectedOrInternal => true,
                Microsoft.CodeAnalysis.Accessibility.Internal => isSameAssembly,
                Microsoft.CodeAnalysis.Accessibility.ProtectedAndInternal => isSameAssembly,
                _ => false,
            };

            if (isAccessible)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        foreach (var syntax in type.DeclaringSyntaxReferences)
        {
            if (
                syntax.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static void Emit(SourceProductionContext context, GenerationResult result)
    {
        foreach (var diagnostic in result.Diagnostics.AsImmutableArray())
        {
            context.ReportDiagnostic(diagnostic.ToDiagnostic());
        }

        if (result.Root is null)
        {
            return;
        }

        var source = BuildSource(result.Root);
        context.AddSource(result.Root.HintName, SourceText.From(source, Encoding.UTF8));
    }

    private static string BuildSource(RootChannelModel root)
    {
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");

        var hasNamespace = root.NamespaceName.Length > 0;
        if (hasNamespace)
        {
            builder.AppendLine($"namespace {root.NamespaceName}");
            builder.AppendLine("{");
        }

        var indent = hasNamespace ? 1 : 0;
        var containers = root.Containers.AsImmutableArray();
        foreach (var container in containers)
        {
            var staticModifier = container.IsStatic ? "static " : string.Empty;
            var readonlyModifier = container.IsReadOnly ? "readonly " : string.Empty;
            var refModifier = container.IsRefLikeType ? "ref " : string.Empty;
            AppendLine(
                builder,
                indent,
                $"{container.Accessibility} {staticModifier}{readonlyModifier}{refModifier}partial {container.Keyword} {container.FormattedName}"
            );
            AppendLine(builder, indent, "{");
            indent++;
        }

        EmitRoot(builder, root, indent);

        for (var i = 0; i < containers.Length; i++)
        {
            indent--;
            AppendLine(builder, indent, "}");
        }

        if (hasNamespace)
        {
            builder.AppendLine("}");
        }

        return builder.ToString();
    }

    private static void EmitRoot(StringBuilder builder, RootChannelModel root, int indent)
    {
        var escapedRootName = EscapeIdentifier(root.Name);
        AppendLine(
            builder,
            indent,
            $"{root.Accessibility} partial class {escapedRootName} : global::{TimeChannelSetMetadataName}"
        );
        AppendLine(builder, indent, "{");

        var children = root.Children.AsImmutableArray();
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i];
            AppendLine(
                builder,
                indent + 1,
                $"{child.Accessibility} {EscapeIdentifier(child.TypeName)} {EscapeIdentifier(child.PropertyName)} {{ get; }}"
            );
        }

        if (children.Length > 0)
        {
            builder.AppendLine();
        }

        AppendLine(builder, indent + 1, $"public {escapedRootName}()");
        AppendLine(builder, indent + 1, "{");
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i];
            AppendLine(
                builder,
                indent + 2,
                $"{EscapeIdentifier(child.PropertyName)} = new {EscapeIdentifier(child.TypeName)}();"
            );
        }

        AppendLine(builder, indent + 1, "}");
        builder.AppendLine();

        AppendLine(
            builder,
            indent + 1,
            $"global::{TimeChannelMetadataName}[] global::{TimeChannelSetMetadataName}.GetRootChannels()"
        );
        AppendLine(builder, indent + 1, "{");
        if (children.Length == 0)
        {
            AppendLine(builder, indent + 2, $"return global::System.Array.Empty<global::{TimeChannelMetadataName}>();");
        }
        else
        {
            var list = string.Join(", ", children.Select(c => EscapeIdentifier(c.PropertyName)));
            AppendLine(builder, indent + 2, $"return new global::{TimeChannelMetadataName}[] {{ {list} }};");
        }

        AppendLine(builder, indent + 1, "}");

        for (var i = 0; i < children.Length; i++)
        {
            builder.AppendLine();
            EmitChannel(builder, children[i], indent + 1, isTopLevel: true);
        }

        AppendLine(builder, indent, "}");
    }

    private static void EmitChannel(StringBuilder builder, ChannelNodeModel node, int indent, bool isTopLevel)
    {
        var escapedTypeName = EscapeIdentifier(node.TypeName);
        var baseClause = node.HasExplicitTimeChannelBase ? string.Empty : $" : global::{TimeChannelMetadataName}";
        AppendLine(builder, indent, $"{node.Accessibility} partial class {escapedTypeName}{baseClause}");
        AppendLine(builder, indent, "{");

        var children = node.Children.AsImmutableArray();
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i];
            AppendLine(
                builder,
                indent + 1,
                $"{child.Accessibility} {EscapeIdentifier(child.TypeName)} {EscapeIdentifier(child.PropertyName)} {{ get; }}"
            );
        }

        if (children.Length > 0)
        {
            builder.AppendLine();
        }

        var nameLiteral = SymbolDisplay.FormatLiteral(node.PropertyName, quote: true);
        var pathLiteral = SymbolDisplay.FormatLiteral(node.Path, quote: true);

        if (isTopLevel)
        {
            AppendLine(builder, indent + 1, $"internal {escapedTypeName}()");
            AppendLine(builder, indent + 2, $": base({nameLiteral}, {pathLiteral}, null)");
        }
        else
        {
            AppendLine(builder, indent + 1, $"internal {escapedTypeName}(global::{TimeChannelMetadataName} parent)");
            AppendLine(builder, indent + 2, $": base({nameLiteral}, {pathLiteral}, parent)");
        }

        AppendLine(builder, indent + 1, "{");
        if (children.Length > 0)
        {
            for (var i = 0; i < children.Length; i++)
            {
                var child = children[i];
                AppendLine(
                    builder,
                    indent + 2,
                    $"{EscapeIdentifier(child.PropertyName)} = new {EscapeIdentifier(child.TypeName)}(this);"
                );
            }

            var list = string.Join(", ", children.Select(c => EscapeIdentifier(c.PropertyName)));
            AppendLine(
                builder,
                indent + 2,
                $"InitializeChildren(new global::{TimeChannelMetadataName}[] {{ {list} }});"
            );
        }

        AppendLine(builder, indent + 1, "}");

        for (var i = 0; i < children.Length; i++)
        {
            builder.AppendLine();
            EmitChannel(builder, children[i], indent + 1, isTopLevel: false);
        }

        AppendLine(builder, indent, "}");
    }

    private static string Accessibility(INamedTypeSymbol type) =>
        type.DeclaredAccessibility switch
        {
            Microsoft.CodeAnalysis.Accessibility.Public => "public",
            Microsoft.CodeAnalysis.Accessibility.Internal => "internal",
            Microsoft.CodeAnalysis.Accessibility.Protected => "protected",
            Microsoft.CodeAnalysis.Accessibility.Private => "private",
            Microsoft.CodeAnalysis.Accessibility.ProtectedOrInternal => "protected internal",
            Microsoft.CodeAnalysis.Accessibility.ProtectedAndInternal => "private protected",
            _ => "public",
        };

    private static string TypeKeyword(INamedTypeSymbol type)
    {
        if (type.IsRecord)
        {
            return type.TypeKind == TypeKind.Struct ? "record struct" : "record";
        }

        return type.TypeKind == TypeKind.Struct ? "struct" : "class";
    }

    private static string EscapeIdentifier(string identifier) =>
        SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;

    private static string FormatNamespace(INamespaceSymbol namespaceSymbol)
    {
        if (namespaceSymbol.IsGlobalNamespace)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        for (
            var current = namespaceSymbol;
            current is not null && !current.IsGlobalNamespace;
            current = current.ContainingNamespace
        )
        {
            parts.Add(EscapeIdentifier(current.Name));
        }

        parts.Reverse();
        return string.Join(".", parts);
    }

    private static string BuildHintName(
        INamespaceSymbol namespaceSymbol,
        List<INamedTypeSymbol> containers,
        INamedTypeSymbol rootType
    )
    {
        var parts = new List<string>();
        if (!namespaceSymbol.IsGlobalNamespace)
        {
            var nsParts = new List<string>();
            for (
                var current = namespaceSymbol;
                current is not null && !current.IsGlobalNamespace;
                current = current.ContainingNamespace
            )
            {
                nsParts.Add(SanitizeHintNameSegment(current.Name));
            }

            nsParts.Reverse();
            parts.AddRange(nsParts);
        }

        foreach (var container in containers)
        {
            parts.Add(FormatHintNameTypeSegment(container));
        }

        parts.Add(FormatHintNameTypeSegment(rootType));
        return string.Join(".", parts) + ".TimeChannels.g.cs";
    }

    private static string FormatHintNameTypeSegment(INamedTypeSymbol type)
    {
        var sanitized = SanitizeHintNameSegment(type.Name);
        return type.TypeParameters.Length > 0 ? $"{sanitized}_{type.TypeParameters.Length}" : sanitized;
    }

    private static string SanitizeHintNameSegment(string segment)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < segment.Length; i++)
        {
            var c = segment[i];
            var isInvalid =
                c == '<'
                || c == '>'
                || c == ','
                || c == ' '
                || c == ':'
                || c == '/'
                || c == '\\'
                || c == '*'
                || c == '?'
                || c == '"'
                || c == '|'
                || char.IsWhiteSpace(c);

            if (isInvalid)
            {
                if (sb is null)
                {
                    sb = new StringBuilder(segment.Length);
                    sb.Append(segment, 0, i);
                }

                sb.Append('_');
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb is null ? segment : sb.ToString();
    }

    private static string FormatTypeName(INamedTypeSymbol type)
    {
        var escapedName = EscapeIdentifier(type.Name);
        if (type.TypeParameters.Length == 0)
        {
            return escapedName;
        }

        return $"{escapedName}<{string.Join(", ", type.TypeParameters.Select(p => EscapeIdentifier(p.Name)))}>";
    }

    private static void AppendLine(StringBuilder builder, int indent, string text) =>
        builder.Append(' ', indent * SpacesPerIndentLevel).AppendLine(text);

    private sealed class GenerationResult : IEquatable<GenerationResult>
    {
        public GenerationResult(RootChannelModel? root, EquatableArray<DiagnosticInfo> diagnostics)
        {
            Root = root;
            Diagnostics = diagnostics;
        }

        public RootChannelModel? Root { get; }

        public EquatableArray<DiagnosticInfo> Diagnostics { get; }

        public bool Equals(GenerationResult? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null)
            {
                return false;
            }

            return Equals(Root, other.Root) && Diagnostics.Equals(other.Diagnostics);
        }

        public override bool Equals(object? obj) => obj is GenerationResult other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Root is not null ? Root.GetHashCode() : 0;
                hash = (hash * HashMultiplier) ^ Diagnostics.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class RootChannelModel : IEquatable<RootChannelModel>
    {
        public RootChannelModel(
            string hintName,
            string namespaceName,
            EquatableArray<ContainingTypeModel> containers,
            string accessibility,
            string name,
            EquatableArray<ChannelNodeModel> children
        )
        {
            HintName = hintName;
            NamespaceName = namespaceName;
            Containers = containers;
            Accessibility = accessibility;
            Name = name;
            Children = children;
        }

        public string HintName { get; }

        public string NamespaceName { get; }

        public EquatableArray<ContainingTypeModel> Containers { get; }

        public string Accessibility { get; }

        public string Name { get; }

        public EquatableArray<ChannelNodeModel> Children { get; }

        public bool Equals(RootChannelModel? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null)
            {
                return false;
            }

            return string.Equals(HintName, other.HintName, StringComparison.Ordinal)
                && string.Equals(NamespaceName, other.NamespaceName, StringComparison.Ordinal)
                && Containers.Equals(other.Containers)
                && string.Equals(Accessibility, other.Accessibility, StringComparison.Ordinal)
                && string.Equals(Name, other.Name, StringComparison.Ordinal)
                && Children.Equals(other.Children);
        }

        public override bool Equals(object? obj) => obj is RootChannelModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(HintName);
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(NamespaceName);
                hash = (hash * HashMultiplier) ^ Containers.GetHashCode();
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(Accessibility);
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(Name);
                hash = (hash * HashMultiplier) ^ Children.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class ChannelNodeModel : IEquatable<ChannelNodeModel>
    {
        public ChannelNodeModel(
            string accessibility,
            string typeName,
            string propertyName,
            string path,
            bool hasExplicitTimeChannelBase,
            EquatableArray<ChannelNodeModel> children
        )
        {
            Accessibility = accessibility;
            TypeName = typeName;
            PropertyName = propertyName;
            Path = path;
            HasExplicitTimeChannelBase = hasExplicitTimeChannelBase;
            Children = children;
        }

        public string Accessibility { get; }

        public string TypeName { get; }

        public string PropertyName { get; }

        public string Path { get; }

        public bool HasExplicitTimeChannelBase { get; }

        public EquatableArray<ChannelNodeModel> Children { get; }

        public bool Equals(ChannelNodeModel? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null)
            {
                return false;
            }

            return string.Equals(Accessibility, other.Accessibility, StringComparison.Ordinal)
                && string.Equals(TypeName, other.TypeName, StringComparison.Ordinal)
                && string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal)
                && string.Equals(Path, other.Path, StringComparison.Ordinal)
                && HasExplicitTimeChannelBase == other.HasExplicitTimeChannelBase
                && Children.Equals(other.Children);
        }

        public override bool Equals(object? obj) => obj is ChannelNodeModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(Accessibility);
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(TypeName);
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(PropertyName);
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(Path);
                hash = (hash * HashMultiplier) ^ HasExplicitTimeChannelBase.GetHashCode();
                hash = (hash * HashMultiplier) ^ Children.GetHashCode();
                return hash;
            }
        }
    }

    private readonly struct ContainingTypeModel : IEquatable<ContainingTypeModel>
    {
        public ContainingTypeModel(
            string accessibility,
            bool isStatic,
            bool isReadOnly,
            bool isRefLikeType,
            string keyword,
            string formattedName
        )
        {
            Accessibility = accessibility;
            IsStatic = isStatic;
            IsReadOnly = isReadOnly;
            IsRefLikeType = isRefLikeType;
            Keyword = keyword;
            FormattedName = formattedName;
        }

        public string Accessibility { get; }

        public bool IsStatic { get; }

        public bool IsReadOnly { get; }

        public bool IsRefLikeType { get; }

        public string Keyword { get; }

        public string FormattedName { get; }

        public bool Equals(ContainingTypeModel other) =>
            string.Equals(Accessibility, other.Accessibility, StringComparison.Ordinal)
            && IsStatic == other.IsStatic
            && IsReadOnly == other.IsReadOnly
            && IsRefLikeType == other.IsRefLikeType
            && string.Equals(Keyword, other.Keyword, StringComparison.Ordinal)
            && string.Equals(FormattedName, other.FormattedName, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ContainingTypeModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(Accessibility);
                hash = (hash * HashMultiplier) ^ IsStatic.GetHashCode();
                hash = (hash * HashMultiplier) ^ IsReadOnly.GetHashCode();
                hash = (hash * HashMultiplier) ^ IsRefLikeType.GetHashCode();
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(Keyword);
                hash = (hash * HashMultiplier) ^ StringComparer.Ordinal.GetHashCode(FormattedName);
                return hash;
            }
        }
    }

    private readonly struct LocationInfo : IEquatable<LocationInfo>
    {
        private readonly string _filePath;
        private readonly TextSpan _textSpan;
        private readonly LinePositionSpan _lineSpan;

        private LocationInfo(string filePath, TextSpan textSpan, LinePositionSpan lineSpan)
        {
            _filePath = filePath;
            _textSpan = textSpan;
            _lineSpan = lineSpan;
        }

        public static LocationInfo? FromSymbol(ISymbol symbol)
        {
            var location = symbol.Locations.FirstOrDefault();
            if (location is null || !location.IsInSource)
            {
                return null;
            }

            var mapped = location.GetLineSpan();
            return new LocationInfo(mapped.Path, location.SourceSpan, mapped.Span);
        }

        public Location ToLocation() => Location.Create(_filePath, _textSpan, _lineSpan);

        public bool Equals(LocationInfo other) =>
            string.Equals(_filePath, other._filePath, StringComparison.Ordinal)
            && _textSpan.Equals(other._textSpan)
            && _lineSpan.Equals(other._lineSpan);

        public override bool Equals(object? obj) => obj is LocationInfo other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = _filePath is not null ? StringComparer.Ordinal.GetHashCode(_filePath) : 0;
                hash = (hash * HashMultiplier) ^ _textSpan.GetHashCode();
                hash = (hash * HashMultiplier) ^ _lineSpan.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class DiagnosticInfo : IEquatable<DiagnosticInfo>
    {
        private readonly DiagnosticDescriptor _descriptor;
        private readonly LocationInfo? _location;
        private readonly EquatableArray<string> _messageArgs;

        private DiagnosticInfo(
            DiagnosticDescriptor descriptor,
            LocationInfo? location,
            EquatableArray<string> messageArgs
        )
        {
            _descriptor = descriptor;
            _location = location;
            _messageArgs = messageArgs;
        }

        public static DiagnosticInfo Create(
            DiagnosticDescriptor descriptor,
            LocationInfo? location,
            params string[] messageArgs
        ) => new(descriptor, location, new EquatableArray<string>(messageArgs.ToImmutableArray()));

        public Diagnostic ToDiagnostic()
        {
            var args = _messageArgs.AsImmutableArray();
            var objArgs = new object[args.Length];
            for (var i = 0; i < args.Length; i++)
            {
                objArgs[i] = args[i];
            }

            return Diagnostic.Create(_descriptor, _location?.ToLocation() ?? Location.None, objArgs);
        }

        public bool Equals(DiagnosticInfo? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null)
            {
                return false;
            }

            return ReferenceEquals(_descriptor, other._descriptor)
                && Nullable.Equals(_location, other._location)
                && _messageArgs.Equals(other._messageArgs);
        }

        public override bool Equals(object? obj) => obj is DiagnosticInfo other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = _descriptor.GetHashCode();
                hash = (hash * HashMultiplier) ^ (_location?.GetHashCode() ?? 0);
                hash = (hash * HashMultiplier) ^ _messageArgs.GetHashCode();
                return hash;
            }
        }
    }

    private readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>
        where T : IEquatable<T>
    {
        private readonly ImmutableArray<T> _items;

        public EquatableArray(ImmutableArray<T> items)
        {
            _items = items.IsDefault ? ImmutableArray<T>.Empty : items;
        }

        public ImmutableArray<T> AsImmutableArray() => _items.IsDefault ? ImmutableArray<T>.Empty : _items;

        public bool Equals(EquatableArray<T> other)
        {
            var left = AsImmutableArray();
            var right = other.AsImmutableArray();
            if (left.Length != right.Length)
            {
                return false;
            }

            for (var i = 0; i < left.Length; i++)
            {
                if (!left[i].Equals(right[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var items = AsImmutableArray();
                var hash = HashSeed;
                for (var i = 0; i < items.Length; i++)
                {
                    hash = (hash * HashMultiplier) ^ items[i].GetHashCode();
                }

                return hash;
            }
        }
    }
}
