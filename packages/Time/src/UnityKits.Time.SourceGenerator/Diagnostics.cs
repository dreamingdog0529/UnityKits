using Microsoft.CodeAnalysis;

namespace UnityKits.Time.SourceGenerator;

internal static class Diagnostics
{
    private const string Category = "UnityKits.Time.SourceGenerator";

    public static readonly DiagnosticDescriptor RootNotPartial = new(
        id: "TC0001",
        title: "TimeChannels root and containing types must be partial",
        messageFormat: "Type '{0}' must be partial so the generator can complete the [TimeChannels] hierarchy",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NestedNotPartial = new(
        id: "TC0002",
        title: "Nested channel types must be partial",
        messageFormat: "Channel type '{0}' in '{1}' is not partial; nested channel types must be partial so the generator can complete them",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NestedInvalidShape = new(
        id: "TC0003",
        title: "Nested channel types must be concrete non-generic classes based on TimeChannel",
        messageFormat: "Channel type '{0}' in '{1}' must be a non-static, non-abstract, non-generic class whose only base is TimeChannel",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NestedNameMissingChannelSuffix = new(
        id: "TC0004",
        title: "Nested channel types must end with the Channel suffix",
        messageFormat: "Channel type '{0}' in '{1}' must be named with the Channel suffix and a non-empty prefix",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RootInvalidShape = new(
        id: "TC0005",
        title: "TimeChannels root type has an invalid shape",
        messageFormat: "Type '{0}' carries [TimeChannels] but must be a non-static, non-abstract, non-generic class without an explicit parameterless constructor",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MemberNameCollision = new(
        id: "TC0006",
        title: "Generated channel property name collides with an existing or reserved member",
        messageFormat: "Generated channel property '{0}' on '{1}' collides with an existing, sibling, or reserved member name",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor EmptyChannelRoot = new(
        id: "TC0007",
        title: "TimeChannels root type declares no nested channels",
        messageFormat: "Type '{0}' carries [TimeChannels] but declares no nested channel types",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );
}
