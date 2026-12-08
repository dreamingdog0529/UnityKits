using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace UnityKits.Audio.SourceGenerator;

[Generator]
public sealed class AudioChannelGenerator : IIncrementalGenerator
{
    private const string AudioChannelsAttributeMetadataName = "UnityKits.Audio.AudioChannelsAttribute";
    private const string AudioChannelMetadataName = "UnityKits.Audio.AudioChannel";
    private const string AudioChannelSetMetadataName = "UnityKits.Audio.IAudioChannelSet";
    private const string ChannelTypeSuffix = "Channel";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.SyntaxProvider.ForAttributeWithMetadataName(
            AudioChannelsAttributeMetadataName,
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (ctx, _) => ctx
        );

        context.RegisterSourceOutput(targets.Collect(), static (spc, targets) => Emit(spc, targets));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<GeneratorAttributeSyntaxContext> targets)
    {
        foreach (var target in targets)
        {
            var rootType = (INamedTypeSymbol)target.TargetSymbol;

            var valid = true;
            if (!IsPartial(rootType))
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(Diagnostics.RootNotPartial, rootType.Locations.FirstOrDefault(), rootType.Name)
                );
                valid = false;
            }

            for (var container = rootType.ContainingType; container is not null; container = container.ContainingType)
            {
                if (!IsPartial(container))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.RootNotPartial,
                            container.Locations.FirstOrDefault(),
                            container.Name
                        )
                    );
                    valid = false;
                }
            }

            if (HasInvalidChannelShape(rootType))
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Diagnostics.NestedInvalidShape,
                        rootType.Locations.FirstOrDefault(),
                        rootType.Name,
                        rootType.Name
                    )
                );
                valid = false;
            }

            foreach (var nested in EnumerateNested(rootType))
            {
                if (nested.TypeKind != TypeKind.Class)
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.NestedInvalidShape,
                            nested.Locations.FirstOrDefault(),
                            nested.Name,
                            rootType.Name
                        )
                    );
                    valid = false;
                    continue;
                }

                if (!IsPartial(nested))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.NestedNotPartial,
                            nested.Locations.FirstOrDefault(),
                            nested.Name,
                            rootType.Name
                        )
                    );
                    valid = false;
                    continue;
                }

                if (
                    !nested.Name.EndsWith(ChannelTypeSuffix, StringComparison.Ordinal)
                    || nested.Name.Length <= ChannelTypeSuffix.Length
                )
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.NestedNameMissingChannelSuffix,
                            nested.Locations.FirstOrDefault(),
                            nested.Name,
                            rootType.Name
                        )
                    );
                    valid = false;
                    continue;
                }

                if (HasInvalidChannelShape(nested))
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            Diagnostics.NestedInvalidShape,
                            nested.Locations.FirstOrDefault(),
                            nested.Name,
                            rootType.Name
                        )
                    );
                    valid = false;
                }
            }

            if (!valid)
            {
                continue;
            }

            var source = BuildSource(rootType);
            context.AddSource(
                $"{SanitizeHintName(rootType.ToDisplayString())}.AudioChannels.g.cs",
                SourceText.From(source, Encoding.UTF8)
            );
        }
    }

    private static bool HasInvalidChannelShape(INamedTypeSymbol type) =>
        type.TypeKind != TypeKind.Class
        || type.IsStatic
        || type.IsAbstract
        || type.TypeParameters.Length > 0
        || (
            type.BaseType is not null
            && type.BaseType.SpecialType != SpecialType.System_Object
            && !DerivesFromChannel(type)
        );

    private static IEnumerable<INamedTypeSymbol> EnumerateNested(INamedTypeSymbol type)
    {
        foreach (var nested in type.GetTypeMembers())
        {
            yield return nested;
            foreach (var deeper in EnumerateNested(nested))
            {
                yield return deeper;
            }
        }
    }

    private static bool IsPartial(INamedTypeSymbol type)
    {
        foreach (var syntax in type.DeclaringSyntaxReferences)
        {
            if (
                syntax.GetSyntax() is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool DerivesFromChannel(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == AudioChannelMetadataName)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ImplementsChannelSet(INamedTypeSymbol type)
    {
        foreach (var iface in type.AllInterfaces)
        {
            if (iface.ToDisplayString() == AudioChannelSetMetadataName)
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildSource(INamedTypeSymbol rootType)
    {
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        var hasNamespace = !rootType.ContainingNamespace.IsGlobalNamespace;
        if (hasNamespace)
        {
            builder.AppendLine($"namespace {rootType.ContainingNamespace.ToDisplayString()}");
            builder.AppendLine("{");
        }

        var containers = new List<INamedTypeSymbol>();
        for (var container = rootType.ContainingType; container is not null; container = container.ContainingType)
        {
            containers.Insert(0, container);
        }

        var indent = hasNamespace ? 1 : 0;
        foreach (var container in containers)
        {
            AppendLine(
                builder,
                indent,
                $"{Accessibility(container)} partial {TypeKeyword(container)} {container.Name}"
            );
            AppendLine(builder, indent, "{");
            indent++;
        }

        EmitType(builder, rootType, indent, isRoot: true);

        foreach (var _ in containers)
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

    private static void EmitType(StringBuilder builder, INamedTypeSymbol type, int indent, bool isRoot)
    {
        var baseTypes = new List<string>(2);
        if (!DerivesFromChannel(type))
        {
            baseTypes.Add($"global::{AudioChannelMetadataName}");
        }

        if (isRoot && !ImplementsChannelSet(type))
        {
            baseTypes.Add($"global::{AudioChannelSetMetadataName}");
        }

        var baseClause = baseTypes.Count > 0 ? " : " + string.Join(", ", baseTypes) : string.Empty;

        AppendLine(builder, indent, $"{Accessibility(type)} partial class {type.Name}{baseClause}");
        AppendLine(builder, indent, "{");

        var generatedChildren = new List<(INamedTypeSymbol Child, string PropertyName)>();
        foreach (var child in type.GetTypeMembers())
        {
            var propertyName = child.Name.Substring(0, child.Name.Length - ChannelTypeSuffix.Length);
            if (HasInstanceMemberNamed(type, propertyName))
            {
                continue;
            }

            generatedChildren.Add((child, propertyName));
        }

        if (isRoot)
        {
            AppendLine(builder, indent + 1, $"public {type.Name}() : base(string.Empty, null)");
        }
        else
        {
            AppendLine(
                builder,
                indent + 1,
                $"internal {type.Name}(string name, global::{AudioChannelMetadataName} parent) : base(name, parent)"
            );
        }

        AppendLine(builder, indent + 1, "{");
        foreach (var (child, propertyName) in generatedChildren)
        {
            AppendLine(builder, indent + 2, $"{propertyName} = new {child.Name}(\"{propertyName}\", this);");
        }

        AppendLine(builder, indent + 1, "}");

        foreach (var (child, propertyName) in generatedChildren)
        {
            builder.AppendLine();
            AppendLine(builder, indent + 1, $"public {child.Name} {propertyName} {{ get; }}");
        }

        foreach (var child in type.GetTypeMembers())
        {
            builder.AppendLine();
            EmitType(builder, child, indent + 1, isRoot: false);
        }

        AppendLine(builder, indent, "}");
    }

    private static bool HasInstanceMemberNamed(INamedTypeSymbol type, string name)
    {
        foreach (var member in type.GetMembers(name))
        {
            if (member is IPropertySymbol property && !property.IsStatic)
            {
                return true;
            }

            if (member is IFieldSymbol field && !field.IsStatic)
            {
                return true;
            }
        }

        return false;
    }

    private static string TypeKeyword(INamedTypeSymbol type) =>
        type.TypeKind switch
        {
            TypeKind.Struct => type.IsRecord ? "record struct" : "struct",
            _ => type.IsRecord ? "record" : "class",
        };

    private static string SanitizeHintName(string name)
    {
        var sb = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            var ch = name[i];
            sb.Append(char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-' ? ch : '_');
        }

        return sb.ToString();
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

    private static void AppendLine(StringBuilder builder, int indent, string text) =>
        builder.AppendLine(new string(' ', indent * 4) + text);
}
