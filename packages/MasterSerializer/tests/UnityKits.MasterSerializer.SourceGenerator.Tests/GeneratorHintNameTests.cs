using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.SourceGenerator.Tests;

public class GeneratorHintNameTests
{
    [Test]
    public void SameTypeNameInDifferentNamespaces_GeneratesBothWithoutCollision()
    {
        const string source = """
            using MasterMemory;

            namespace Alpha
            {
                [MemoryTable("alpha_item")]
                public sealed partial class ItemMaster
                {
                    [PrimaryKey]
                    public int Id { get; set; }
                }
            }

            namespace Beta
            {
                [MemoryTable("beta_item")]
                public sealed partial class ItemMaster
                {
                    [PrimaryKey]
                    public int Id { get; set; }
                }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        Assert.That(generatedTrees.Length, Is.EqualTo(4));
        Assert.That(generatedTrees.Select(t => t.FilePath).Distinct().Count(), Is.EqualTo(4));
    }

    static (ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<SyntaxTree> GeneratedTrees) RunGenerator(
        string source
    )
    {
        var references = Basic
            .Reference.Assemblies.Net90.References.All.Append(
                MetadataReference.CreateFromFile(typeof(MasterSchema).Assembly.Location)
            )
            .Append(MetadataReference.CreateFromFile(typeof(MasterMemory.MemoryTableAttribute).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            assemblyName: "UnityKits.MasterSerializer.SourceGenerator.Tests.HintCompilation",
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
