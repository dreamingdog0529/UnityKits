using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.SourceGenerator.Tests;

public class MasterSerializerGeneratorTests
{
    [Test]
    public void WellFormedMemoryTable_GeneratesTableHelperAndMessagePackObject()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSerializer;

            namespace Sample;

            [MemoryTable("item_master")]
            public sealed partial record ItemMaster
            {
                [PrimaryKey]
                public int Id { get; init; }
                public string Name { get; init; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t =>
            t.FilePath.EndsWith("ItemMaster.MasterSerializer.g.cs", StringComparison.Ordinal)
        );
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("namespace Sample.Tables"));
        Assert.That(text, Does.Contain("public sealed partial class ItemMasterTable"));
        Assert.That(text, Does.Contain("public const string TableName = \"item_master\""));
        Assert.That(text, Does.Contain("global::UnityKits.MasterSerializer.Schema.MasterSchema Schema"));
        Assert.That(
            text,
            Does.Contain(
                "global::UnityKits.MasterSerializer.MasterTableDefinition<global::Sample.ItemMaster> Definition"
            )
        );
        Assert.That(text, Does.Contain("TryParseRow"));
        Assert.That(text, Does.Not.Contain("CreateBinding"));
        Assert.That(text, Does.Not.Contain("CreateSchema"));
        Assert.That(text, Does.Not.Contain("ColumnNames"));
        Assert.That(text, Does.Not.Contain("ParseAll"));

