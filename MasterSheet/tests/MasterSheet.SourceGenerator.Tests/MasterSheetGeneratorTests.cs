using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace UnityKits.MasterSheet.SourceGenerator.Tests;

public class MasterSheetGeneratorTests
{
    [Test]
    public void WellFormedMemoryTable_GeneratesSheetHelper()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("item_master")]
            public partial class ItemMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
                public string Name { get; set; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("ItemMaster.MasterSheet.g.cs", StringComparison.Ordinal));
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("namespace Sample"));
        Assert.That(text, Does.Contain("public static partial class ItemMasterSheet"));
        Assert.That(text, Does.Contain("\"item_master\""));
        Assert.That(text, Does.Contain("CreateBinding"));
        Assert.That(text, Does.Contain("TryParseRow"));
        Assert.That(text, Does.Contain("CreateSchema"));
        Assert.That(text, Does.Contain("new global::UnityKits.MasterSheet.Core.MasterColumn"));
        Assert.That(text, Does.Not.Contain("MasterSchemaFactory.FromRecordType"));

        var messagePack = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("ItemMaster.MasterSheet.MessagePack.g.cs", StringComparison.Ordinal));
        Assert.That(messagePack, Is.Not.Null);
        Assert.That(messagePack!.GetText().ToString(), Does.Contain("MessagePackObject(true)"));
    }

    [Test]
    public void MessagePackObjectAlreadyPresent_DoesNotGeneratePartialDeclaration()
    {
        const string source = """
            using MasterMemory;
            using MessagePack;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("item_master"), MessagePackObject(true)]
            public partial class ItemMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
                public string Name { get; set; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees.Any(t => t.FilePath.EndsWith("MessagePack.g.cs", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public void EmptyPublicProperties_ReportsMS0001AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;

            namespace Sample;

            [MemoryTable("empty")]
            public class EmptyMaster
            {
                private int hidden;
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0001"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void UnsupportedPropertyType_ReportsMS0002AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using System.Collections.Generic;

            namespace Sample;

            [MemoryTable("bad")]
            public class BadMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
                public List<string> Tags { get; set; } = new();
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0002"));
        Assert.That(generatedTrees, Is.Empty);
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
    public void UiValidationMixedWithOtherSources_ReportsMS0003AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            public enum ItemStatus { Ok, Ng }

            [MemoryTable("bad_ui")]
            public class BadUiMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterRequired]
                public ItemStatus Status { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void HintWithoutValidation_ReportsMS0003AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("bad_hint")]
            public class BadHintMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterDescription("plain", Hint = "tooltip only")]
                public int Plain { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void MasterReferenceToValidTarget_GeneratesReferenceValidationSource()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("parent_master")]
            public class ParentMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
            }

            [MemoryTable("child_master")]
            public class ChildMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterReference(typeof(ParentMaster))]
                public int ParentId { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("ChildMaster.MasterSheet.g.cs", StringComparison.Ordinal));
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("MasterFieldValidationKind.Reference"));
        Assert.That(text, Does.Contain("referencedTableName: \"parent_master\""));
    }

    [Test]
    public void MasterReferenceToNonMemoryTable_ReportsMS0004AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            public class NotAMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
            }

            [MemoryTable("child_master")]
            public class ChildMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterReference(typeof(NotAMaster))]
                public int ParentId { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0004"));
        Assert.That(generatedTrees.Any(t => t.FilePath.EndsWith("ChildMaster.MasterSheet.g.cs", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public void MasterReferenceToTargetWithNoPrimaryKey_ReportsMS0004AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("no_pk_master")]
            public class NoPkMaster
            {
                public int Id { get; set; }
            }

            [MemoryTable("child_master")]
            public class ChildMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterReference(typeof(NoPkMaster))]
                public int ParentId { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0004"));
        Assert.That(generatedTrees.Any(t => t.FilePath.EndsWith("ChildMaster.MasterSheet.g.cs", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public void MasterReferenceToTargetWithTwoPrimaryKeys_ReportsMS0004AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("two_pk_master")]
            public class TwoPkMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [PrimaryKey]
                public int Id2 { get; set; }
            }

            [MemoryTable("child_master")]
            public class ChildMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterReference(typeof(TwoPkMaster))]
                public int ParentId { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0004"));
        Assert.That(generatedTrees.Any(t => t.FilePath.EndsWith("ChildMaster.MasterSheet.g.cs", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public void MasterReferenceWithMismatchedKeyType_ReportsMS0004AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSheet.Core;

            namespace Sample;

            [MemoryTable("string_key_master")]
            public class StringKeyMaster
            {
                [PrimaryKey]
                public string Id { get; set; } = "";
            }

            [MemoryTable("child_master")]
            public class ChildMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterReference(typeof(StringKeyMaster))]
                public int ParentId { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MS0004"));
        Assert.That(generatedTrees.Any(t => t.FilePath.EndsWith("ChildMaster.MasterSheet.g.cs", StringComparison.Ordinal)), Is.False);
    }

    static (System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics, System.Collections.Immutable.ImmutableArray<SyntaxTree> GeneratedTrees) RunGenerator(string additionalSource)
    {
        var references = Basic.Reference.Assemblies.Net90.References.All.Append(MetadataReference.CreateFromFile(typeof(UnityKits.MasterSheet.Core.MasterSchema).Assembly.Location)).Append(MetadataReference.CreateFromFile(typeof(MasterMemory.MemoryTableAttribute).Assembly.Location)).Append(MetadataReference.CreateFromFile(typeof(MessagePack.MessagePackObjectAttribute).Assembly.Location));

        var compilation = CSharpCompilation.Create(assemblyName: "UnityKits.MasterSheet.SourceGenerator.Tests.Compilation", syntaxTrees: new[] { CSharpSyntaxTree.ParseText(additionalSource) }, references: references, options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new MasterSheetGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees);
    }
}
