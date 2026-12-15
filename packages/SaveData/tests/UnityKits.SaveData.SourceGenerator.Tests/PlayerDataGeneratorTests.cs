using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Schema;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.SourceGenerator;

namespace UnityKits.SaveData.SourceGenerator.Tests;

public class PlayerDataGeneratorTests
{
    [Test]
    public void Session_WithSingleAndCollection_GeneratesSessionSurface()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = "NewGame")]
            [PlayerDataCollection(typeof(InventoryItem), "Inventory")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
                public static PlayerProfile NewGame() => new() { Level = 1 };
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
                [MemoryPackOrder(1)] public int Count { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t =>
            t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal)
        );
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("namespace Sample"));
        Assert.That(text, Does.Contain("partial class GameSave : SaveSession"));
        Assert.That(text, Does.Contain("IDoc<global::Sample.PlayerProfile> Profile"));
        Assert.That(text, Does.Contain("IBag<string, global::Sample.InventoryItem> Inventory"));
        Assert.That(text, Does.Not.Contain("partial global::UnityKits.SaveData.Documents.IDoc"));
        Assert.That(text, Does.Not.Contain("partial global::UnityKits.SaveData.Documents.IBag"));
        Assert.That(text, Does.Contain("AddDocument(\"Profile\""));
        Assert.That(text, Does.Contain("AddCollection<string, global::Sample.InventoryItem>(\"Inventory\""));
        Assert.That(text, Does.Contain("OpenAsync"));
        Assert.That(text, Does.Contain("PlayerProfile.NewGame()"));
        Assert.That(text, Does.Contain(": base(backend, migrations)"));
        Assert.That(text, Does.Not.Contain("_session"));
    }

    [Test]
    public void PropertyName_OmittedDefaultsToTypeName()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile))]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var text = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(text, Does.Contain("IDoc<global::Sample.PlayerProfile> PlayerProfile"));
        Assert.That(text, Does.Contain("AddDocument(\"PlayerProfile\""));
    }

    [Test]
    public void Single_ExplicitKey_UsesConfiguredKey()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Key = "custom_key")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var text = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(text, Does.Contain("\"custom_key\""));
        Assert.That(text, Does.Not.Contain("AddDocument(\"Profile\""));
    }

    [Test]
    public void Single_MissingVersionTolerantMemoryPackable_ReportsPD0001()
    {
        const string source = """
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile))]
            public partial class GameSave
            {
            }

            public partial class PlayerProfile
            {
                public int Level { get; set; }
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0001"));
    }

    [Test]
    public void Collection_NoKeyMember_ReportsPD0002()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataCollection(typeof(InventoryItem))]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0002"));
        var session = generatedTrees.SingleOrDefault(t =>
            t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal)
        );
        if (session is not null)
            Assert.That(session.GetText().ToString(), Does.Not.Contain("InventoryItem"));
    }

    [Test]
    public void MultipleSessions_AreAllowed()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile))]
            public partial class GameSaveA
            {
            }

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile))]
            public partial class GameSaveB
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(
            generatedTrees.Count(t => t.FilePath.EndsWith("PlayerDataSession.g.cs", StringComparison.Ordinal)),
            Is.EqualTo(2)
        );
    }

    [Test]
    public void UnmarkedType_GeneratesNothing()
    {
        const string source = """
            namespace Sample;

            public class PlainClass
            {
                public int Value { get; set; }
            }
            """;

        var (_, generatedTrees) = RunGenerator(source);

        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void Session_WithNoDocuments_GeneratesEmptySession()
    {
        const string source = """
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            public partial class GameSave { }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var text = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(text, Does.Contain("partial class GameSave : SaveSession"));
        Assert.That(text, Does.Contain("public GameSave(ISaveBackend backend"));
        Assert.That(text, Does.Contain("OpenAsync"));
    }

    [Test]
    public void SessionClass_NotPartial_ReportsPD0012()
    {
        const string source = """
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            public class GameSave { }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0012"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void SessionClass_Nested_ReportsPD0013()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            public partial class Outer
            {
                [PlayerDataSession]
                [PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = "NewGame")]
                public partial class GameSave
                {
                }
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
                public static PlayerProfile NewGame() => new() { Level = 1 };
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0013"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void SessionClass_Generic_ReportsPD0013()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = "NewGame")]
            public partial class GameSave<T>
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
                public static PlayerProfile NewGame() => new() { Level = 1 };
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0013"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void InvalidPropertyName_ReportsPD0008()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "not an identifier")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0008"));
    }

    [Test]
    public void DuplicatePropertyName_ReportsPD0009()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Data")]
            [PlayerDataCollection(typeof(InventoryItem), "Data")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "PD0009"), Is.EqualTo(1));
    }

    [Test]
    public void ReservedPropertyName_ReportsPD0010()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "IsDirty")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0010"));
    }

    [Test]
    public void InvalidEntityType_ReportsPD0011()
    {
        const string source = """
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(int), "Level")]
            public partial class GameSave
            {
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0011"));
        var session = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(session, Does.Not.Contain("Level"));
    }

    [Test]
    public void Single_MissingDefaultFactory_ReportsPD0005()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                public PlayerProfile(int level) => Level = level;
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0005"));
    }

    [Test]
    public void DuplicateDocumentStorageKey_ReportsPD0006()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Key = "shared")]
            [PlayerDataCollection(typeof(InventoryItem), "Inventory", Key = "shared")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0006"));
    }

    [Test]
    public void Collection_MultipleKeyMembers_ReportsPD0002()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataCollection(typeof(InventoryItem))]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
                [PlayerDataKey]
                [MemoryPackOrder(1)] public string SlotId { get; set; } = "";
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("PD0002"));
    }

    [Test]
    public void Collection_ExplicitKey_UsesConfiguredKey()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataCollection(typeof(InventoryItem), "Inventory", Key = "bag")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var text = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(text, Does.Contain("\"bag\""));
        Assert.That(text, Does.Contain("IBag<string, global::Sample.InventoryItem> Inventory"));
    }

    [Test]
    public void Single_WithDefaultFactory_UsesNamedMethod()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = "Create")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
                public static PlayerProfile Create() => new() { Level = 1 };
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var text = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(text, Does.Contain("PlayerProfile.Create()"));
    }

    [Test]
    public void GeneratedCode_ReadableShape_PropertiesFirst()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession(AutoCommitOnDispose = true)]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = "NewGame")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
                public static PlayerProfile NewGame() => new() { Level = 1 };
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var text = generatedTrees
            .Single(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal))
            .GetText()
            .ToString();
        Assert.That(text, Does.StartWith("// <auto-generated/>"));
        Assert.That(text, Does.Contain("#nullable enable"));
        Assert.That(text, Does.Not.Contain("global::UnityKits.SaveData"));
        Assert.That(
            text.IndexOf("Profile =>", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("OpenAsync", StringComparison.Ordinal))
        );
        Assert.That(text, Does.Contain("protected override bool AutoCommitOnDispose => true;"));
        Assert.That(text, Does.Not.Contain("DisposeAsync"));
    }

    [Test]
    public void ReservedPropertyName_NewSessionMembers_ReportPD0010()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "AutoCommitOnDispose")]
            [PlayerDataSingle(typeof(PlayerProfile), "ReloadDiscardingChangesAsync")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "PD0010"), Is.EqualTo(2));
    }

    [Test]
    public void Session_GeneratedCode_HasNoCompileErrors()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession(AutoCommitOnDispose = true)]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = "NewGame")]
            [PlayerDataCollection(typeof(InventoryItem), "Inventory")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
                public static PlayerProfile NewGame() => new() { Level = 1 };
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
                [MemoryPackOrder(1)] public int Count { get; set; }
            }
            """;

        var (diagnostics, generatedTrees, outputCompilation) = RunGeneratorWithCompilation(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees, Is.Not.Empty);
        var compileErrors = outputCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.That(compileErrors, Is.Empty);
    }

    [Test]
    public void Single_VersionTolerantWithTwoArguments_Succeeds()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Explicit)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(
            generatedTrees.SingleOrDefault(t =>
                t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal)
            ),
            Is.Not.Null
        );
    }

    [Test]
    public void Collection_InvalidKeyMember_StaticPrivateNullable_ReportsPD0014()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataCollection(typeof(StaticKeyItem), "StaticItems")]
            [PlayerDataCollection(typeof(PrivateKeyItem), "PrivateItems")]
            [PlayerDataCollection(typeof(NullableRefKeyItem), "NullableRefItems")]
            [PlayerDataCollection(typeof(NullableValueKeyItem), "NullableValueItems")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class StaticKeyItem
            {
                [PlayerDataKey]
                public static string ItemId { get; set; } = "";
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PrivateKeyItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] private string ItemId { get; set; } = "";
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class NullableRefKeyItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string? ItemId { get; set; }
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class NullableValueKeyItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public int? ItemId { get; set; }
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "PD0014"), Is.EqualTo(4));
    }

    [Test]
    public void Document_EmptyStorageKey_ReportsPD0015()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Sample;

            [PlayerDataSession]
            [PlayerDataSingle(typeof(PlayerProfile), "Profile", Key = "")]
            [PlayerDataCollection(typeof(InventoryItem), "Inventory", Key = "")]
            public partial class GameSave
            {
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class PlayerProfile
            {
                [MemoryPackOrder(0)] public int Level { get; set; }
            }

            [MemoryPackable(GenerateType.VersionTolerant)]
            public partial class InventoryItem
            {
                [PlayerDataKey]
                [MemoryPackOrder(0)] public string ItemId { get; set; } = "";
            }
            """;

        var (diagnostics, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "PD0015"), Is.EqualTo(2));
    }

    [Test]
    public void MultipleSessions_SameNameDifferentNamespaces_DoNotCollideHintNames()
    {
        const string source = """
            using MemoryPack;
            using UnityKits.SaveData;
            using UnityKits.SaveData.Schema;

            namespace Alpha
            {
                [PlayerDataSession]
                [PlayerDataSingle(typeof(Shared.PlayerProfile), "Profile")]
                public partial class GameSave
                {
                }
            }

            namespace Beta
            {
                [PlayerDataSession]
                [PlayerDataSingle(typeof(Shared.PlayerProfile), "Profile")]
                public partial class GameSave
                {
                }
            }

            namespace Shared
            {
                [MemoryPackable(GenerateType.VersionTolerant)]
                public partial class PlayerProfile
                {
                    [MemoryPackOrder(0)] public int Level { get; set; }
                }
            }
            """;

        var (diagnostics, generatedTrees, outputCompilation) = RunGeneratorWithCompilation(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(
            generatedTrees.Count(t => t.FilePath.EndsWith("GameSave.PlayerDataSession.g.cs", StringComparison.Ordinal)),
            Is.EqualTo(2)
        );
        var compileErrors = outputCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.That(compileErrors, Is.Empty);
    }

    private static (
        System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics,
        System.Collections.Immutable.ImmutableArray<SyntaxTree> GeneratedTrees
    ) RunGenerator(string additionalSource)
    {
        var (diagnostics, generatedTrees, _) = RunGeneratorWithCompilation(additionalSource);
        return (diagnostics, generatedTrees);
    }

    private static (
        System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics,
        System.Collections.Immutable.ImmutableArray<SyntaxTree> GeneratedTrees,
        Compilation OutputCompilation
    ) RunGeneratorWithCompilation(string additionalSource)
    {
        var references = Basic
            .Reference.Assemblies.Net90.References.All.Append(
                MetadataReference.CreateFromFile(
                    typeof(UnityKits.SaveData.Schema.PlayerDataSingleAttribute).Assembly.Location
                )
            )
            .Append(MetadataReference.CreateFromFile(typeof(MemoryPack.MemoryPackableAttribute).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            assemblyName: "UnityKits.SaveData.SourceGenerator.Tests.Compilation",
            syntaxTrees: [CSharpSyntaxTree.ParseText(additionalSource)],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new PlayerDataGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees, outputCompilation);
    }
}
