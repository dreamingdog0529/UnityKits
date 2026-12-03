using Microsoft.CodeAnalysis;

namespace UnityKits.Foundation.Time.SourceGenerator;

internal static class Diagnostics
{
    public static readonly DiagnosticDescriptor ParentIsNotSameEnumMember = new(id: "TC0001", title: "TimeChannelParent must name a member of the same enum", messageFormat: "Channel '{0}' declares a parent that is not a member of '{1}'; the parent must be a constant of the same enum", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ParentCycle = new(id: "TC0002", title: "Time channel parents must not form a cycle", messageFormat: "Channel '{0}' is part of a parent cycle in '{1}'", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EnumNested = new(id: "TC0003", title: "TimeChannels enum must be top-level", messageFormat: "Enum '{0}' is nested in another type; [TimeChannels] requires a top-level enum because the generated code does not reproduce containing types", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);
}
