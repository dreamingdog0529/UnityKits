using Microsoft.CodeAnalysis;

namespace UnityKits.SaveData.SourceGenerator;

internal static class Diagnostics
{
    // PD0003、PD0004、PD0007 は廃止した診断で、別の診断には使い回さない

    public static readonly DiagnosticDescriptor MissingVersionTolerantMemoryPackable = new(
        id: "PD0001",
        title: "Missing [MemoryPackable(GenerateType.VersionTolerant)]",
        messageFormat: "Document type '{0}' is not annotated with [MemoryPackable(GenerateType.VersionTolerant)], which is required for safe schema evolution",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidPlayerDataKeyCount = new(
        id: "PD0002",
        title: "Collection entity type must have exactly one [PlayerDataKey] member",
        messageFormat: "Type '{0}' is used as an IBag entity but has {1} member(s) marked [PlayerDataKey]; exactly one is required",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MissingDefaultFactory = new(
        id: "PD0005",
        title: "Cannot resolve document default factory",
        messageFormat: "Document '{0}' of type '{1}' needs [PlayerDataSingle(..., Default = \"MethodName\")] pointing to a public static method returning '{1}', or a public parameterless constructor",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateDocumentKey = new(
        id: "PD0006",
        title: "Duplicate document storage key in the same session",
        messageFormat: "Multiple documents in session '{0}' share the storage key '{1}'",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidPropertyNameIdentifier = new(
        id: "PD0008",
        title: "Document property name is not a valid C# identifier",
        messageFormat: "Session '{0}' declares a document with property name '{1}', which is not a valid C# identifier",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicatePropertyName = new(
        id: "PD0009",
        title: "Duplicate document property name in the same session",
        messageFormat: "Multiple documents in session '{0}' resolve to the same generated property name '{1}'",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReservedPropertyName = new(
        id: "PD0010",
        title: "Document property name collides with a generated session member",
        messageFormat: "Session '{0}' declares a document with property name '{1}', which collides with a member the generator always emits",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidEntityType = new(
        id: "PD0011",
        title: "Invalid document entity type",
        messageFormat: "Type '{0}' cannot be used as a [PlayerDataSingle]/[PlayerDataCollection] document; it must be a concrete, closed class type",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SessionClassNestedOrGeneric = new(
        id: "PD0013",
        title: "Session class must be top-level and non-generic",
        messageFormat: "Session class '{0}' is nested in another type or declares type parameters; [PlayerDataSession] requires a top-level, non-generic partial class because the generated code does not reproduce containing types or type parameters",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SessionClassNotPartial = new(
        id: "PD0012",
        title: "Session class must be partial",
        messageFormat: "Class '{0}' is marked with [PlayerDataSession] but is not declared partial",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidPlayerDataKeyMember = new(
        id: "PD0014",
        title: "Invalid [PlayerDataKey] member",
        messageFormat: "[PlayerDataKey] member '{0}' on type '{1}' must be a non-static, readable, accessible, non-nullable property or field",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor EmptyDocumentKey = new(
        id: "PD0015",
        title: "Document storage key cannot be empty",
        messageFormat: "Session '{0}' declares document '{1}' with an empty storage key",
        category: "UnityKits.PlayerData.SourceGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
