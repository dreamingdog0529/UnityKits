using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace MasterSheet.SourceGenerator.Tests;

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
                public class ItemMaster
                {
                    [PrimaryKey]
                    public int Id { get; set; }
                }
            }

            namespace Beta
            {
                [MemoryTable("beta_item")]
                public class ItemMaster
                {
                    [PrimaryKey]
                    public int Id { get; set; }
                }
            }
            """;

        var (diagnostics, generatedTrees) = RunGenerator(source);

        Assert.That(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        Assert.That(generatedTrees.Count, Is.EqualTo(2));
        Assert.That(generatedTrees.Select(t => t.FilePath).Distinct().Count(), Is.EqualTo(2));
    }

    static (
        System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics,
        System.Collections.Immutable.ImmutableArray<SyntaxTree> GeneratedTrees
    ) RunGenerator(string additionalSource)
    {
        var references = Basic
            .Reference.Assemblies.Net90.References.All.Append(
                MetadataReference.CreateFromFile(
                    typeof(MasterSheet.Core.MasterSchema).Assembly.Location
                )
            )
            .Append(
                MetadataReference.CreateFromFile(
                    typeof(MasterMemory.MemoryTableAttribute).Assembly.Location
                )
            );

        var compilation = CSharpCompilation.Create(
            assemblyName: "MasterSheet.SourceGenerator.Tests.HintCompilation",
            syntaxTrees: new[] { CSharpSyntaxTree.ParseText(additionalSource) },
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new MasterSheetGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees);
    }
}
