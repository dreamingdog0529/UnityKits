using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace UnityKits.Foundation.Time.SourceGenerator;

[Generator]
public sealed class TimeChannelGenerator : IIncrementalGenerator
{
    private const string TimeChannelsAttributeMetadataName = "UnityKits.Foundation.Time.TimeChannelsAttribute";
    private const string TimeChannelParentAttributeMetadataName = "UnityKits.Foundation.Time.TimeChannelParentAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.SyntaxProvider.ForAttributeWithMetadataName(TimeChannelsAttributeMetadataName, predicate: static (node, _) => node is EnumDeclarationSyntax, transform: static (ctx, _) => ctx);

        context.RegisterSourceOutput(targets.Collect(), static (spc, targets) => Emit(spc, targets));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<GeneratorAttributeSyntaxContext> targets)
    {
        foreach (var target in targets)
        {
            var enumType = (INamedTypeSymbol)target.TargetSymbol;

            if (enumType.ContainingType is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.EnumNested, enumType.Locations.FirstOrDefault(), enumType.Name));
                continue;
            }

            var members = new List<MemberInfo>();
            var membersByName = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
            foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
            {
                var info = new MemberInfo(member.Name, member);
                members.Add(info);
                membersByName[member.Name] = info;
            }

            var valid = true;
            foreach (var info in members)
            {
                var parentAttribute = info.Symbol.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == TimeChannelParentAttributeMetadataName);
                if (parentAttribute is null || parentAttribute.ConstructorArguments.Length == 0)
                {
                    continue;
                }

                var argument = parentAttribute.ConstructorArguments[0];
                var parentName = ResolveParentName(argument, enumType, members);
                if (parentName is null)
                {
                    context.ReportDiagnostic(Diagnostic.Create(Diagnostics.ParentIsNotSameEnumMember, info.Symbol.Locations.FirstOrDefault(), info.Name, enumType.Name));
                    valid = false;
                    continue;
                }

                info.ParentName = parentName;
            }

            if (!valid)
            {
                continue;
            }

            var ordered = SortParentsFirst(members, membersByName, out var cycleMember);
            if (cycleMember is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.ParentCycle, cycleMember.Symbol.Locations.FirstOrDefault(), cycleMember.Name, enumType.Name));
                continue;
            }

            var source = BuildSource(enumType, members, ordered);
            context.AddSource($"{enumType.ToDisplayString()}.TimeChannels.g.cs", SourceText.From(source, Encoding.UTF8));
        }
    }

    private static string? ResolveParentName(TypedConstant argument, INamedTypeSymbol enumType, List<MemberInfo> members)
    {
        if (argument.Kind != TypedConstantKind.Enum || argument.Value is null)
        {
            return null;
        }

        if (!SymbolEqualityComparer.Default.Equals(argument.Type, enumType))
        {
            return null;
        }

        foreach (var member in members)
        {
            if (Equals(member.Symbol.ConstantValue, argument.Value))
            {
                return member.Name;
            }
        }

        return null;
    }

    private static List<MemberInfo> SortParentsFirst(List<MemberInfo> members, Dictionary<string, MemberInfo> membersByName, out MemberInfo? cycleMember)
    {
        var ordered = new List<MemberInfo>();
        var states = new Dictionary<string, int>(StringComparer.Ordinal);
        cycleMember = null;

        foreach (var member in members)
        {
            if (!Visit(member))
            {
                cycleMember ??= member;
            }
        }

        return ordered;

        bool Visit(MemberInfo member)
        {
            if (states.TryGetValue(member.Name, out var state))
            {
                return state == 2;
            }

            states[member.Name] = 1;
            if (member.ParentName is not null && !Visit(membersByName[member.ParentName]))
            {
                return false;
            }

            states[member.Name] = 2;
            ordered.Add(member);
            return true;
        }
    }

    private static string BuildSource(INamedTypeSymbol enumType, List<MemberInfo> members, List<MemberInfo> ordered)
    {
        var enumFullName = "global::" + enumType.ToDisplayString();
        var className = enumType.Name.EndsWith("s", StringComparison.Ordinal) ? enumType.Name + "es" : enumType.Name + "s";
        var handleType = $"global::UnityKits.Foundation.Time.TimeChannel<{enumFullName}>";

        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        var hasNamespace = !enumType.ContainingNamespace.IsGlobalNamespace;
        if (hasNamespace)
        {
            builder.AppendLine($"namespace {enumType.ContainingNamespace.ToDisplayString()}");
            builder.AppendLine("{");
        }

        builder.AppendLine($"    public static class {className}");
        builder.AppendLine("    {");
        foreach (var member in ordered)
        {
            var parent = member.ParentName is null ? "null" : member.ParentName;
            builder.AppendLine($"        public static {handleType} {member.Name} {{ get; }} = {handleType}.Create({enumFullName}.{member.Name}, {parent});");
            builder.AppendLine();
        }

        var all = string.Join(", ", members.Select(m => m.Name));
        builder.AppendLine($"        public static global::System.Collections.Generic.IReadOnlyList<{handleType}> All {{ get; }} = new[] {{ {all} }};");
        builder.AppendLine();
        builder.AppendLine($"        public static bool TryFind(string name, out {handleType} channel)");
        builder.AppendLine("        {");
        builder.AppendLine("            foreach (var candidate in All)");
        builder.AppendLine("            {");
        builder.AppendLine("                if (string.Equals(candidate.Name, name, global::System.StringComparison.OrdinalIgnoreCase))");
        builder.AppendLine("                {");
        builder.AppendLine("                    channel = candidate;");
        builder.AppendLine("                    return true;");
        builder.AppendLine("                }");
        builder.AppendLine("            }");
        builder.AppendLine();
        builder.AppendLine("            channel = default;");
        builder.AppendLine("            return false;");
        builder.AppendLine("        }");
        builder.AppendLine();
        builder.AppendLine("        public static void RegisterAll(global::UnityKits.Foundation.Time.ITimeService time)");
        builder.AppendLine("        {");
        builder.AppendLine("            if (time == null)");
        builder.AppendLine("            {");
        builder.AppendLine("                throw new global::System.ArgumentNullException(nameof(time));");
        builder.AppendLine("            }");
        builder.AppendLine();
        builder.AppendLine("            foreach (var channel in All)");
        builder.AppendLine("            {");
        builder.AppendLine("                time.GetChannel(channel);");
        builder.AppendLine("            }");
        builder.AppendLine("        }");
        builder.AppendLine("    }");
        if (hasNamespace)
        {
            builder.AppendLine("}");
        }

        return builder.ToString();
    }

    private sealed class MemberInfo
    {
        public MemberInfo(string name, IFieldSymbol symbol)
        {
            Name = name;
            Symbol = symbol;
        }

        public string Name { get; }

        public IFieldSymbol Symbol { get; }

        public string? ParentName { get; set; }
    }
}
