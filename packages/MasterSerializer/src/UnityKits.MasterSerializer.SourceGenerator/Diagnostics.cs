using Microsoft.CodeAnalysis;

namespace UnityKits.MasterSerializer.SourceGenerator;

internal static class Diagnostics
{
    const string Category = "MasterSerializer";

    public static readonly DiagnosticDescriptor TypeMustBePartial = new(
        id: "MSER0001",
        title: "Master table type must be partial",
        messageFormat: "Type '{0}' is marked with [MemoryTable] and must be declared partial",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidPrimaryKey = new(
        id: "MSER0002",
        title: "Master table type must declare exactly one [PrimaryKey]",
        messageFormat: "Type '{0}' must declare exactly one public [PrimaryKey] property (found {1})",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedColumnType = new(
        id: "MSER0003",
        title: "Unsupported master column type",
        messageFormat: "Property '{0}' on type '{1}' has unsupported column type '{2}'",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidAttributeArgument = new(
        id: "MSER0004",
        title: "Invalid validation attribute argument",
        messageFormat: "Property '{0}' on type '{1}': {2}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidReference = new(
        id: "MSER0005",
        title: "Invalid [MasterReference] target",
        messageFormat: "Property '{0}' on type '{1}': {2}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidAttributeTargetType = new(
        id: "MSER0006",
        title: "Validation attribute applied to unsupported property type",
        messageFormat: "Property '{0}' on type '{1}': {2}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor GenericTypeNotSupported = new(
        id: "MSER0007",
        title: "Master table type must not be generic",
        messageFormat: "Type '{0}' is marked with [MemoryTable] and must not be generic",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
