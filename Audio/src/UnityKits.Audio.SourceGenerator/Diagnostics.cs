using Microsoft.CodeAnalysis;

namespace UnityKits.Audio.SourceGenerator;

internal static class Diagnostics
{
    public static readonly DiagnosticDescriptor RootNotPartial = new(
        id: "AC0001",
        title: "AudioChannels root class must be partial",
        messageFormat: "Class '{0}' carries [AudioChannels] but is not partial; the generator completes the channel definition in another part, so the root class must be partial",
        category: "UnityKits.Audio.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NestedNotPartial = new(
        id: "AC0002",
        title: "Nested channel types must be partial",
        messageFormat: "Channel type '{0}' in '{1}' is not partial; nested channel types must be partial so the generator can complete them",
        category: "UnityKits.Audio.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NestedNameMissingChannelSuffix = new(
        id: "AC0004",
        title: "Nested channel types must be named with the Channel suffix",
        messageFormat: "Channel type {0} in {1} must be named with the Channel suffix, such as BgmChannel; a member cannot share the name of a nested type, so the accessor takes the name without the suffix",
        category: "UnityKits.Audio.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NestedInvalidShape = new(
        id: "AC0003",
        title: "Nested channel types must be concrete classes based on AudioChannel",
        messageFormat: "Channel type '{0}' in '{1}' must be a non-static, non-abstract class whose only base is AudioChannel",
        category: "UnityKits.Audio.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
