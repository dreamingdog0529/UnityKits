using Microsoft.CodeAnalysis;

namespace UnityKits.MasterSheet.SourceGenerator;

internal static class Diagnostics
{
    public static readonly DiagnosticDescriptor NoPublicProperties = new(id: "MS0001", title: "Master table type has no public instance properties", messageFormat: "Type '{0}' is marked with [MemoryTable] but has no public instance properties to map as sheet columns", category: "UnityKits.MasterSheet.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedPropertyType = new(id: "MS0002", title: "Unsupported master field type", messageFormat: "Property '{0}' on type '{1}' has type '{2}', which UnityKits.MasterSheet does not support as a sheet column (use string, numeric, bool, DateTime, enum, or nullable of those)", category: "UnityKits.MasterSheet.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidValidationComposition = new(id: "MS0003", title: "Invalid master field validation composition", messageFormat: "Property '{0}' on type '{1}': {2}", category: "UnityKits.MasterSheet.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidMasterReference = new(id: "MS0004", title: "Invalid [MasterReference] target", messageFormat: "Property '{0}' on type '{1}': {2}", category: "UnityKits.MasterSheet.SourceGenerator", defaultSeverity: DiagnosticSeverity.Error, isEnabledByDefault: true);
}