        var messagePack = generatedTrees.SingleOrDefault(t =>
            t.FilePath.EndsWith("ItemMaster.MasterSerializer.MessagePack.g.cs", StringComparison.Ordinal)
        );
        Assert.That(messagePack, Is.Not.Null);
        Assert.That(messagePack!.GetText().ToString(), Does.Contain("MessagePackObject(keyAsPropertyName: true)"));
    }

    [Test]
    public void MasterMemoryGeneratorOptions_UsesConfiguredTablesNamespace()
    {
        const string source = """
            using MasterMemory;

            [assembly: MasterMemoryGeneratorOptions(Namespace = "CustomMaster")]

            namespace Sample;

            [MemoryTable("stage")]
            public sealed partial record StageMaster([property: PrimaryKey] int Id, string Name);
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.Single(t =>
            t.FilePath.EndsWith("StageMaster.MasterSerializer.g.cs", StringComparison.Ordinal)
        );
        Assert.That(generated.GetText().ToString(), Does.Contain("namespace CustomMaster.Tables"));
    }

    [Test]
    public void MessagePackObjectAlreadyPresent_DoesNotGenerateDuplicatePartial()
    {
        const string source = """
            using MasterMemory;
            using MessagePack;

            namespace Sample;

            [MemoryTable("item_master"), MessagePackObject(true)]
            public sealed partial class ItemMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(
            generatedTrees.Any(t => t.FilePath.EndsWith("MessagePack.g.cs", StringComparison.Ordinal)),
            Is.False
        );
    }

    [Test]
    public void NonPartialMemoryTable_ReportsMSER0001AndGeneratesNothing()
    {
        const string source = """
            using MasterMemory;

            namespace Sample;

            [MemoryTable("bad")]
            public sealed class NotPartialMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MSER0001"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void MissingOrMultiplePrimaryKey_ReportsMSER0002()
    {
        const string noPk = """
            using MasterMemory;

            namespace Sample;

            [MemoryTable("no_pk")]
            public sealed partial class NoPkMaster
            {
                public int Id { get; set; }
            }
            """;

        var (noPkDiagnostics, noPkTrees) = RunGenerator(noPk);
        Assert.That(noPkDiagnostics.Select(d => d.Id), Does.Contain("MSER0002"));
        Assert.That(noPkTrees, Is.Empty);

        const string twoPk = """
            using MasterMemory;

            namespace Sample;

            [MemoryTable("two_pk")]
            public sealed partial class TwoPkMaster
            {
                [PrimaryKey]
                public int Id1 { get; set; }
                [PrimaryKey]
                public int Id2 { get; set; }
            }
            """;

        var (twoPkDiagnostics, twoPkTrees) = RunGenerator(twoPk);
        Assert.That(twoPkDiagnostics.Select(d => d.Id), Does.Contain("MSER0002"));
        Assert.That(twoPkTrees, Is.Empty);
    }

    [Test]
    public void UnsupportedColumnType_ReportsMSER0003()
    {
        const string source = """
            using System.Collections.Generic;
            using MasterMemory;

            namespace Sample;

            [MemoryTable("bad")]
            public sealed partial class BadMaster
            {
                [PrimaryKey]
                public int Id { get; set; }
                public List<string> Tags { get; set; } = new();
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("MSER0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void InvalidValidationArguments_ReportMSER0004()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSerializer;

            namespace Sample;

            [MemoryTable("bad_args")]
            public sealed partial class BadArgsMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterRange(10, 5)]
                public int Level { get; set; }

                [MasterPattern("[invalid")]
                public string Code { get; set; } = "";

                [MasterChoices]
                public string Kind { get; set; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "MSER0004"), Is.EqualTo(3));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void MasterReference_NullableToNonNullablePrimaryKeyAndCustomColumn_Succeeds()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSerializer;

            namespace Sample;

            [MemoryTable("parent_master")]
            public sealed partial record ParentMaster([property: PrimaryKey] int Id, string Code);

            [MemoryTable("child_master")]
            public sealed partial record ChildMaster(
                [property: PrimaryKey] int Id,
                [property: MasterReference(typeof(ParentMaster))] int? ParentId,
                [property: MasterReference(typeof(ParentMaster), nameof(ParentMaster.Code))] string? ParentCode);
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.Single(t =>
            t.FilePath.EndsWith("ChildMaster.MasterSerializer.g.cs", StringComparison.Ordinal)
        );
        var text = generated.GetText().ToString();
        Assert.That(text, Does.Contain("ReferenceTable: \"parent_master\""));
        Assert.That(text, Does.Contain("ReferenceColumn: \"Code\""));
    }

    [Test]
    public void InvalidMasterReference_ReportsMSER0005()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSerializer;

            namespace Sample;

            public sealed class NotATable { [PrimaryKey] public int Id { get; set; } }

            [MemoryTable("parent_master")]
            public sealed partial record ParentMaster([property: PrimaryKey] int Id);

            [MemoryTable("child_master")]
            public sealed partial class ChildMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterReference(typeof(NotATable))]
                public int RefNotTable { get; set; }

                [MasterReference(typeof(ParentMaster), "MissingCol")]
                public int RefMissingCol { get; set; }

                [MasterReference(typeof(ParentMaster))]
                public string RefWrongType { get; set; } = "";
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "MSER0005"), Is.EqualTo(3));
        Assert.That(
            generatedTrees.Any(t => t.FilePath.EndsWith("ChildMaster.MasterSerializer.g.cs", StringComparison.Ordinal)),
            Is.False
        );
    }

    [Test]
    public void AttributeOnUnsupportedPropertyType_ReportsMSER0006()
    {
        const string source = """
            using MasterMemory;
            using UnityKits.MasterSerializer;

            namespace Sample;

            [MemoryTable("bad_attr_target")]
            public sealed partial class BadAttrTargetMaster
            {
                [PrimaryKey]
                public int Id { get; set; }

                [MasterRange(1, 10)]
                public string Name { get; set; } = "";

                [MasterPattern("^a")]
                public int Code { get; set; }

                [MasterChoices("A", "B")]
                public int Category { get; set; }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "MSER0006"), Is.EqualTo(3));
        Assert.That(generatedTrees, Is.Empty);
    }

    static (ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<SyntaxTree> GeneratedTrees) RunGenerator(
        string source
    )
    {
        var references = Basic
            .Reference.Assemblies.Net90.References.All.Append(
                MetadataReference.CreateFromFile(typeof(MasterSchema).Assembly.Location)
            )
            .Append(MetadataReference.CreateFromFile(typeof(MasterMemory.MemoryTableAttribute).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(MessagePack.MessagePackObjectAttribute).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            assemblyName: "UnityKits.MasterSerializer.SourceGenerator.Tests.Compilation",
            syntaxTrees: new[] { CSharpSyntaxTree.ParseText(source) },
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new MasterSerializerGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees);
    }
}
