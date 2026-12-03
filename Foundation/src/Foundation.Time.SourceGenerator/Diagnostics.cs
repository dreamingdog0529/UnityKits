using Microsoft.CodeAnalysis;

namespace UnityKits.Foundation.Time.SourceGenerator;

internal static class Diagnostics
{
    public static readonly DiagnosticDescriptor RootNotPartial = new(id: "TC0001", title: "TimeChannels root class must be partial", messageFormat: "Class '{0}' carries [TimeChannels] but is not partial; the generator completes the channel definition in another part, so the root class must be partial", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NestedNotPartial = new(id: "TC0002", title: "Nested channel types must be partial", messageFormat: "Channel type '{0}' in '{1}' is not partial; nested channel types must be partial so the generator can complete them", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NestedNameMissingChannelSuffix = new(id: "TC0004", title: "Nested channel types must be named with the Channel suffix", messageFormat: "Channel type {0} in {1} must be named with the Channel suffix, such as GameplayChannel; a member cannot share the name of a nested type, so the accessor takes the name without the suffix", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NestedInvalidShape = new(id: "TC0003", title: "Nested channel types must be concrete classes based on TimeChannelNode", messageFormat: "Channel type '{0}' in '{1}' must be a non-static, non-abstract class whose only base is TimeChannelNode", category: "UnityKits.Foundation.Time.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);
}
